using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading;

namespace Citronella.Nucleo
{
    public enum Resultado { Instalado, SinCambios, NecesitaReinicio, Fallo }

    public sealed class ResultadoDispositivo { public string Dispositivo = "", Detalle = ""; public Resultado Resultado; }

    public sealed class Informe
    {
        public List<ResultadoDispositivo> Dispositivos = new List<ResultadoDispositivo>();
        public bool Reiniciar;
        public int Cuantos(Resultado r) => Dispositivos.Count(d => d.Resultado == r);
    }

    /// <summary>Instala, respalda y restaura con pnputil, la herramienta oficial de Windows.</summary>
    public sealed class Instalador
    {
        const int Listo = 0, SinMejora = 259, Reinicio = 3010, ReinicioIniciado = 1641;
        readonly IEquipo _equipo; readonly Registro _registro; readonly string _base;
        static readonly TimeSpan Limite = TimeSpan.FromMinutes(15);

        public Instalador(IEquipo equipo, Registro registro, string carpetaBase) { _equipo = equipo; _registro = registro; _base = carpetaBase; }

        public Informe Instalar(IList<Evaluacion> elegidos, SistemaInfo sistema, Biblioteca biblioteca, Action<string, int, int> progreso, CancellationToken ct)
        {
            var informe = new Informe();
            var codigos = new Dictionary<string, SalidaProceso>(StringComparer.OrdinalIgnoreCase);
            Pasar(elegidos, codigos, informe, progreso, ct);

            progreso?.Invoke("Comprobando el resultado", 1, 1);
            Buscar();
            var despues = Leer();

            // Algunos drivers crean dispositivos nuevos (componentes de audio, gráficos...) que también necesitan el suyo.
            var antes = new HashSet<string>(elegidos.Select(e => e.Dispositivo.Id), StringComparer.OrdinalIgnoreCase);
            var nuevos = despues.Values.Where(d => d.CodigoError == 28 && !antes.Contains(d.Id) && d.Id.StartsWith("SWC\\", StringComparison.OrdinalIgnoreCase))
                .Select(d => Evaluador.Evaluar(d, sistema, biblioteca)).Where(e => e.Instalable).ToList();
            if (nuevos.Count > 0 && !ct.IsCancellationRequested)
            {
                Pasar(nuevos, codigos, informe, progreso, ct);
                despues = Leer();
            }

            foreach (var e in elegidos.Concat(nuevos)) informe.Dispositivos.Add(Comparar(e, despues, codigos));
            foreach (var d in informe.Dispositivos) _registro.Escribir(d.Resultado + ": " + d.Dispositivo + " - " + d.Detalle);
            return informe;
        }

        void Pasar(IList<Evaluacion> lista, Dictionary<string, SalidaProceso> codigos, Informe informe, Action<string, int, int> progreso, CancellationToken ct)
        {
            // Primero el driver base; las extensiones lo personalizan. Un .inf sirve a varios dispositivos: se instala una vez.
            var infs = lista.Select(e => e.Mejor).Concat(lista.SelectMany(e => e.Extensiones)).Select(c => c.Paquete.Ruta)
                .Distinct(StringComparer.OrdinalIgnoreCase).Where(r => !codigos.ContainsKey(r)).ToList();
            for (int i = 0; i < infs.Count; i++)
            {
                if (ct.IsCancellationRequested) return;
                progreso?.Invoke("Instalando " + Path.GetFileName(infs[i]), i, infs.Count);
                _registro.Escribir("Instalando " + infs[i]);
                SalidaProceso s;
                try { s = Proceso.Ejecutar(Proceso.Sistema("pnputil.exe"), "/add-driver \"" + infs[i] + "\" /install", Limite); }
                catch (TimeoutException e) { s = new SalidaProceso { Codigo = -1, Texto = e.Message }; }
                _registro.Escribir("pnputil terminó con código " + s.Codigo + Environment.NewLine + s.Texto);
                if (s.Codigo == Reinicio || s.Codigo == ReinicioIniciado) informe.Reiniciar = true;
                codigos[infs[i]] = s;
            }
        }

