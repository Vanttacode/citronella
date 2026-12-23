using System;
using System.IO;
using System.IO.Compression;

namespace Citronella.Nucleo
{
    /// <summary>Agrega a la biblioteca drivers que el técnico ya tiene: carpeta, .zip o .cab.</summary>
    public static class Importador
    {
        public static string Importar(string origen, string carpetaDrivers)
        {
            if (Directory.Exists(origen) && (Path.GetFullPath(carpetaDrivers) + Path.DirectorySeparatorChar).StartsWith(Path.GetFullPath(origen).TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Esa carpeta contiene la propia biblioteca. Elige solo la carpeta de los drivers.");
            var nombre = Rutas.Limpiar(Directory.Exists(origen) ? new DirectoryInfo(origen).Name : Path.GetFileNameWithoutExtension(origen));
            var destino = Path.Combine(carpetaDrivers, "Importados", nombre);
            for (int i = 2; Directory.Exists(destino); i++) destino = Path.Combine(carpetaDrivers, "Importados", nombre + "-" + i);
            var tmp = destino + ".tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            try
            {
                var ext = Path.GetExtension(origen).ToLowerInvariant();
                if (Directory.Exists(origen)) Copiar(new DirectoryInfo(origen), tmp);
                else if (ext == ".zip") ZipFile.ExtractToDirectory(origen, tmp);
                else if (ext == ".cab") ExpandirCab(origen, tmp);
                else throw new NotSupportedException("Solo se pueden importar carpetas, .zip y .cab.");
                if (Directory.GetFiles(tmp, "*.inf", SearchOption.AllDirectories).Length == 0) throw new InvalidDataException("No contiene ningún driver (.inf). Si es un instalador .exe, extráelo primero.");
                Directory.Move(tmp, destino);
                return destino;
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
        }

        static void Copiar(DirectoryInfo de, string a)
        {
            Directory.CreateDirectory(a);
            foreach (var f in de.GetFiles()) f.CopyTo(Path.Combine(a, f.Name));
            foreach (var d in de.GetDirectories()) Copiar(d, Path.Combine(a, d.Name));
        }

        public static void ExpandirCab(string cab, string destino)
        {
            var r = Proceso.Ejecutar(Proceso.Sistema("expand.exe"), "\"" + cab + "\" -F:* \"" + destino + "\"", TimeSpan.FromMinutes(30));
            if (r.Codigo != 0) throw new IOException("No se pudo abrir " + Path.GetFileName(cab) + ": " + r.Texto);
        }
    }
}
