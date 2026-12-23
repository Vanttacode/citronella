# Empaqueta un driver del respaldo en un .cab y comprueba que Citronella.exe lo abre con expand.exe. Requiere Windows PowerShell 5.1.
param([string]$Citronella = 'dist\Citronella.exe')
$ErrorActionPreference = 'Stop'
$exe = Resolve-Path $Citronella
$origen = (Get-ChildItem "$(Split-Path $exe)\Respaldos" -Recurse -Filter mux_mp.inf | Select-Object -First 1).DirectoryName
$trabajo = Join-Path $env:TEMP 'citronella cab'; New-Item $trabajo -ItemType Directory -Force | Out-Null
$ddf = @('.Set CabinetNameTemplate=prueba.cab', ".Set DiskDirectoryTemplate=`"$trabajo`"", '.Set Cabinet=on', '.Set Compress=on') + (Get-ChildItem $origen -File | ForEach-Object { "`"$($_.FullName)`"" })
$ddf | Set-Content "$trabajo\p.ddf" -Encoding ascii
makecab /F "$trabajo\p.ddf" | Out-Null
[void][Reflection.Assembly]::LoadFrom($exe)
$destino = [Citronella.Nucleo.Importador]::Importar("$trabajo\prueba.cab", "$trabajo\Drivers")
$a = (Get-ChildItem $origen -File).Count; $b = (Get-ChildItem $destino -File -Recurse).Count
"Archivos originales: $a, extraídos: $b en $destino"
if ($a -ne $b) { throw 'El .cab no se extrajo completo' }
$p = [Citronella.Nucleo.LectorInf]::Leer((Get-ChildItem $destino -Recurse -Filter mux_mp.inf).FullName)
"Driver leído: $($p.Proveedor) $($p.Version), firmado=$($p.TieneCatalogo)"
if (-not $p.TieneCatalogo) { throw 'Falta el catálogo de firma' }
