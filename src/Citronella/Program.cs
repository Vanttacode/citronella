using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Citronella.Interfaz;
using Citronella.Nucleo;

namespace Citronella
{
    static class Program
    {
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

        [STAThread]
        static int Main(string[] args)
        {
            var carpeta = AppDomain.CurrentDomain.BaseDirectory;
            if (args.Length > 0) return Consola(args, carpeta);
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Ventana(new EquipoWindows(), carpeta));
            return 0;
        }

        /// <summary>Modo sin ventana, para automatizar. 0 = bien, 1 = quedó algo pendiente, 2 = error.</summary>
        static int Consola(string[] args, string carpeta)
        {
            AttachConsole(-1);
            var registro = new Registro(carpeta); registro.Linea += Console.WriteLine;
            try
            {
                var orden = args[0].TrimStart('/', '-').ToLowerInvariant();
                if (!new[] { "escanear", "auto", "respaldar", "descargar", "base" }.Contains(orden))
                {
                    Console.WriteLine("Citronella.exe [/escanear | /auto | /respaldar | /descargar | /base]\n  /escanear   muestra los dispositivos con problemas\n  /auto       respalda e instala los drivers que faltan\n  /respaldar  guarda los drivers de este equipo\n  /descargar  descarga el hardware pendiente (con internet)\n  /base       descarga la biblioteca base, sin video (con internet)");
                    return 2;
                }
                var equipo = new EquipoWindows(); var bib = new Biblioteca(carpeta); var inst = new Instalador(equipo, registro, carpeta);
                Action<string, int, int> avance = (t, i, n) => Console.WriteLine("[" + i + "/" + n + "] " + t);

                if (orden == "respaldar") { registro.Escribir("Respaldo: " + (inst.Respaldar(equipo.LeerSistema()) ?? "no hay drivers de terceros")); return 0; }
                if (orden == "descargar" || orden == "base")
                    using (var c = new CatalogoMicrosoft(Path.Combine(carpeta, "Drivers")))
                    {
                        var d = new Descargador(c, registro); int errores = 0;
                        if (orden == "base") errores = d.Base(Descargador.IdsComunes(carpeta).Where(i => i.Categoria != "Video"), avance, CancellationToken.None).GetAwaiter().GetResult().Errores.Count;
                        else foreach (var p in Pendiente.Leer(carpeta)) errores += d.Para(p.Dispositivos, p.Sistema, avance, CancellationToken.None).GetAwaiter().GetResult().Errores.Count;
                        bib.Actualizar(null, CancellationToken.None); Pendiente.Depurar(carpeta, bib);
                        return errores == 0 ? 0 : 1;
                    }

                bib.Actualizar(null, CancellationToken.None);
                var s = equipo.LeerSistema();
                var ev = equipo.LeerDispositivos().Select(d => Evaluador.Evaluar(d, s, bib)).ToList();
                registro.Escribir(s.Titulo + " | " + s.NombreWindows + " " + s.Version + " " + s.Arquitectura + " | " + ev.Count + " dispositivos | " + bib.Paquetes.Count + " drivers en la biblioteca");
                foreach (var e in ev.Where(e => e.TieneProblema || e.Instalable))
                    registro.Escribir(e.Estado + ": " + e.Dispositivo.Nombre + " [" + e.Dispositivo.HardwareIds[0] + "] -> " + (e.Mejor == null ? "sin driver en el pendrive" : e.Mejor.Paquete.Version + " " + e.Mejor.Paquete.Ruta));
                Pendiente.Guardar(carpeta, s, ev.Where(e => e.TieneProblema && e.Mejor == null).Select(e => e.Dispositivo));
                var elegidos = ev.Where(e => e.TieneProblema && e.Instalable).ToList();
                if (orden == "auto" && elegidos.Count > 0)
                {
                    inst.Respaldar(s);
                    var r = inst.Instalar(elegidos, s, bib, avance, CancellationToken.None);
                    if (r.Reiniciar) registro.Escribir("Reinicia el equipo para terminar.");
                    return r.Cuantos(Resultado.Fallo) > 0 || ev.Any(e => e.TieneProblema && e.Mejor == null) ? 1 : 0;
                }
                return ev.Any(e => e.TieneProblema) ? 1 : 0;
            }
            catch (Exception e) { registro.Escribir("ERROR " + e); return 2; }
        }
    }
}
