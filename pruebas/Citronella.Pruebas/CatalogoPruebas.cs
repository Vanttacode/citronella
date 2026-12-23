using System;
using System.Linq;
using Citronella.Nucleo;
using Xunit;

public class CatalogoPruebas
{
    const string Fila = @"<tr id=""91bf41cb-0052-454a-a3cb-13ff62a706a4_R0"" style=""x""><td class=""a""><img/></td><td><a href='#'>
        Intel net Driver Update (24.40.0.4)</a></td><td>Windows 10, Vibranium and later, Servicing Drivers</td><td>Drivers (Networking)</td><td>4/12/2026</td><td>24.40.0.4</td><td><span>23.3 MB</span><span>24467933</span></td><td><input/></td></tr>";
    const string Dialogo = @"downloadInformation[0].files[0].url = 'http://catalog.s.download.windowsupdate.com/d/x/a855de7b_2a7b.cab';
downloadInformation[0].files[0].digest = 'Knt=';
downloadInformation[0].files[0].sha256 = 'Q2Xab=';
downloadInformation[0].files[1].url = 'https://x/y.exe';";
    static string Ficha(string arq, string id) => $@"<div id=""archDiv""><span class=""labelTitle"">Architecture:</span> {arq} </div><div style=""padding""> {id} </div>";
    static readonly SistemaInfo W11 = SistemaInfo.Objetivo(26100);
    static Dispositivo Chip => new Dispositivo { HardwareIds = new[] { @"PCI\VEN_8086&DEV_51F0" }, SoloChip = true };

    [Fact]
    public void Lee_resultados_y_archivos()
    {
        var r = Assert.Single(CatalogoMicrosoft.LeerResultados(Fila));
        Assert.Equal("Intel net Driver Update (24.40.0.4)", r.Titulo); Assert.Equal(new DateTime(2026, 4, 12), r.Fecha); Assert.Equal(new Version(24, 40, 0, 4), r.Version);
        var a = Assert.Single(CatalogoMicrosoft.LeerArchivos(Dialogo));
        Assert.StartsWith("https://catalog", a.Url); Assert.Equal("Q2Xab=", a.Sha256);
    }

    [Fact]
    public void La_ficha_descarta_arquitecturas_y_distingue_variantes()
    {
        Assert.False(CatalogoMicrosoft.FichaSirve(Ficha("ARM64", @"pci\ven_8086&amp;dev_51f0"), Chip, W11, true));
        Assert.True(CatalogoMicrosoft.FichaSirve(Ficha("AMD64", @"pci\ven_8086&amp;dev_51f0"), Chip, W11, false));
        Assert.True(CatalogoMicrosoft.FichaSirve(Ficha("AMD64", @"pci\ven_8086&amp;dev_51f0&amp;rev_01"), Chip, W11, false));
        var marca = Ficha("AMD64", @"pci\ven_8086&amp;dev_51f0&amp;subsys_00948086");
        Assert.False(CatalogoMicrosoft.FichaSirve(marca, Chip, W11, false)); Assert.True(CatalogoMicrosoft.FichaSirve(marca, Chip, W11, true));
    }
}
