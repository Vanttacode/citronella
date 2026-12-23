using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Citronella.Nucleo;
using Xunit;

public sealed class MotorPruebas : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("citronella").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    static string Inf(string fecha, string version, string modelos, string fabricante = "NTamd64.10.0", string clase = "Net", string extra = "") => $@"
; comentario
[Version]
Signature = ""$Windows NT$""
Class = {clase} ; clase
Provider = %P%
CatalogFile = d.cat
DriverVer = {fecha},{version}
[Manufacturer]
%P% = Modelos, {fabricante}
{modelos}
{extra}
[Strings]
P = ""Fabricante; S.A.""
D = ""Tarjeta %X""
";
    void Poner(string nombre, string inf, bool catalogo = true, Encoding e = null)
    {
        var c = Path.Combine(_dir, "Drivers", nombre); Directory.CreateDirectory(c);
        File.WriteAllText(Path.Combine(c, "d.inf"), inf, e ?? Encoding.Latin1);
        if (catalogo) File.WriteAllText(Path.Combine(c, "d.cat"), "x");
    }
    Biblioteca Abrir() { var b = new Biblioteca(_dir); b.Actualizar(null, CancellationToken.None); return b; }

    const string Hw = @"PCI\VEN_10EC&DEV_8168&SUBSYS_12345678", Gen = @"PCI\VEN_10EC&DEV_8168";
    static Dispositivo Red(int error = 28) => new Dispositivo { Id = "1", Nombre = "Ethernet", CodigoError = error, HardwareIds = new[] { Hw + "&REV_15", Hw }, CompatibleIds = new[] { Gen + "&REV_15", Gen } };
    static readonly SistemaInfo W11 = SistemaInfo.Objetivo(26100), W10 = SistemaInfo.Objetivo(19045);
    static string Sec(string deco, params string[] ids) => $"[Modelos.{deco}]\n%D% = Inst, {string.Join(", ", ids)}\n";

    [Fact]
    public void Lee_utf16_comentarios_continuaciones_y_cadenas()
    {
        Poner("a", Inf("01/15/2026", "10.68.115.2026", "[Modelos.NTamd64.10.0]\n%D% = Inst, \\\n  " + Gen + " ; fin\n"), e: Encoding.Unicode);
        var p = Assert.Single(Abrir().Paquetes);
        Assert.Equal("Fabricante; S.A.", p.Proveedor); Assert.Equal("Net", p.Clase);
        Assert.Equal(new DateTime(2026, 1, 15), p.Fecha); Assert.Equal(new Version(10, 68, 115, 2026), p.Version);
        var e = Assert.Single(p.EntradasPara(W11)); Assert.Equal(Gen, e.HardwareId); Assert.Equal("Tarjeta %X", e.Descripcion);
    }

    [Fact]
    public void Usa_solo_la_seccion_que_corresponde_a_cada_windows()
    {
        Poner("a", Inf("01/01/2026", "1.0", Sec("NTamd64.10.0", Hw) + Sec("NTamd64.10.0...22000", @"PCI\OTRO"), "NTamd64.10.0, NTamd64.10.0...22000"));
        var b = Abrir();
        Assert.Single(b.Buscar(Red(), W10)); Assert.Empty(b.Buscar(Red(), W11));
    }

    [Fact]
    public void Ignora_otras_arquitecturas_servidores_y_windows_futuros()
    {
        Poner("arm", Inf("01/01/2026", "1.0", Sec("NTarm64.10.0", Hw), "NTarm64.10.0"));
        Poner("srv", Inf("01/01/2026", "1.0", Sec("NTamd64.10.0.3", Hw), "NTamd64.10.0.3"));
        Poner("fut", Inf("01/01/2026", "1.0", Sec("NTamd64.10.0...26100", Hw), "NTamd64.10.0...26100"));
        Poner("x86", Inf("01/01/2026", "1.0", "[Modelos]\n%D%=Inst," + Hw + "\n", "NTx86"));
        var b = Abrir();
        Assert.Equal(4, b.Paquetes.Count); Assert.Empty(b.Buscar(Red(), W10)); Assert.Single(b.Buscar(Red(), W11));
    }

    [Fact]
    public void Prefiere_coincidencia_exacta_y_luego_fecha()
    {
        Poner("generico", Inf("06/01/2026", "9.0", Sec("NTamd64.10.0", Gen)));
        Poner("viejo", Inf("01/01/2020", "8.0", Sec("NTamd64.10.0", Hw)));
        Poner("nuevo", Inf("01/01/2026", "7.0", Sec("NTamd64.10.0", Hw)));
        var r = Abrir().Buscar(Red(), W11).Select(c => Path.GetFileName(Path.GetDirectoryName(c.Paquete.Ruta)));
        Assert.Equal(new[] { "nuevo", "viejo", "generico" }, r);
    }

    [Fact]
    public void Nunca_ofrece_drivers_sin_firma_ni_firmware()
    {
        Poner("sinfirma", Inf("01/01/2026", "1.0", Sec("NTamd64.10.0", Hw)), catalogo: false);
        Poner("bios", Inf("01/01/2026", "1.0", Sec("NTamd64.10.0", Hw), clase: "Firmware"));
        Assert.Empty(Abrir().Buscar(Red(), W11));
    }

    [Fact]
    public void Clasifica_el_estado_de_cada_dispositivo()
    {
        Poner("a", Inf("01/01/2026", "2.0", Sec("NTamd64.10.0", Hw)));
        Poner("ext", Inf("01/01/2026", "2.0", Sec("NTamd64.10.0", Hw), clase: "Extension"));
        var b = Abrir();
        Func<int, string, string, Evaluacion> ev = (err, f, v) => { var d = Red(err); d.VersionActual = v; d.InfActual = "oem1.inf"; if (f != null) d.FechaActual = DateTime.Parse(f); return Evaluador.Evaluar(d, W11, b); };
        var falta = ev(28, null, "");
        Assert.Equal(Estado.FaltaDriver, falta.Estado); Assert.True(falta.Instalable); Assert.Equal("Net", falta.Mejor.Paquete.Clase); Assert.Single(falta.Extensiones);
        Assert.Equal(Estado.ConError, ev(43, null, "").Estado);
        Assert.Equal(Estado.Deshabilitado, ev(22, null, "").Estado); Assert.False(ev(22, null, "").Instalable);
        Assert.Equal(Estado.Actualizable, ev(0, "2025-01-01", "1.0.0.0").Estado);
        Assert.Equal(Estado.Correcto, ev(0, "2026-01-01", "2.0.0.0").Estado);
        Assert.Equal(Estado.Correcto, ev(0, "2026-06-01", "3.0.0.0").Estado);
    }

    [Fact]
    public void Un_id_compatible_no_cuenta_como_actualizacion()
    {
        Poner("a", Inf("01/01/2026", "2.0", Sec("NTamd64.10.0", Gen)));
        var d = Red(0); d.VersionActual = "1.0.0.0"; d.FechaActual = new DateTime(2020, 1, 1);
        Assert.Equal(Estado.Correcto, Evaluador.Evaluar(d, W11, Abrir()).Estado);
    }

    [Fact]
    public void Un_id_repetido_de_otra_clase_no_reemplaza_lo_que_funciona()
    {
        Poner("bt", Inf("01/01/2026", "2.0", Sec("NTamd64.10.0", Hw), clase: "Bluetooth"));
        var d = Red(0); d.Clase = "Net"; d.VersionActual = "1.0.0.0"; d.FechaActual = new DateTime(2020, 1, 1);
        Assert.Equal(Estado.Correcto, Evaluador.Evaluar(d, W11, Abrir()).Estado);
        d.Clase = "Bluetooth"; Assert.Equal(Estado.Actualizable, Evaluador.Evaluar(d, W11, Abrir()).Estado);
    }

    [Fact]
    public void El_indice_guardado_da_lo_mismo_y_resiste_danos()
    {
        Poner("a", Inf("01/01/2026", "2.0", Sec("NTamd64.10.0", Hw, Gen)));
        Abrir();
        var idx = Path.Combine(_dir, "Drivers", "citronella.idx"); var antes = File.GetLastWriteTimeUtc(idx);
        var c = Assert.Single(Abrir().Buscar(Red(), W11));
        Assert.Equal(antes, File.GetLastWriteTimeUtc(idx)); Assert.True(File.Exists(c.Paquete.Ruta)); Assert.Equal(1, c.Rango);
        var datos = File.ReadAllBytes(idx); File.WriteAllBytes(idx, datos.Take(datos.Length / 2).ToArray());
        Assert.Single(Abrir().Buscar(Red(), W11));
        Directory.Delete(Path.Combine(_dir, "Drivers", "a"), true);
        Assert.Empty(Abrir().Paquetes);
    }

    [Fact]
    public void No_toma_autorun_ni_descargas_a_medias()
    {
        Poner("x.tmp", Inf("01/01/2026", "2.0", Sec("NTamd64.10.0", Hw)));
        File.WriteAllText(Path.Combine(_dir, "Drivers", "autorun.inf"), "[autorun]\nopen=x.exe\n");
        Assert.Empty(Abrir().Paquetes);
    }

    [Fact]
    public void Pendientes_se_guardan_y_se_limpian_al_resolverse()
    {
        var s = new SistemaInfo { Fabricante = "Dell Inc.", Modelo = "Latitude/5400", Serie = "ABC 1", Version = new Version(10, 0, 26100) };
        Pendiente.Guardar(_dir, s, new[] { Red() });
        var p = Assert.Single(Pendiente.Leer(_dir));
        Assert.Equal(26100, p.Sistema.Version.Build); Assert.Equal(Red().HardwareIds, p.Dispositivos[0].HardwareIds);
        Pendiente.Depurar(_dir, Abrir()); Assert.Single(Pendiente.Leer(_dir));
        Poner("a", Inf("01/01/2026", "2.0", Sec("NTamd64.10.0", Hw)));
        Pendiente.Depurar(_dir, Abrir()); Assert.Empty(Pendiente.Leer(_dir));
    }

    [Fact]
    public void Importa_zip_y_rechaza_lo_que_no_sirve()
    {
        Poner("a", Inf("01/01/2026", "2.0", Sec("NTamd64.10.0", Hw)));
        var zip = Path.Combine(_dir, "Paquete Dell.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(_dir, "Drivers", "a"), zip);
        var destino = Path.Combine(_dir, "Drivers");
        Assert.EndsWith("Paquete-Dell", Importador.Importar(zip, destino)); Assert.EndsWith("Paquete-Dell-2", Importador.Importar(zip, destino));
        var vacia = Directory.CreateDirectory(Path.Combine(_dir, "vacia")).FullName;
        Assert.Throws<InvalidDataException>(() => Importador.Importar(vacia, destino));
        Assert.Throws<InvalidOperationException>(() => Importador.Importar(_dir, destino));
        Assert.Empty(Directory.GetDirectories(Path.Combine(destino, "Importados"), "*.tmp"));
    }

    [Fact]
    public void Las_consultas_nombran_el_dispositivo()
    {
        Assert.Equal(new[] { Hw, Gen }, CatalogoMicrosoft.Consultas(Red()));
        Assert.Equal(new[] { @"ACPI\INT34C5" }, CatalogoMicrosoft.Consultas(new Dispositivo { HardwareIds = new[] { @"ACPI\INT34C5", @"*INT34C5" } }));
        var ids = Descargador.IdsComunes(_dir);
        Assert.True(ids.Count > 200); Assert.All(ids, i => Assert.Single(CatalogoMicrosoft.Consultas(new Dispositivo { HardwareIds = new[] { i.Id } })));
        Assert.Equal(ids.Count, ids.Select(i => i.Id).Distinct().Count());
    }
}
