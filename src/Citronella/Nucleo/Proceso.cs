using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Citronella.Nucleo
{
    public sealed class SalidaProceso { public int Codigo; public string Texto = ""; }

    public static class Proceso
    {
        public static string Sistema(string exe) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

        public static SalidaProceso Ejecutar(string exe, string argumentos, TimeSpan limite)
        {
            var texto = new StringBuilder();
            using (var p = new Process())
            {
                p.StartInfo = new ProcessStartInfo(exe, argumentos) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                DataReceivedEventHandler leer = (s, e) => { if (e.Data != null) lock (texto) texto.AppendLine(e.Data); };
                p.OutputDataReceived += leer; p.ErrorDataReceived += leer;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                // No se mata el proceso: cortar una instalación de driver a medias es peor que esperarla.
                if (!p.WaitForExit((int)limite.TotalMilliseconds)) throw new TimeoutException(Path.GetFileName(exe) + " no terminó en " + (int)limite.TotalMinutes + " minutos y sigue trabajando.");
                p.WaitForExit();
                lock (texto) return new SalidaProceso { Codigo = p.ExitCode, Texto = texto.ToString().Trim() };
            }
        }
    }

    /// <summary>Registro en pantalla y en el pendrive.</summary>
    public sealed class Registro
    {
        readonly string _archivo; readonly object _llave = new object();
        public event Action<string> Linea;
        public Registro(string carpetaBase)
        {
            _archivo = Path.Combine(carpetaBase, "Registros", DateTime.Now.ToString("yyyy-MM-dd") + "_" + Rutas.Limpiar(Environment.MachineName) + ".log");
        }
        public void Escribir(string texto)
        {
            var l = DateTime.Now.ToString("HH:mm:ss") + "  " + texto;
            lock (_llave)
            {
                try { Directory.CreateDirectory(Path.GetDirectoryName(_archivo)); File.AppendAllText(_archivo, l + Environment.NewLine, Encoding.UTF8); }
                catch (IOException) { } catch (UnauthorizedAccessException) { } // pendrive protegido contra escritura
            }
            Linea?.Invoke(l);
        }
    }

    public static class Rutas
    {
        public static string Limpiar(string s)
        {
            var b = new StringBuilder();
            foreach (var c in (s ?? "").Trim()) b.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : '-');
            var r = b.ToString().Trim('-', '.');
            return r.Length == 0 ? "sin-nombre" : r.Length > 60 ? r.Substring(0, 60) : r;
        }
    }
}