        static ResultadoDispositivo Comparar(Evaluacion e, Dictionary<string, Dispositivo> despues, Dictionary<string, SalidaProceso> codigos)
        {
            var r = new ResultadoDispositivo { Dispositivo = e.Mejor.Descripcion.Length > 0 ? e.Mejor.Descripcion : e.Dispositivo.Nombre, Resultado = Resultado.Fallo };
            SalidaProceso s; Dispositivo d;
            if (!codigos.TryGetValue(e.Mejor.Paquete.Ruta, out s)) { r.Resultado = Resultado.SinCambios; r.Detalle = "Cancelado antes de instalar"; return r; }
            if (s.Codigo == Reinicio || s.Codigo == ReinicioIniciado) { r.Resultado = Resultado.NecesitaReinicio; r.Detalle = "Se completa al reiniciar"; return r; }
            if (s.Codigo != Listo && s.Codigo != SinMejora) { r.Detalle = "Windows rechazó el driver (código " + s.Codigo + "). " + UltimaLinea(s.Texto); return r; }
            // El código de pnputil no basta: manda el estado real del dispositivo.
            if (!despues.TryGetValue(e.Dispositivo.Id, out d)) { r.Resultado = Resultado.Instalado; r.Detalle = "El dispositivo se volvió a detectar con otro identificador"; return r; }
            if (d.CodigoError == 14) { r.Resultado = Resultado.NecesitaReinicio; r.Detalle = "Se completa al reiniciar"; }
            else if (d.CodigoError != 0) r.Detalle = "Sigue con el error " + d.CodigoError;
            else if (d.VersionActual != e.Dispositivo.VersionActual || d.InfActual != e.Dispositivo.InfActual || e.Dispositivo.CodigoError != 0) { r.Resultado = Resultado.Instalado; r.Detalle = "Versión " + (d.VersionActual.Length > 0 ? d.VersionActual : e.Mejor.Paquete.Version.ToString()); }
            else { r.Resultado = Resultado.SinCambios; r.Detalle = "Windows conservó el driver actual porque lo considera igual o mejor"; }
            return r;
        }

        static string UltimaLinea(string t) => t.Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.Length > 0) ?? "";

        void Buscar()
        {
            // /scan-devices existe desde Windows 10 2004; en versiones anteriores solo devuelve error y no afecta.
            try { Proceso.Ejecutar(Proceso.Sistema("pnputil.exe"), "/scan-devices", TimeSpan.FromMinutes(2)); } catch (TimeoutException) { }
            Thread.Sleep(3000);
        }

        Dictionary<string, Dispositivo> Leer()
        {
            var r = new Dictionary<string, Dispositivo>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in _equipo.LeerDispositivos()) r[d.Id] = d;
            return r;
        }

        public static string NombreRespaldo(SistemaInfo s) => Rutas.Limpiar(s.Titulo) + "_" + Rutas.Limpiar(s.Serie);

        /// <summary>Copia todos los drivers instalados por terceros. Devuelve la carpeta.</summary>
        public string Respaldar(SistemaInfo s)
        {
            var destino = Path.Combine(_base, "Respaldos", NombreRespaldo(s) + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            // Con ".tmp" un respaldo interrumpido nunca se confunde con uno completo.
            Directory.CreateDirectory(destino + ".tmp");
            var r = Proceso.Ejecutar(Proceso.Sistema("pnputil.exe"), "/export-driver * \"" + destino + ".tmp\"", TimeSpan.FromMinutes(60));
            _registro.Escribir("Respaldo de drivers: código " + r.Codigo + Environment.NewLine + r.Texto);
            int n = Directory.GetFiles(destino + ".tmp", "*.inf", SearchOption.AllDirectories).Length;
            if (n == 0 && (r.Codigo == Listo || r.Codigo == SinMejora)) { Directory.Delete(destino + ".tmp", true); return null; }
            if (r.Codigo != Listo) throw new IOException("El respaldo no se completó (código " + r.Codigo + "). " + UltimaLinea(r.Texto));
            File.WriteAllText(Path.Combine(destino + ".tmp", "equipo.txt"), s.Titulo + Environment.NewLine + "Serie: " + s.Serie + Environment.NewLine + s.NombreWindows + " " + s.Version + Environment.NewLine + n + " drivers" + Environment.NewLine);
            Directory.Move(destino + ".tmp", destino);
            return destino;
        }

        public bool Restaurar(string carpeta)
        {
            var r = Proceso.Ejecutar(Proceso.Sistema("pnputil.exe"), "/add-driver \"" + Path.Combine(carpeta, "*.inf") + "\" /subdirs /install", TimeSpan.FromMinutes(60));
            _registro.Escribir("Restauración de " + carpeta + ": código " + r.Codigo + Environment.NewLine + r.Texto);
            if (r.Codigo != Listo && r.Codigo != SinMejora && r.Codigo != Reinicio && r.Codigo != ReinicioIniciado)
                throw new IOException("Algunos drivers no se restauraron (código " + r.Codigo + "). El detalle está en el registro.");
            return r.Codigo == Reinicio || r.Codigo == ReinicioIniciado;
        }

        /// <summary>Crea un punto de restauración; false si Windows lo tiene desactivado.</summary>
        public bool PuntoDeRestauracion()
        {
            try
            {
                using (var c = new ManagementClass(@"root\default", "SystemRestore", null))
                using (var p = c.GetMethodParameters("CreateRestorePoint"))
                {
                    p["Description"] = "Citronella: antes de instalar drivers"; p["RestorePointType"] = 10; p["EventType"] = 100;
                    using (var r = c.InvokeMethod("CreateRestorePoint", p, null)) return Convert.ToInt32(r["ReturnValue"]) == 0;
                }
            }
            catch (Exception e) when (e is ManagementException || e is System.Runtime.InteropServices.COMException || e is UnauthorizedAccessException) { _registro.Escribir("Sin punto de restauración: " + e.Message); return false; }
        }
    }
}
