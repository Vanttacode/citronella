using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Citronella.Nucleo
{
    public sealed class IdComun { public string Categoria, Nombre, Id; }

    public sealed class InformeDescarga { public int Descargados, YaEstaban; public List<string> SinDriver = new List<string>(), Errores = new List<string>(); }

    /// <summary>Llena la biblioteca del pendrive usando un equipo con internet.</summary>
    public sealed class Descargador
    {
        readonly CatalogoMicrosoft _catalogo; readonly Registro _registro;
        public Descargador(CatalogoMicrosoft catalogo, Registro registro) { _catalogo = catalogo; _registro = registro; }

        public static List<IdComun> IdsComunes(string carpetaBase)
        {
            string texto;
            using (var r = new StreamReader(typeof(Descargador).Assembly.GetManifestResourceStream("ids-comunes.txt"))) texto = r.ReadToEnd();
            var extra = Path.Combine(carpetaBase, "ids-extra.txt");
            if (File.Exists(extra)) texto += "\n" + File.ReadAllText(extra);
            return texto.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('|')).Where(c => c.Length == 3)
                .Select(c => new IdComun { Categoria = c[0].Trim(), Nombre = c[1].Trim(), Id = c[2].Trim() }).ToList();
        }

        /// <summary>Descarga para Windows 11 y 10 de 64 bits los drivers de las categorías elegidas.</summary>
        public Task<InformeDescarga> Base(IEnumerable<IdComun> ids, Action<string, int, int> progreso, CancellationToken ct)
        {
            var destinos = new[] { SistemaInfo.Objetivo(26100), SistemaInfo.Objetivo(19045) };
            return Descargar(ids.Select(i => new KeyValuePair<Dispositivo, SistemaInfo[]>(new Dispositivo { Nombre = i.Nombre + " " + i.Id.Substring(i.Id.IndexOf('\\') + 1), HardwareIds = new[] { i.Id }, SoloChip = true, Clase = Clase(i.Categoria) }, destinos)).ToList(), progreso, ct);
        }

        /// <summary>Hay IDs repetidos entre productos: un Bluetooth de Acer usa el ID de un adaptador Ethernet de Realtek.</summary>
        static string Clase(string categoria)
        {
            switch (categoria) { case "Red": return "Net"; case "Bluetooth": return "Bluetooth"; case "Video": return "Display"; default: return ""; }
        }

        public Task<InformeDescarga> Para(IEnumerable<Dispositivo> dispositivos, SistemaInfo s, Action<string, int, int> progreso, CancellationToken ct) =>
            Descargar(dispositivos.Select(d => new KeyValuePair<Dispositivo, SistemaInfo[]>(d, new[] { s })).ToList(), progreso, ct);

        async Task<InformeDescarga> Descargar(List<KeyValuePair<Dispositivo, SistemaInfo[]>> lista, Action<string, int, int> progreso, CancellationToken ct)
        {
            var informe = new InformeDescarga();
            var faltan = await Pasada(lista, informe, progreso, ct).ConfigureAwait(false);
            // Con muchas consultas seguidas el catálogo llega a contestar "sin resultados" por error: se confirma antes de darlo por inexistente.
            if (faltan.Count > 0) { await Task.Delay(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false); faltan = await Pasada(faltan, informe, progreso, ct).ConfigureAwait(false); }
            foreach (var f in faltan) { informe.SinDriver.Add(f.Key.Nombre); _registro.Escribir("El catálogo no tiene driver para " + f.Key.Nombre); }
            return informe;
        }

        async Task<List<KeyValuePair<Dispositivo, SistemaInfo[]>>> Pasada(List<KeyValuePair<Dispositivo, SistemaInfo[]>> lista, InformeDescarga informe, Action<string, int, int> progreso, CancellationToken ct)
        {
            var faltan = new List<KeyValuePair<Dispositivo, SistemaInfo[]>>(); int seguidos = 0;
            for (int i = 0; i < lista.Count; i++)
            {
                var d = lista[i].Key; bool alguno = false;
                foreach (var s in lista[i].Value)
                {
                    ct.ThrowIfCancellationRequested();
                    progreso?.Invoke(d.Nombre, i, lista.Count);
                    // Un mismo paquete suele cubrir decenas de modelos, y casi siempre Windows 10 y 11 a la vez.
                    if (_catalogo.CubiertoEnEstaSesion(d, s, alguno)) { alguno = true; continue; }
                    try
                    {
                        var r = await _catalogo.DescargarMejor(d, s, t => progreso?.Invoke(t, i, lista.Count), ct).ConfigureAwait(false);
                        seguidos = 0;
                        if (r == null) continue;
                        alguno = true;
                        if (r.Nuevo) informe.Descargados++; else informe.YaEstaban++;
                        _registro.Escribir((r.Nuevo ? "Descargado: " : "Ya estaba: ") + r.Titulo + " para " + d.Nombre);
                    }
                    catch (Exception e) when (e is IOException || e is HttpRequestException || e is TimeoutException || e is UnauthorizedAccessException || (e is OperationCanceledException && !ct.IsCancellationRequested))
                    {
                        var m = d.Nombre + ": " + (e.InnerException ?? e).Message;
                        informe.Errores.Add(m); _registro.Escribir("Error al descargar " + m); alguno = true;
                        // Sin conexión o sin espacio no tiene sentido seguir con cientos de intentos.
                        if (++seguidos >= 4) throw new IOException("Cuatro descargas seguidas fallaron. Último error: " + (e.InnerException ?? e).Message, e);
                    }
                }
                if (!alguno) faltan.Add(lista[i]);
            }
            return faltan;
        }
    }
}
