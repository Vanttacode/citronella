using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Citronella.Nucleo
{
    /// <summary>Para qué Windows vale una sección de modelos: NTamd64.10.0...22000</summary>
    public struct Decoracion
    {
        public string Arquitectura;
        public int Mayor, Menor, TipoProducto, Compilacion;

        public static bool Leer(string texto, out Decoracion d)
        {
            d = new Decoracion { Arquitectura = "x86" };
            texto = (texto ?? "").Trim();
            if (texto.Length == 0) return true;
            var p = texto.Split('.');
            var nt = p[0].ToLowerInvariant();
            if (nt == "nt" || nt == "ntx86") d.Arquitectura = "x86";
            else if (nt.StartsWith("nt", StringComparison.Ordinal)) d.Arquitectura = nt.Substring(2);
            else return false;
            d.Mayor = Numero(p, 1); d.Menor = Numero(p, 2); d.TipoProducto = Numero(p, 3); d.Compilacion = Numero(p, 5);
            return true;
        }

        static int Numero(string[] p, int i)
        {
            if (i >= p.Length) return 0;
            var s = p[i].Trim();
            int n;
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n) ? n : 0;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        public bool Aplica(SistemaInfo s)
        {
            if (!string.Equals(Arquitectura, s.Arquitectura, StringComparison.OrdinalIgnoreCase)) return false;
            if (TipoProducto != 0 && TipoProducto != s.TipoProducto) return false;
            return new Version(Mayor, Menor, Compilacion) <= new Version(s.Version.Major, s.Version.Minor, Math.Max(0, s.Version.Build));
        }

        public int CompareTo(Decoracion o)
        {
            int c = new Version(Mayor, Menor, Compilacion).CompareTo(new Version(o.Mayor, o.Menor, o.Compilacion));
            return c != 0 ? c : (TipoProducto != 0).CompareTo(o.TipoProducto != 0);
        }
    }

    public sealed class EntradaModelo { public string Descripcion = "", HardwareId = ""; public string[] Compatibles = new string[0]; }
    public sealed class SeccionModelos { public Decoracion Decoracion; public List<EntradaModelo> Entradas = new List<EntradaModelo>(); }

    /// <summary>Un fabricante del .inf. Windows usa solo la sección que mejor calza con el sistema.</summary>
    public sealed class GrupoModelos
    {
        public List<SeccionModelos> Secciones = new List<SeccionModelos>();
        public SeccionModelos Para(SistemaInfo s)
        {
            SeccionModelos mejor = null;
            foreach (var x in Secciones)
                if (x.Decoracion.Aplica(s) && (mejor == null || x.Decoracion.CompareTo(mejor.Decoracion) > 0)) mejor = x;
            return mejor;
        }
    }

    public sealed class PaqueteInf
    {
        public string Ruta = "", Clase = "", Proveedor = "";
        public DateTime Fecha;
        public Version Version = new Version(0, 0);
        /// <summary>Tiene su catálogo de firma al lado. Sin él, Windows de 64 bits lo rechaza.</summary>
        public bool TieneCatalogo;
        public long Tamano, Modificado;
        public List<GrupoModelos> Grupos = new List<GrupoModelos>();

        public bool EsExtension => Clase.Equals("Extension", StringComparison.OrdinalIgnoreCase);
        /// <summary>Actualiza la BIOS/UEFI: demasiado riesgo para una instalación en lote.</summary>
        public bool EsFirmware => Clase.Equals("Firmware", StringComparison.OrdinalIgnoreCase);

        public IEnumerable<EntradaModelo> EntradasPara(SistemaInfo s) =>
            Grupos.Select(g => g.Para(s)).Where(x => x != null).SelectMany(x => x.Entradas);
    }

    public static class LectorInf
    {
        /// <summary>Devuelve null si no es un .inf de driver (por ejemplo autorun.inf).</summary>
        public static PaqueteInf Leer(string ruta)
        {
            var info = new FileInfo(ruta);
            var vecinos = new Lazy<HashSet<string>>(() => new HashSet<string>(Directory.GetFiles(info.DirectoryName, "*").Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase));
            var p = Interpretar(Decodificar(File.ReadAllBytes(ruta)), nombre => vecinos.Value.Contains(nombre));
            if (p == null) return null;
            p.Ruta = ruta; p.Tamano = info.Length; p.Modificado = info.LastWriteTimeUtc.Ticks;
            return p;
        }

        static string Decodificar(byte[] b)
        {
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            if (b.Length >= 4 && b[1] == 0 && b[3] == 0) return Encoding.Unicode.GetString(b);
            return Encoding.GetEncoding(28591).GetString(b);
        }

        public static PaqueteInf Interpretar(string texto, Func<string, bool> existe)
        {
            var sec = Secciones(texto);
            List<string> version, fabricantes;
            if (!sec.TryGetValue("version", out version) || !sec.TryGetValue("manufacturer", out fabricantes)) return null;

            var cadenas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> strs;
            if (sec.TryGetValue("strings", out strs))
                foreach (var l in strs) { string k, v; if (Par(l, out k, out v)) cadenas[Quitar(k)] = Quitar(v); }
            Func<string, string> T = s => Sustituir(Quitar(s), cadenas);

            var p = new PaqueteInf();
            var catalogos = new List<string>();
            foreach (var l in version)
            {
                string k, v;
                if (!Par(l, out k, out v)) continue;
                k = k.ToLowerInvariant();
                if (k == "class") p.Clase = T(v);
                else if (k == "provider") p.Proveedor = T(v);
                else if (k == "driverver")
                {
                    var c = Campos(v);
                    DateTime f;
                    if (DateTime.TryParseExact(T(c[0]).Replace('-', '/'), new[] { "M/d/yyyy", "MM/dd/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out f)) p.Fecha = f;
                    if (c.Count > 1) { p.Version = Versiones.Leer(T(c[1])) ?? p.Version; }
                }
                else if (k == "catalogfile" || k.StartsWith("catalogfile.", StringComparison.Ordinal)) catalogos.Add(T(v));
            }
            if (p.Clase.Length == 0) return null;
            p.TieneCatalogo = catalogos.Any(c => c.Length > 0 && existe(c));

            foreach (var l in fabricantes)
            {
                string k, v;
                if (!Par(l, out k, out v)) v = l;
                var c = Campos(v);
                var nombre = T(c[0]);
                if (nombre.Length == 0) continue;
                var grupo = new GrupoModelos();
                // La sección sin decorar vale solo para x86, igual que en Windows.
                foreach (var deco in new[] { "" }.Concat(c.Skip(1).Select(T)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    Decoracion d; List<string> modelos;
                    if (!Decoracion.Leer(deco, out d)) continue;
                    if (!sec.TryGetValue(deco.Length == 0 ? nombre : nombre + "." + deco, out modelos)) modelos = new List<string>();
                    // Una sección declarada pero vacía también cuenta: así un .inf excluye versiones de Windows.
                    if (deco.Length == 0 && modelos.Count == 0) continue;
                    var s = new SeccionModelos { Decoracion = d };
                    foreach (var m in modelos)
                    {
                        string desc, resto;
                        if (!Par(m, out desc, out resto)) continue;
                        var ids = Campos(resto).Skip(1).Select(T).ToList();
                        if (ids.Count == 0) continue;
                        s.Entradas.Add(new EntradaModelo { Descripcion = T(desc), HardwareId = ids[0], Compatibles = ids.Skip(1).Where(x => x.Length > 0).ToArray() });
                    }
                    grupo.Secciones.Add(s);
                }
                if (grupo.Secciones.Any(s => s.Entradas.Count > 0)) p.Grupos.Add(grupo);
            }
            return p;
        }

        static Dictionary<string, List<string>> Secciones(string texto)
        {
            var r = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            List<string> actual = null;
            var previo = "";
            foreach (var cruda in texto.Split('\n'))
            {
                var l = previo + SinComentario(cruda).Trim();
                previo = "";
                if (l.EndsWith("\\", StringComparison.Ordinal) && !l.StartsWith("[", StringComparison.Ordinal)) { previo = l.Substring(0, l.Length - 1); continue; }
                if (l.Length == 0) continue;
                if (l[0] == '[')
                {
                    int fin = l.IndexOf(']');
                    var nombre = l.Substring(1, (fin < 0 ? l.Length : fin) - 1).Trim();
                    if (!r.TryGetValue(nombre, out actual)) r[nombre] = actual = new List<string>();
                }
                else if (actual != null) actual.Add(l);
            }
            return r;
        }

        static string SinComentario(string l)
        {
            bool comillas = false;
            for (int i = 0; i < l.Length; i++)
            {
                if (l[i] == '"') comillas = !comillas;
                else if (l[i] == ';' && !comillas) return l.Substring(0, i);
            }
            return l;
        }

        static bool Par(string l, out string clave, out string valor)
        {
            bool comillas = false;
            for (int i = 0; i < l.Length; i++)
            {
                if (l[i] == '"') comillas = !comillas;
                else if (l[i] == '=' && !comillas) { clave = l.Substring(0, i).Trim(); valor = l.Substring(i + 1).Trim(); return true; }
            }
            clave = valor = ""; return false;
        }

        static List<string> Campos(string s)
        {
            var r = new List<string>(); var a = new StringBuilder(); bool comillas = false;
            foreach (var c in s)
            {
                if (c == '"') comillas = !comillas;
                if (c == ',' && !comillas) { r.Add(a.ToString().Trim()); a.Clear(); } else a.Append(c);
            }
            r.Add(a.ToString().Trim());
            return r;
        }

        static string Quitar(string s)
        {
            s = s.Trim();
            return s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"' ? s.Substring(1, s.Length - 2).Replace("\"\"", "\"") : s;
        }

        static string Sustituir(string s, Dictionary<string, string> cadenas)
        {
            int i = s.IndexOf('%');
            if (i < 0) return s;
            var r = new StringBuilder(s, 0, i, s.Length + 32);
            while (i < s.Length)
            {
                int j = s[i] == '%' ? s.IndexOf('%', i + 1) : -1;
                string v;
                if (j > i && cadenas.TryGetValue(s.Substring(i + 1, j - i - 1), out v)) { r.Append(v); i = j + 1; }
                else r.Append(s[i++]);
            }
            return r.ToString();
        }
    }

    public static class Versiones
    {
        /// <summary>Lee "31.0.101.2125" tolerando partes faltantes; null si no es una versión.</summary>
        public static Version Leer(string s)
        {
            var n = new int[4]; var p = (s ?? "").Trim().Split('.');
            if (p.Length > 4) return null;
            for (int i = 0; i < p.Length; i++)
                if (!int.TryParse(p[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return null;
            return new Version(n[0], n[1], n[2], n[3]);
        }
    }
}
