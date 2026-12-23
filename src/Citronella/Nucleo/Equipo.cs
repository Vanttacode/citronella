using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;

namespace Citronella.Nucleo
{
    /// <summary>Lee el equipo real mediante WMI.</summary>
    public sealed class EquipoWindows : IEquipo
    {
        public SistemaInfo LeerSistema()
        {
            var s = new SistemaInfo();
            foreach (var o in Consultar("SELECT Caption, Version, ProductType FROM Win32_OperatingSystem"))
            {
                s.NombreWindows = Texto(o, "Caption"); s.TipoProducto = Entero(o, "ProductType");
                s.Version = Versiones.Leer(Texto(o, "Version")) ?? s.Version;
            }
            foreach (var o in Consultar("SELECT Manufacturer, Model FROM Win32_ComputerSystem")) { s.Fabricante = Texto(o, "Manufacturer"); s.Modelo = Texto(o, "Model"); }
            foreach (var o in Consultar("SELECT SerialNumber, SMBIOSBIOSVersion FROM Win32_BIOS")) { s.Serie = Texto(o, "SerialNumber"); s.Bios = Texto(o, "SMBIOSBIOSVersion"); }
            foreach (var o in Consultar("SELECT Manufacturer, Product FROM Win32_BaseBoard")) s.Placa = (Texto(o, "Manufacturer") + " " + Texto(o, "Product")).Trim();
            foreach (var o in Consultar("SELECT Name FROM Win32_Processor")) s.Procesador = Texto(o, "Name");
            var a = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "AMD64";
            s.Arquitectura = a.ToLowerInvariant();
            return s;
        }

        public List<Dispositivo> LeerDispositivos()
        {
            var firmados = new Dictionary<string, ManagementBaseObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in Consultar("SELECT DeviceID, DriverVersion, DriverDate, DriverProviderName, InfName FROM Win32_PnPSignedDriver"))
                if (Texto(o, "DeviceID").Length > 0) firmados[Texto(o, "DeviceID")] = o;

            var r = new List<Dispositivo>();
            foreach (var o in Consultar("SELECT * FROM Win32_PnPEntity"))
            {
                var d = new Dispositivo { Id = Texto(o, "DeviceID"), Nombre = Texto(o, "Name"), Clase = Texto(o, "PNPClass"), HardwareIds = Lista(o, "HardwareID"), CompatibleIds = Lista(o, "CompatibleID"), CodigoError = Entero(o, "ConfigManagerErrorCode") };
                if (d.HardwareIds.Length == 0) continue;
                if (d.Nombre.Length == 0) d.Nombre = d.HardwareIds[0];
                ManagementBaseObject f;
                if (firmados.TryGetValue(d.Id, out f))
                {
                    d.VersionActual = Texto(f, "DriverVersion"); d.ProveedorActual = Texto(f, "DriverProviderName"); d.InfActual = Texto(f, "InfName");
                    // Solo la fecha: convertir la zona horaria la correría un día.
                    DateTime fecha; var t = Texto(f, "DriverDate");
                    if (t.Length >= 8 && DateTime.TryParseExact(t.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out fecha)) d.FechaActual = fecha;
                }
                r.Add(d);
            }
            return r;
        }

        static IEnumerable<ManagementBaseObject> Consultar(string wql)
        {
            using (var b = new ManagementObjectSearcher(@"root\cimv2", wql))
            using (var c = b.Get())
                return c.Cast<ManagementBaseObject>().ToList();
        }
        static object Valor(ManagementBaseObject o, string n) { try { return o[n]; } catch (ManagementException) { return null; } }
        static string Texto(ManagementBaseObject o, string n) => (Valor(o, n) as string ?? "").Trim();
        static int Entero(ManagementBaseObject o, string n) { var v = Valor(o, n); return v == null ? 0 : Convert.ToInt32(v, CultureInfo.InvariantCulture); }
        static string[] Lista(ManagementBaseObject o, string n) => (Valor(o, n) as string[]) ?? new string[0];
    }
}
