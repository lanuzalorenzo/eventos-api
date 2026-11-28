# ADR-0006: Emisor OIDC local y HTTP en Development

> **Estado:** Aceptada · 2026-11-28.

## Contexto

El stack local de eventos corre en Docker en un PC, sin tenant de Entra ID y sin salida a internet. La API ya valida firma, emisor, audiencia y roles; para probar el cierre real hace falta un emisor que emita tokens en la red interna. El emisor no puede introducir un modo anónimo ni relajar la validación.

## Decisión

1. **Emisor en `tools/EmisorLocal`.** Un servidor OpenIddict con discovery, JWKS, `client_credentials` y tokens RS256. Es una herramienta local, no un emulador de Entra y no conoce el dominio del consumidor. Sus claves y su base SQLite viven en volúmenes.
2. **El emisor habla HTTP dentro de la red de Docker.** El puerto no se publica en el host en el compose completo. La API acepta ese transporte solo con `Autenticacion:PermitirHttpLocal=true` y solo en Development; fuera de Development el arranque falla.
3. **La validación no cambia.** Siguen obligatorios emisor, audiencia, firma, vigencia y rol. `PermitirHttpLocal` no desactiva ninguna de esas comprobaciones.

## Alternativas descartadas

- **Entra ID:** exige internet y un tenant con app roles.
- **Emulador comunitario de Entra:** imita las rutas, pero se declara inseguro y de desarrollo.
- **Desactivar la autenticación en local:** rompe la regla de no tener un interruptor anónimo.

## Consecuencias

- La API se prueba de punta a punta con un token real y un rol real sin salir de la red local.
- El flag de transporte es la única excepción y está atado a Development; una configuración que lo active en otro entorno no arranca.
- El emisor no se despliega en Azure. Si el día de mañana se usa Entra, en la API solo cambian `Autenticacion:Emisor` y `Audiencia`; el consumidor ajusta su ruta de token y su alcance en su propia configuración.
