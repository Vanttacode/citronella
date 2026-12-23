using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Citronella.Nucleo
{
    /// <summary>
    /// Hardware sin driver que se anota en el pendrive. Al conectar el pendrive en un PC con internet se descarga lo anotado.
    /// </summary>
    public sealed class Pendiente
    {
        public string Equipo = ""; public SistemaInfo Sistema = new SistemaInfo(); public List<Dispositivo> Dispositivos = new List<Dispositivo>();
        public string Archivo = "";

        static string Carpeta(string b) => Path.Combine(b, "Pendientes");

        /// <summary>Reemplaza lo anotado antes para el mismo equipo; si ya no falta nada, lo borra.</summary>
        public static void Guardar(string carpetaBase, SistemaInfo s, IEnumerable<Dispositivo> faltantes)
        {
            var archivo = Path.Combine(Carpeta(carpetaBase), Instalador.NombreRespaldo(s) + ".txt");
            Escribir(new Pendiente { Archivo = archivo, Equipo = s.Titulo, Sistema = s, Dispositivos = faltantes.ToList() });
        }

        public static void Escribir(Pendiente p)
        {
            if (p.Dispositivos.Count == 0) { if (File.Exists(p.Archivo)) File.Delete(p.Archivo); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(p.Archivo));
            var l = new List<string> { "equipo\t" + Plano(p.Equipo), "windows\t" + p.Sistema.Version + "\t" + p.Sistema.Arquitectura + "\t" + p.Sistema.TipoProducto };
            l.AddRange(p.Dispositivos.Select(d => "dispositivo\t" + Plano(d.Nombre) + "\t" + string.Join("|", d.HardwareIds) + "\t" + string.Join("|", d.CompatibleIds)));
            File.WriteAllLines(p.Archivo, l, Encoding.UTF8);
        }

        public static List<Pendiente> Leer(string carpetaBase)
        {
            var r = new List<Pendiente>();
            if (!Directory.Exists(Carpeta(carpetaBase))) return r;
            foreach (var f in Directory.GetFiles(Carpeta(carpetaBase), "*.txt"))
            {
                var p = new Pendiente { Archivo = f };
                foreach (var c in File.ReadAllLines(f, Encoding.UTF8).Select(x => x.Split('\t')))
                {
                    if (c[0] == "equipo" && c.Length > 1) p.Equipo = c[1];
                    else if (c[0] == "windows" && c.Length > 3) p.Sistema = new SistemaInfo { Version = Versiones.Leer(c[1]) ?? new Version(10, 0, 19045), Arquitectura = c[2], TipoProducto = c[3] == "3" ? 3 : c[3] == "2" ? 2 : 1 };
                    else if (c[0] == "dispositivo" && c.Length > 3) p.Dispositivos.Add(new Dispositivo { Nombre = c[1], HardwareIds = Ids(c[2]), CompatibleIds = Ids(c[3]), CodigoError = 28 });
                }
                if (p.Dispositivos.Count > 0) r.Add(p);
            }
            return r;
        }
        /// <summary>Quita lo que la biblioteca ya puede resolver.</summary>
        public static void Depurar(string carpetaBase, Biblioteca b)
        {
            foreach (var p in Leer(carpetaBase))
            {
                int antes = p.Dispositivos.Count;
                p.Dispositivos.RemoveAll(d => Evaluador.Evaluar(d, p.Sistema, b).Mejor != null);
                if (p.Dispositivos.Count != antes) Escribir(p);
            }
        }

        static string[] Ids(string s) => s.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
        static string Plano(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}
