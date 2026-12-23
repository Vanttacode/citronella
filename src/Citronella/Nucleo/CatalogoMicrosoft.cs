using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Citronella.Nucleo
{
    public sealed class ResultadoCatalogo { public string Id = "", Titulo = "", Productos = "", Clasificacion = ""; public DateTime Fecha; public Version Version = new Version(0, 0); }

    public sealed class ArchivoCatalogo { public string Url = "", Sha256 = ""; }

    public sealed class Descarga { public string Titulo; public bool Nuevo; }

    /// <summary>Descarga drivers firmados desde el Catálogo de Microsoft Update.</summary>
    public sealed class CatalogoMicrosoft : IDisposable
    {
        const string Sitio = "https://www.catalog.update.microsoft.com/";
        const int IntentosPorDispositivo = 3, FichasALaVez = 6;
        readonly HttpClient _http; readonly string _destino; readonly Action<string, string> _expandir;

        public CatalogoMicrosoft(string carpetaDrivers, Action<string, string> expandirCab = null)
        {
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, FichasALaVez);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            _http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Citronella/1.0");
            _destino = Path.Combine(carpetaDrivers, "Microsoft");
            _expandir = expandirCab ?? Importador.ExpandirCab;
        }

        public async Task<List<ResultadoCatalogo>> Buscar(string texto, CancellationToken ct)
        {
            return LeerResultados(await Pagina(() => new HttpRequestMessage(HttpMethod.Get, Sitio + "Search.aspx?q=" + Uri.EscapeDataString(texto)), "_R0\"|noResultText", ct).ConfigureAwait(false));
        }

        /// <summary>El catálogo a veces calla o devuelve una página de error con código 200: se exige una marca conocida y se reintenta.</summary>
        async Task<string> Pagina(Func<HttpRequestMessage> pedido, string marca, CancellationToken ct)
        {
            for (int i = 1; ; i++)
                using (var limite = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    limite.CancelAfter(TimeSpan.FromSeconds(30));
                    try
                    {
                        using (var r = await _http.SendAsync(pedido(), limite.Token).ConfigureAwait(false))
                        {
                            r.EnsureSuccessStatusCode();
                            var html = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                            if (!Regex.IsMatch(html, marca)) throw new IOException("El catálogo de Microsoft devolvió una página de error.");
                            return html;
                        }
                    }
                    catch (Exception e) when (i < 3 && !ct.IsCancellationRequested && (e is HttpRequestException || e is IOException || e is OperationCanceledException)) { }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("El catálogo de Microsoft no respondió."); }
                    await Task.Delay(TimeSpan.FromSeconds(4 * i), ct).ConfigureAwait(false);
                }
        }

        public static List<ResultadoCatalogo> LeerResultados(string html)
        {
            var r = new List<ResultadoCatalogo>();
            foreach (Match fila in Regex.Matches(html, @"<tr id=""([0-9a-f\-]{36})_R\d+"".*?</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                var c = Regex.Matches(fila.Value, @"<td[^>]*>(.*?)</td>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Cast<Match>()
                    .Select(m => WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(m.Groups[1].Value, "<[^>]+>", " "), @"\s+", " ")).Trim()).ToList();
                if (c.Count < 6) continue;
                DateTime f; DateTime.TryParseExact(c[4], "M/d/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out f);
                r.Add(new ResultadoCatalogo { Id = fila.Groups[1].Value.ToLowerInvariant(), Titulo = c[1], Productos = c[2], Clasificacion = c[3], Fecha = f, Version = Versiones.Leer(c[5]) ?? new Version(0, 0) });
            }
            return r;
        }

        public static List<ArchivoCatalogo> LeerArchivos(string html)
        {
            var r = new Dictionary<string, ArchivoCatalogo>();
            foreach (Match m in Regex.Matches(html, @"files\[(\d+)\]\.(url|sha256)\s*=\s*'([^']*)'"))
            {
                ArchivoCatalogo a;
                if (!r.TryGetValue(m.Groups[1].Value, out a)) r[m.Groups[1].Value] = a = new ArchivoCatalogo();
                if (m.Groups[2].Value == "url") a.Url = Regex.Replace(m.Groups[3].Value, "^http:", "https:"); else a.Sha256 = m.Groups[3].Value;
            }
            return r.Values.Where(a => a.Url.EndsWith(".cab", StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>IDs útiles para buscar: que nombren el dispositivo, sin revisión ni clase genérica.</summary>
        public static List<string> Consultas(Dispositivo d) => d.HardwareIds.Concat(d.CompatibleIds)
            .Where(i => !Regex.IsMatch(i, @"&(REV|CC|CTLR_VEN)_", RegexOptions.IgnoreCase) && Regex.IsMatch(i, @"(DEV_|PID_|^ACPI\\[A-Z]{3,4}[0-9A-F]{4}$)", RegexOptions.IgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToList();

        readonly List<PaqueteInf> _sesion = new List<PaqueteInf>();
        public bool CubiertoEnEstaSesion(Dispositivo d, SistemaInfo s, bool variantes) => Sirve(_sesion, d, s, variantes && d.SoloChip);

        /// <summary>Baja el driver más nuevo que de verdad sirve para el dispositivo; null si no hay.</summary>
        public async Task<Descarga> DescargarMejor(Dispositivo d, SistemaInfo s, Action<string> progreso, CancellationToken ct)
        {
            var probados = new HashSet<string>(); var vistos = new HashSet<string>();
            // Variantes hechas para una sola marca: se usan solo si no hay un driver genérico del chip.
            var reservas = new List<ResultadoCatalogo>();
            foreach (var consulta in Consultas(d))
            {
                var lista = (await Buscar(consulta, ct).ConfigureAwait(false)).Where(x => SirvePara(x.Productos, s) && x.Titulo.IndexOf("Firmware", StringComparison.OrdinalIgnoreCase) < 0 && vistos.Add(x.Id))
                    .OrderByDescending(x => x.Fecha).ThenByDescending(x => x.Version).ToList();
                for (int i = 0; i < lista.Count && probados.Count < IntentosPorDispositivo; i += FichasALaVez)
                {
                    // La ficha dice arquitectura e IDs: evita bajar cientos de MB para descartarlos.
                    var lote = lista.Skip(i).Take(FichasALaVez).ToList();
                    var fichas = await Task.WhenAll(lote.Select(x => Pagina(() => new HttpRequestMessage(HttpMethod.Get, Sitio + "ScopedViewInline.aspx?updateid=" + x.Id), "archDiv", ct))).ConfigureAwait(false);
                    for (int j = 0; j < lote.Count; j++)
                    {
                        if (!FichaSirve(fichas[j], d, s, false)) { if (d.SoloChip && FichaSirve(fichas[j], d, s, true)) reservas.Add(lote[j]); continue; }
                        var r = await Probar(lote[j], probados, d, s, false, progreso, ct).ConfigureAwait(false);
                        if (r != null) return r;
                    }
                }
            }
            probados.Clear();
            foreach (var x in reservas)
            {
                var r = await Probar(x, probados, d, s, true, progreso, ct).ConfigureAwait(false);
                if (r != null) return r;
            }
            return null;
        }

        async Task<Descarga> Probar(ResultadoCatalogo x, HashSet<string> probados, Dispositivo d, SistemaInfo s, bool variantes, Action<string> progreso, CancellationToken ct)
        {
            if (probados.Count >= IntentosPorDispositivo) return null;
            var archivos = await Archivos(x, ct).ConfigureAwait(false);
            if (archivos.Count == 0) return null;
            // El mismo paquete se publica una vez por versión de Windows: con probarlo una vez basta.
            var nombre = Rutas.Limpiar(Path.GetFileNameWithoutExtension(archivos[0].Url).Split('_')[0]);
            if (!probados.Add(nombre)) return null;
            var carpeta = Path.Combine(_destino, nombre);
            bool nuevo = !Directory.Exists(carpeta);
            if (nuevo)
            {
                progreso?.Invoke(d.Nombre + ": " + x.Titulo);
                if (!await Bajar(x, archivos, carpeta, d, s, variantes, ct).ConfigureAwait(false)) return null;
            }
            var infs = LeerInfs(carpeta);
            if (!Sirve(infs, d, s, variantes)) return null;
            _sesion.AddRange(infs);
            return new Descarga { Titulo = x.Titulo, Nuevo = nuevo };
        }

        async Task<List<ArchivoCatalogo>> Archivos(ResultadoCatalogo x, CancellationToken ct) =>
            LeerArchivos(await Pagina(() => new HttpRequestMessage(HttpMethod.Post, Sitio + "DownloadDialog.aspx")
            {
                Content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("updateIDs", "[{\"size\":0,\"languages\":\"\",\"uidInfo\":\"" + x.Id + "\",\"updateID\":\"" + x.Id + "\"}]") })
            }, "downloadInformation", ct).ConfigureAwait(false));

        static bool SirvePara(string productos, SistemaInfo s) =>
            productos.IndexOf(s.TipoProducto == 1 ? "Windows 10" : "Server", StringComparison.OrdinalIgnoreCase) >= 0 ||
            (s.Version.Build >= 22000 && productos.IndexOf("Windows 11", StringComparison.OrdinalIgnoreCase) >= 0);

        async Task<bool> Bajar(ResultadoCatalogo x, List<ArchivoCatalogo> archivos, string carpeta, Dispositivo d, SistemaInfo s, bool variantes, CancellationToken ct)
        {
            var tmp = carpeta + ".tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            try
            {
                foreach (var a in archivos)
                {
                    var cab = Path.Combine(tmp, "paquete.cab");
                    for (int i = 1; ; i++)
                    {
                        try
                        {
                            await Archivo(_http, a.Url, cab, ct).ConfigureAwait(false);
                            if (a.Sha256.Length > 0 && Huella(cab) != a.Sha256) throw new IOException("La descarga llegó dañada: " + x.Titulo);
                            break;
                        }
                        catch (Exception e) when (i < 3 && !ct.IsCancellationRequested && (e is HttpRequestException || e is IOException || e is OperationCanceledException)) { }
                        await Task.Delay(TimeSpan.FromSeconds(4 * i), ct).ConfigureAwait(false);
                    }
                    _expandir(cab, tmp);
                    File.Delete(cab);
                }
                // El catálogo mezcla arquitecturas y versiones: el .inf es quien dice si sirve.
                if (!Sirve(LeerInfs(tmp), d, s, variantes)) return false;
                File.WriteAllLines(Path.Combine(tmp, "origen.txt"), new[] { x.Titulo, "Versión " + x.Version, "Publicado " + x.Fecha.ToString("yyyy-MM-dd"), x.Productos }.Concat(archivos.Select(a => a.Url)));
                Directory.Move(tmp, carpeta);
                return true;
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
        }

        public static bool FichaSirve(string html, Dispositivo d, SistemaInfo s, bool variantes)
        {
            var arq = Regex.Match(html, @"archDiv""[^>]*>(.*?)</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Groups[1].Value;
            if (arq.Length > 0 && Regex.IsMatch(arq, "AMD64|ARM64|X86", RegexOptions.IgnoreCase) && arq.IndexOf(s.Arquitectura, StringComparison.OrdinalIgnoreCase) < 0) return false;
            var ids = Regex.Matches(html, @">\s*([a-z0-9_]+\\[^<\s]+)\s*<", RegexOptions.IgnoreCase).Cast<Match>().Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();
            return ids.Count == 0 || ids.Any(Calce(d, variantes));
        }

        static List<PaqueteInf> LeerInfs(string carpeta) =>
            Directory.GetFiles(carpeta, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)).Select(LectorInf.Leer).Where(p => p != null).ToList();

        static bool Sirve(IEnumerable<PaqueteInf> infs, Dispositivo d, SistemaInfo s, bool variantes)
        {
            var calza = Calce(d, variantes);
            return infs.Any(p => p.TieneCatalogo && !p.EsFirmware && !p.EsExtension && (d.Clase.Length == 0 || p.Clase.Equals(d.Clase, StringComparison.OrdinalIgnoreCase)) && p.EntradasPara(s).Any(e => calza(e.HardwareId) || e.Compatibles.Any(calza)));
        }

        static Func<string, bool> Calce(Dispositivo d, bool variantes)
        {
            var ids = new HashSet<string>(d.HardwareIds.Concat(Consultas(d)), StringComparer.OrdinalIgnoreCase);
            // "&REV_" es la revisión del mismo chip; "&SUBSYS_" ya es la variante de una marca.
            return i => ids.Contains(i) || (d.SoloChip && i.StartsWith(d.HardwareIds[0] + (variantes ? "&" : "&REV_"), StringComparison.OrdinalIgnoreCase));
        }

        static string Huella(string f) { using (var h = SHA256.Create()) using (var a = File.OpenRead(f)) return Convert.ToBase64String(h.ComputeHash(a)); }

        static async Task Archivo(HttpClient http, string url, string destino, CancellationToken ct)
        {
            using (var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                r.EnsureSuccessStatusCode();
                long total = r.Content.Headers.ContentLength ?? -1, hecho = 0;
                using (var e = await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var s = File.Create(destino))
                {
                    var b = new byte[1 << 17]; int n;
                    while ((n = await e.ReadAsync(b, 0, b.Length, ct).ConfigureAwait(false)) > 0) { await s.WriteAsync(b, 0, n, ct).ConfigureAwait(false); hecho += n; }
                }
                if (total >= 0 && hecho != total) throw new IOException("La descarga se cortó: " + url);
            }
        }

        public void Dispose() => _http.Dispose();
    }
}
