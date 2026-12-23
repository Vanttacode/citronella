using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Citronella.Nucleo
{
    /// <summary>Índice de todos los .inf del pendrive. Se guarda en disco para que abrir sea rápido.</summary>
    public sealed class Biblioteca
    {
        const int FormatoIndice = 1;
        struct Referencia { public PaqueteInf Paquete; public GrupoModelos Grupo; public SeccionModelos Seccion; public EntradaModelo Entrada; public bool Compatible; }

        readonly string _base;
        readonly string[] _raices;
        Dictionary<string, List<Referencia>> _porId = new Dictionary<string, List<Referencia>>();

        public List<PaqueteInf> Paquetes { get; private set; } = new List<PaqueteInf>();
        public List<string> Avisos { get; } = new List<string>();
        string RutaIndice => Path.Combine(_base, "Drivers", "citronella.idx");

        /// <param name="carpetaBase">Carpeta del programa; las rutas se guardan relativas porque la letra del pendrive cambia.</param>
        public Biblioteca(string carpetaBase, params string[] raices)
        {
            _base = Path.GetFullPath(carpetaBase);
            _raices = raices.Length > 0 ? raices : new[] { "Drivers", "Respaldos" };
        }

        public void Actualizar(Action<string> progreso, CancellationToken ct)
        {
            Avisos.Clear();
            var previo = new Dictionary<string, PaqueteInf>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in CargarIndice()) previo[p.Ruta] = p;

            var lista = new List<PaqueteInf>();
            int n = 0, nuevos = 0;
            foreach (var raiz in _raices)
                foreach (var inf in Archivos(Path.Combine(_base, raiz)))
                {
                    ct.ThrowIfCancellationRequested();
                    if (++n % 50 == 0) progreso?.Invoke("Leyendo biblioteca: " + n + " archivos");
                    try
                    {
                        PaqueteInf p;
                        if (!(previo.TryGetValue(inf.FullName, out p) && p.Tamano == inf.Length && p.Modificado == inf.LastWriteTimeUtc.Ticks && p.TieneCatalogo))
                        { p = LectorInf.Leer(inf.FullName); nuevos++; }
                        if (p != null) lista.Add(p);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Avisos.Add(inf.FullName + ": " + e.Message); }
                }
            Paquetes = lista;
            Indexar();
            if (nuevos > 0 || lista.Count != previo.Count) GuardarIndice();
        }

        IEnumerable<FileInfo> Archivos(string raiz)
        {
            var pila = new Stack<DirectoryInfo>();
            if (Directory.Exists(raiz)) pila.Push(new DirectoryInfo(raiz));
            while (pila.Count > 0)
            {
                var d = pila.Pop();
                FileInfo[] infs = null; DirectoryInfo[] hijos = null;
                try { infs = d.GetFiles("*.inf"); hijos = d.GetDirectories(); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Avisos.Add(d.Name + ": " + e.Message); }
                if (infs == null || hijos == null) continue;
                foreach (var f in infs) yield return f;
                // Las carpetas ".tmp" son descargas a medias.
                foreach (var h in hijos) if (!h.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) pila.Push(h);
            }
        }

        void Indexar()
        {
            var r = new Dictionary<string, List<Referencia>>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Paquetes)
                foreach (var g in p.Grupos)
                    foreach (var s in g.Secciones)
                        foreach (var e in s.Entradas)
                        {
                            Agregar(r, e.HardwareId, new Referencia { Paquete = p, Grupo = g, Seccion = s, Entrada = e });
                            foreach (var c in e.Compatibles) Agregar(r, c, new Referencia { Paquete = p, Grupo = g, Seccion = s, Entrada = e, Compatible = true });
                        }
            _porId = r;
        }

        static void Agregar(Dictionary<string, List<Referencia>> d, string id, Referencia x)
        {
            if (id.Length == 0) return;
            List<Referencia> l;
            if (!d.TryGetValue(id, out l)) d[id] = l = new List<Referencia>(1);
            l.Add(x);
        }

        /// <summary>Drivers firmados y aplicables, del mejor al peor: coincidencia, luego fecha, luego versión.</summary>
        public List<Candidato> Buscar(Dispositivo d, SistemaInfo s)
        {
            var mejores = new Dictionary<PaqueteInf, Candidato>();
            Action<string[], int> mirar = (ids, baseRango) =>
            {
                for (int i = 0; i < ids.Length; i++)
                {
                    List<Referencia> refs;
                    if (!_porId.TryGetValue(ids[i], out refs)) continue;
                    foreach (var x in refs)
                    {
                        if (!x.Paquete.TieneCatalogo || x.Paquete.EsFirmware || x.Grupo.Para(s) != x.Seccion) continue;
                        int rango = baseRango + (x.Compatible ? 0x1000 : 0) + i;
                        Candidato c;
                        if (mejores.TryGetValue(x.Paquete, out c) && c.Rango <= rango) continue;
                        mejores[x.Paquete] = new Candidato { Paquete = x.Paquete, Descripcion = x.Entrada.Descripcion, IdCoincidente = ids[i], Rango = rango };
                    }
                }
            };
            mirar(d.HardwareIds, 0);
            mirar(d.CompatibleIds, 0x2000);
            return mejores.Values.OrderBy(c => c.Rango).ThenByDescending(c => c.Paquete.Fecha).ThenByDescending(c => c.Paquete.Version)
                .ThenBy(c => c.Paquete.Ruta, StringComparer.OrdinalIgnoreCase).ToList();
        }

        IEnumerable<PaqueteInf> CargarIndice()
        {
            var r = new List<PaqueteInf>();
            if (!File.Exists(RutaIndice)) return r;
            try
            {
                using (var b = new BinaryReader(new BufferedStream(File.OpenRead(RutaIndice), 1 << 16)))
                {
                    if (b.ReadString() != "CITRONELLA" || b.ReadInt32() != FormatoIndice) return r;
                    for (int n = b.ReadInt32(); n > 0; n--)
                    {
                        var p = new PaqueteInf { Ruta = Path.Combine(_base, b.ReadString().Replace('\\', Path.DirectorySeparatorChar)), Clase = b.ReadString(), Proveedor = b.ReadString(), Fecha = new DateTime(b.ReadInt64()), Version = Versiones.Leer(b.ReadString()) ?? new Version(0, 0), TieneCatalogo = b.ReadBoolean(), Tamano = b.ReadInt64(), Modificado = b.ReadInt64() };
                        for (int g = b.ReadInt32(); g > 0; g--)
                        {
                            var gr = new GrupoModelos(); p.Grupos.Add(gr);
                            for (int s = b.ReadInt32(); s > 0; s--)
                            {
                                var se = new SeccionModelos { Decoracion = new Decoracion { Arquitectura = b.ReadString(), Mayor = b.ReadInt32(), Menor = b.ReadInt32(), TipoProducto = b.ReadInt32(), Compilacion = b.ReadInt32() } };
                                gr.Secciones.Add(se);
                                for (int e = b.ReadInt32(); e > 0; e--)
                                {
                                    var en = new EntradaModelo { Descripcion = b.ReadString(), HardwareId = b.ReadString(), Compatibles = new string[b.ReadInt32()] };
                                    for (int c = 0; c < en.Compatibles.Length; c++) en.Compatibles[c] = b.ReadString();
                                    se.Entradas.Add(en);
                                }
                            }
                        }
                        r.Add(p);
                    }
                }
                return r;
            }
            // Un índice dañado (pendrive retirado a medias) solo cuesta volver a leer los .inf.
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is OverflowException || e is FormatException || e is OutOfMemoryException) { return new List<PaqueteInf>(); }
        }

        void GuardarIndice()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RutaIndice));
                var tmp = RutaIndice + ".nuevo";
                using (var b = new BinaryWriter(new BufferedStream(File.Create(tmp), 1 << 16)))
                {
                    b.Write("CITRONELLA"); b.Write(FormatoIndice); b.Write(Paquetes.Count);
                    foreach (var p in Paquetes)
                    {
                        b.Write(p.Ruta.Substring(_base.Length).TrimStart('\\', '/').Replace('/', '\\'));
                        b.Write(p.Clase); b.Write(p.Proveedor); b.Write(p.Fecha.Ticks); b.Write(p.Version.ToString()); b.Write(p.TieneCatalogo); b.Write(p.Tamano); b.Write(p.Modificado);
                        b.Write(p.Grupos.Count);
                        foreach (var g in p.Grupos)
                        {
                            b.Write(g.Secciones.Count);
                            foreach (var s in g.Secciones)
                            {
                                var d = s.Decoracion;
                                b.Write(d.Arquitectura); b.Write(d.Mayor); b.Write(d.Menor); b.Write(d.TipoProducto); b.Write(d.Compilacion);
                                b.Write(s.Entradas.Count);
                                foreach (var e in s.Entradas)
                                {
                                    b.Write(e.Descripcion); b.Write(e.HardwareId); b.Write(e.Compatibles.Length);
                                    foreach (var c in e.Compatibles) b.Write(c);
                                }
                            }
                        }
                    }
                }
                if (File.Exists(RutaIndice)) File.Delete(RutaIndice);
                File.Move(tmp, RutaIndice);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Avisos.Add("No se pudo guardar el índice: " + e.Message); }
        }
    }

    public static class Evaluador
    {
        // 14 = falta reiniciar, 22 = deshabilitado por el usuario: ninguno se arregla cambiando el driver.
        static readonly HashSet<int> Errores = new HashSet<int> { 1, 3, 10, 18, 19, 31, 32, 37, 39, 40, 43, 48, 52 };

        public static Evaluacion Evaluar(Dispositivo d, SistemaInfo s, Biblioteca b)
        {
            var e = new Evaluacion { Dispositivo = d };
            var todos = b.Buscar(d, s);
            // Si ya funciona, un driver de otra clase es un ID repetido entre productos distintos, no una actualización.
            if (d.CodigoError == 0 && d.Clase.Length > 0) todos.RemoveAll(c => !c.Paquete.EsExtension && !c.Paquete.Clase.Equals(d.Clase, StringComparison.OrdinalIgnoreCase));
            e.Mejor = todos.FirstOrDefault(c => !c.Paquete.EsExtension);
            if (e.Mejor != null)
                e.Extensiones = todos.Where(c => c.Paquete.EsExtension && c.Paquete.Proveedor.Equals(e.Mejor.Paquete.Proveedor, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(c => Path.GetFileName(c.Paquete.Ruta), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

            if (d.CodigoError == 28) e.Estado = Estado.FaltaDriver;
            else if (d.CodigoError == 22) e.Estado = Estado.Deshabilitado;
            else if (d.CodigoError == 14) e.Estado = Estado.ReinicioPendiente;
            else if (Errores.Contains(d.CodigoError)) e.Estado = Estado.ConError;
            else if (d.InfActual.Equals("display.inf", StringComparison.OrdinalIgnoreCase)) e.Estado = Estado.Generico;
            else if (e.Mejor != null && EsMasNuevo(e.Mejor, d)) e.Estado = Estado.Actualizable;
            else e.Estado = Estado.Correcto;
            return e;
        }

        static bool EsMasNuevo(Candidato c, Dispositivo d)
        {
            // Solo con hardware ID exacto: un compatible ID podría cambiar un driver bueno por uno genérico.
            if (c.Rango >= 0x1000 || !d.FechaActual.HasValue) return false;
            // Los componentes propios de Windows los mantiene Windows Update.
            if (c.Paquete.Proveedor.Equals("Microsoft", StringComparison.OrdinalIgnoreCase)) return false;
            var actual = Versiones.Leer(d.VersionActual);
            if (actual != null && actual == c.Paquete.Version) return false;
            int f = c.Paquete.Fecha.Date.CompareTo(d.FechaActual.Value.Date);
            return f > 0 || (f == 0 && actual != null && c.Paquete.Version > actual);
        }
    }
}
