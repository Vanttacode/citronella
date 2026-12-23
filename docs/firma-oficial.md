# Firma oficial de Citronella

Con esto Windows mostrará **tu nombre legal** como editor en lugar de «editor desconocido». La firma ocurre en la nube de SSL.com: la clave nunca pasa por tu computador ni por el repositorio.

## Qué comprar

| Concepto | Precio publicado (diciembre de 2026) |
|---|---|
| Certificado **IV Code Signing** (persona, sin empresa), 1 año | USD 129 |
| **eSigner para IV/OV, nivel 1**: 240 firmas al año | USD 180 al año, o USD 20 al mes |

Los primeros 30 días de eSigner no tienen costo. No hace falta la validación acelerada ni el token YubiKey. Elige **IV**, no EV: EV exige empresa y ya no evita SmartScreen.

Desde marzo de 2026 un certificado dura como máximo 458 días. Si compras varios años, hay que reemitirlo dentro del período, sin pagar de nuevo.

## Pasos

### 1. Cuenta e identidad (lo haces tú)

1. Crea una cuenta en <https://www.ssl.com> con tu nombre exactamente como aparece en tu documento y activa la verificación en dos pasos.
2. Compra **IV Code Signing**, 1 año, con **eSigner Cloud Signing**, nivel 1.
3. En el *Dashboard*, abre **perform identity verification**. Con el teléfono fotografías tu documento y te tomas una selfie. En Latinoamérica aceptan pasaporte, cédula o documento nacional y licencia de conducir. Pueden pedir otro documento si el tuyo no muestra tu dirección, y una llamada de confirmación.
4. Aprueba tu nombre y país desde el correo que te envían. La validación normal tarda de 3 a 5 días.

> Antes de pagar, escribe a support@ssl.com para confirmar que emiten IV Code Signing en tu país con tu documento.

### 2. Activar la firma en la nube

1. En la orden emitida (dice *eSigner Ready*), crea un PIN de 4 dígitos.
2. Aparece un código QR **una sola vez**. Escanéalo con Google Authenticator o Authy y **copia también el código secreto en texto** (*TOTP secret*). Guárdalo en un gestor de contraseñas.

### 3. Guardar las claves en GitHub

En el repositorio: **Settings › Environments › New environment**, con el nombre `firma`.

1. Marca **Required reviewers** y agrégate: nada se firma sin que lo apruebes.
2. En **Deployment branches and tags**, elige *Selected* y agrega la regla de etiqueta `v*`.
3. En **Environment secrets**, crea:

| Nombre | Valor |
|---|---|
| `ES_USERNAME` | Tu usuario de SSL.com |
| `ES_PASSWORD` | Tu contraseña de SSL.com |
| `ES_TOTP_SECRET` | El código secreto del paso 2 |
| `ES_CREDENTIAL_ID` | Solo si tienes más de un certificado |

No pegues estas claves en un chat, un correo ni un archivo del repositorio.

### 4. Publicar una versión

1. Sube `<Version>` en `src/Citronella/Citronella.csproj`.
2. Crea la etiqueta con el mismo número:

```bash
git tag v1.0.1 && git push origin v1.0.1
```

GitHub compila, prueba, espera tu aprobación, firma, comprueba en Windows que la firma sea válida y tenga sello de tiempo, y publica `Citronella.exe` en **Releases**. Si algo falla, no se publica nada.

## Ensayo gratis, antes de comprar

Crea el entorno `firma-prueba` con los mismos nombres de claves y los datos públicos de demostración de SSL.com: <https://www.ssl.com/guide/esigner-demo-credentials-and-certificates/> (el secreto del certificado **EV Code Signing**). Luego, **Actions › Publicar versión firmada › Run workflow**. Ese `.exe` no es de confianza y no se publica.

El botón *Run workflow* aparece cuando este flujo está en la rama principal del repositorio.

## Qué esperar de SmartScreen

La firma quita «editor desconocido» del aviso de permisos de administrador. SmartScreen es otra cosa: puede seguir advirtiendo en descargas nuevas hasta que el certificado gane reputación, y ninguna empresa puede evitarlo pagando. Ayuda firmar siempre con el mismo certificado.
