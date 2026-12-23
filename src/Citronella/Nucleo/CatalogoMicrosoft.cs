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

    public sealed class Descarga { public string Titulo; public bool Nuevo; }

    /// <summary>Descarga drivers firmados desde el Catálogo de Microsoft Update.</summary>
    public sealed class CatalogoMicrosoft : IDisposable
    {
        const string Sitio = "https://www.catalog.update.microsoft.com/";
        const int IntentosPorDispositivo = 4;
        readonly HttpClient _http; readonly string _destino; readonly Action<string, string> _expandir;

        public CatalogoMicrosoft(string carpetaDrivers, Action<string, string> expandirCab = null)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            _http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Citronella/1.0");
            _destino = Path.Combine(carpetaDrivers, "Microsoft");
            _expandir = expandirCab ?? Importador.ExpandirCab;
        }

        public async Task<List<ResultadoCatalogo>> Buscar(string texto, CancellationToken ct)
        {
            using (var r = await _http.GetAsync(Sitio + "Search.aspx?q=" + Uri.EscapeDataString(texto), ct).ConfigureAwait(false))
            {
                r.EnsureSuccessStatusCode();
                return LeerResultados(await r.Content.ReadAsStringAsync().ConfigureAwait(false));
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

        public static List<string> LeerUrls(string html) =>
            Regex.Matches(html, @"\.url\s*=\s*['""](https?://[^'""]+)['""]").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();

        /// <summary>IDs útiles para buscar: que nombren el dispositivo, sin revisión ni clase genérica.</summary>
        public static List<string> Consultas(Dispositivo d) => d.HardwareIds.Concat(d.CompatibleIds)
            .Where(i => !Regex.IsMatch(i, @"&(REV|CC|CTLR_VEN)_", RegexOptions.IgnoreCase) && Regex.IsMatch(i, @"(DEV_|PID_|^ACPI\\[A-Z]{3,4}[0-9A-F]{4}$)", RegexOptions.IgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToList();

        readonly List<PaqueteInf> _sesion = new List<PaqueteInf>();
        public bool CubiertoEnEstaSesion(Dispositivo d, SistemaInfo s) => Sirve(_sesion, d, s);

        /// <summary>Baja el driver más nuevo que de verdad sirve para el dispositivo; null si no hay.</summary>
        public async Task<Descarga> DescargarMejor(Dispositivo d, SistemaInfo s, Action<string> progreso, CancellationToken ct)
        {
            var vistos = new HashSet<string>();
            int intentos = 0;
            foreach (var consulta in Consultas(d))
            {
                var lista = (await Buscar(consulta, ct).ConfigureAwait(false)).Where(x => SirvePara(x.Productos, s) && x.Titulo.IndexOf("Firmware", StringComparison.OrdinalIgnoreCase) < 0)
                    .OrderByDescending(x => x.Fecha).ThenByDescending(x => x.Version);
                foreach (var x in lista)
                {
                    if (!vistos.Add(x.Id)) continue;
                    if (intentos++ >= IntentosPorDispositivo) return null;
                    var carpeta = Path.Combine(_destino, x.Id);
                    bool nuevo = !Directory.Exists(carpeta);
                    if (nuevo)
                    {
                        progreso?.Invoke(d.Nombre + ": " + x.Titulo);
                        if (!await Bajar(x, carpeta, d, s, ct).ConfigureAwait(false)) continue;
                    }
                    var infs = LeerInfs(carpeta);
                    if (!Sirve(infs, d, s)) continue;
                    _sesion.AddRange(infs);
                    return new Descarga { Titulo = x.Titulo, Nuevo = nuevo };
                }
            }
            return null;
        }

        static bool SirvePara(string productos, SistemaInfo s) =>
            productos.IndexOf(s.TipoProducto == 1 ? "Windows 10" : "Server", StringComparison.OrdinalIgnoreCase) >= 0 ||
            (s.Version.Build >= 22000 && productos.IndexOf("Windows 11", StringComparison.OrdinalIgnoreCase) >= 0);

        async Task<bool> Bajar(ResultadoCatalogo x, string carpeta, Dispositivo d, SistemaInfo s, CancellationToken ct)
        {
            var tmp = carpeta + ".tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            try
            {
                List<string> urls;
                var cuerpo = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("updateIDs", "[{\"size\":0,\"languages\":\"\",\"uidInfo\":\"" + x.Id + "\",\"updateID\":\"" + x.Id + "\"}]") });
                using (var r = await _http.PostAsync(Sitio + "DownloadDialog.aspx", cuerpo, ct).ConfigureAwait(false))
                { r.EnsureSuccessStatusCode(); urls = LeerUrls(await r.Content.ReadAsStringAsync().ConfigureAwait(false)); }
                urls = urls.Where(u => u.EndsWith(".cab", StringComparison.OrdinalIgnoreCase)).ToList();
                if (urls.Count == 0) return false;
                foreach (var u in urls)
                {
                    var cab = Path.Combine(tmp, "paquete.cab");
                    await Archivo(_http, Regex.Replace(u, "^http:", "https:"), cab, null, ct).ConfigureAwait(false);
                    var sha = Regex.Match(u, "_([0-9a-f]{40})\\.cab$", RegexOptions.IgnoreCase);
                    if (sha.Success && !Huella(cab).Equals(sha.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) throw new IOException("La descarga llegó dañada: " + x.Titulo);
                    _expandir(cab, tmp);
                    File.Delete(cab);
                }
                // El catálogo mezcla arquitecturas y versiones: el .inf es quien dice si sirve.
                if (!Sirve(LeerInfs(tmp), d, s)) return false;
                File.WriteAllLines(Path.Combine(tmp, "origen.txt"), new[] { x.Titulo, "Versión " + x.Version, "Publicado " + x.Fecha.ToString("yyyy-MM-dd"), x.Productos }.Concat(urls));
                Directory.Move(tmp, carpeta);
                return true;
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
        }

        static List<PaqueteInf> LeerInfs(string carpeta) =>
            Directory.GetFiles(carpeta, "*.inf", SearchOption.AllDirectories).Select(LectorInf.Leer).Where(p => p != null).ToList();

        static bool Sirve(IEnumerable<PaqueteInf> infs, Dispositivo d, SistemaInfo s)
        {
            var ids = new HashSet<string>(d.HardwareIds.Concat(Consultas(d)), StringComparer.OrdinalIgnoreCase);
            return infs.Any(p => p.TieneCatalogo && !p.EsFirmware && !p.EsExtension && p.EntradasPara(s).Any(e => ids.Contains(e.HardwareId) || e.Compatibles.Any(ids.Contains)));
        }

        static string Huella(string f) { using (var h = SHA1.Create()) using (var a = File.OpenRead(f)) return BitConverter.ToString(h.ComputeHash(a)).Replace("-", ""); }

        public static async Task Archivo(HttpClient http, string url, string destino, Action<long, long> progreso, CancellationToken ct)
        {
            using (var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                r.EnsureSuccessStatusCode();
                long total = r.Content.Headers.ContentLength ?? -1, hecho = 0;
                using (var e = await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var s = File.Create(destino))
                {
                    var b = new byte[1 << 17]; int n;
                    while ((n = await e.ReadAsync(b, 0, b.Length, ct).ConfigureAwait(false)) > 0) { await s.WriteAsync(b, 0, n, ct).ConfigureAwait(false); hecho += n; progreso?.Invoke(hecho, total); }
                }
                if (total >= 0 && hecho != total) throw new IOException("La descarga se cortó: " + url);
            }
        }

        public void Dispose() => _http.Dispose();
    }
}
