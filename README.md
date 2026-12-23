<p align="center"><img src="marca/citronella-logo.jpg" alt="Citronella" width="640"></p>

# Citronella

Programa de pendrive para reparar computadores. Esta primera versión instala drivers sin internet en Windows 10 (1607 o posterior) y Windows 11 de 64 bits.

## Uso

1. Copia `Citronella.exe` a una carpeta del pendrive, por ejemplo `E:\Citronella`.
2. En un equipo **con internet**, ábrelo y entra a **Biblioteca › Descargar o actualizar**. Baja los drivers más recientes del Catálogo de Microsoft Update.
3. En el equipo que vas a reparar, abre `Citronella.exe` e instala lo que aparece marcado. No necesita internet.
4. Si falta algún driver, queda anotado en el pendrive. Vuelve al equipo con internet y usa **Descargar pendientes**.

| Carpeta | Contenido |
|---|---|
| `Drivers` | Biblioteca. Cualquier carpeta con archivos `.inf` firmados sirve |
| `Respaldos` | Drivers guardados de cada equipo; también se usan como biblioteca |
| `Pendientes` | Hardware sin driver, por equipo |
| `Registros` | Todo lo que hizo el programa |

`ids-extra.txt`, junto al programa, agrega hardware a la biblioteca base con el formato `Categoría|Nombre|ID de hardware`.

## Qué cubre la biblioteca base

Son unos 300 chips comunes. Red, Bluetooth, chipset, almacenamiento y audio suman unos 2 GB; video ocupa decenas de GB. Ethernet, Bluetooth, chipset y almacenamiento suelen tener un driver genérico que sirve en cualquier marca. Muchos Wi-Fi, el audio y parte del video se publican por marca de equipo: si el del pendrive no calza, el dispositivo queda en **Pendientes** y se descarga el exacto.

Los paquetes por modelo de Dell, HP o Lenovo se agregan ya extraídos, con **Agregar carpeta**.

## Decisiones de seguridad

- Solo ofrece drivers con catálogo de firma; Windows valida esa firma al instalar.
- Verifica la huella SHA-256 de cada descarga.
- Nunca ofrece actualizaciones de firmware o BIOS.
- Marca por sí solo lo que falta o falla. Las actualizaciones las elige el técnico.
- El resultado se comprueba releyendo el dispositivo, no solo el código de `pnputil`.

## Sin ventana

`Citronella.exe /escanear | /auto | /respaldar | /descargar | /base` (salida: 0 bien, 1 quedó algo pendiente, 2 error).

## Compilar

```bash
dotnet test pruebas/Citronella.Pruebas
dotnet build src/Citronella -c Release -o dist
```

En cada subida, GitHub Actions compila en Windows, abre la ventana e instala un driver real en un dispositivo de prueba.

Para publicar una versión con firma oficial, sigue [docs/firma-oficial.md](docs/firma-oficial.md). `herramientas/firmar.sh` queda para firmas provisionales con un `.pfx` propio. Los certificados y claves nunca se guardan en el repositorio.
