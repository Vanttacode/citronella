#!/usr/bin/env bash
# Firma un .exe con un certificado .pfx (requiere osslsigncode).
#   CITRONELLA_PFX=cert.pfx CITRONELLA_PFX_CLAVE=... herramientas/firmar.sh entrada.exe salida.exe
# CITRONELLA_SELLO agrega un sello de tiempo, por ejemplo http://timestamp.digicert.com
set -euo pipefail
: "${CITRONELLA_PFX:?Falta la ruta del certificado .pfx}"
clave=$(mktemp); trap 'rm -f "$clave"' EXIT
printf %s "${CITRONELLA_PFX_CLAVE:-}" > "$clave"
sello=(); [ -n "${CITRONELLA_SELLO:-}" ] && sello=(-ts "$CITRONELLA_SELLO")
rm -f "$2"
osslsigncode sign -pkcs12 "$CITRONELLA_PFX" -readpass "$clave" -h sha256 -n "Citronella" "${sello[@]}" -in "$1" -out "$2"
