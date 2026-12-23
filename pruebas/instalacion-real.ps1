# Prueba de punta a punta: deja un dispositivo sin driver y comprueba que Citronella lo instala desde su biblioteca.
# Cambia los drivers del equipo: solo para máquinas desechables de integración continua.
param([string]$Citronella = 'dist\Citronella.exe')
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Esta prueba modifica los drivers del equipo. Solo se ejecuta en GitHub Actions.' }

Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class Raiz {
  [StructLayout(LayoutKind.Sequential)] struct Info { public int Tam; public Guid Clase; public int Inst; public IntPtr R; }
  [DllImport("setupapi.dll", SetLastError=true)] static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid c, IntPtr h);
  [DllImport("setupapi.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern bool SetupDiCreateDeviceInfoW(IntPtr s, string n, ref Guid c, string d, IntPtr h, int f, ref Info i);
  [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr s, ref Info i, int p, byte[] b, int t);
  [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiCallClassInstaller(int f, IntPtr s, ref Info i);
  static void V(bool b) { if (!b) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()); }
  public static void Crear(string nombre, string hwid, string clase) {
    var g = new Guid(clase); var s = SetupDiCreateDeviceInfoList(ref g, IntPtr.Zero);
    var i = new Info(); i.Tam = Marshal.SizeOf(typeof(Info));
    V(SetupDiCreateDeviceInfoW(s, nombre, ref g, null, IntPtr.Zero, 1, ref i));
    var b = Encoding.Unicode.GetBytes(hwid + "\0\0");
    V(SetupDiSetDeviceRegistryPropertyW(s, ref i, 1, b, b.Length));
    V(SetupDiCallClassInstaller(0x19, s, ref i));
    // CONFIGFLAG_FAILEDINSTALL: la marca que Windows pone cuando no encuentra driver (código 28).
    V(SetupDiSetDeviceRegistryPropertyW(s, ref i, 0x0A, BitConverter.GetBytes(0x40), 4));
  }
}
'@

$base = Split-Path (Resolve-Path $Citronella)
$inf = Get-ChildItem "$base\Respaldos" -Recurse -Filter mux_mp.inf | Select-Object -First 1
if (-not $inf) { throw 'El respaldo no contiene mux_mp.inf' }
$texto = Get-Content $inf.FullName
$texto | Select-String '^\s*(Class|Provider|DriverVer|CatalogFile)|Manufacturer|NTamd64|DeviceDesc' | Select-Object -First 25
$linea = $texto | Where-Object { $_ -match '^\s*%[^%]+%\s*=\s*[^,]+,\s*([^\s,;]+)' -and $_ -notmatch 'NTamd64' } | Select-Object -First 1
$hwid = ($linea -replace '^[^,]+,\s*', '' -split '[,;\s]')[0]
"Dispositivo de prueba: $hwid"

# Se borra de Windows para que solo exista en la biblioteca de Citronella.
$oem = (Get-WindowsDriver -Online | Where-Object { $_.OriginalFileName -like '*\mux_mp.inf' }).Driver
"Quitando $oem"; pnputil /delete-driver $oem /uninstall /force
# Sin clase, como cualquier hardware que Windows todavía no reconoce.
[Raiz]::Crear('CITRONELLA', $hwid, '00000000-0000-0000-0000-000000000000')
pnputil /restart-device "ROOT\CITRONELLA\0000"
pnputil /scan-devices
$ver = { Get-CimInstance Win32_PnPEntity | Where-Object { $_.HardwareID -contains $hwid } | Select-Object Name, DeviceID, ConfigManagerErrorCode, Service }
for ($i = 0; $i -lt 10; $i++) { $antes = & $ver; if ($antes.ConfigManagerErrorCode) { break }; Start-Sleep 3 }
$antes | Format-List
if (-not $antes) { throw 'No se creó el dispositivo de prueba' }
if ($antes.ConfigManagerErrorCode -eq 0) { throw 'El dispositivo ya tenía driver: la prueba no sirve' }

$p = Start-Process $Citronella /auto -Wait -PassThru -NoNewWindow
"Citronella /auto terminó con código $($p.ExitCode)"
$despues = & $ver; $despues | Format-List
if ($despues.ConfigManagerErrorCode -ne 0) { throw "El dispositivo sigue con error $($despues.ConfigManagerErrorCode)" }
'Driver instalado desde la biblioteca.'
