# Guía para agentes: EventosApi

Servicio de eventos en .NET 10. Guarda un sobre opaco que produce otro proceso y lo entrega con lease; no conoce el dominio del consumidor. Este archivo cubre el contrato, la estructura, la seguridad y la verificación del repositorio.

## Contrato

- La fuente es `contracts/eventos.v1.openapi.json` para HTTP y `contracts/evento.v1.schema.json` para el sobre; el dominio y las pruebas no pueden contradecirlos. Un cambio de contrato empieza en esos ficheros, con su ADR si es estructural, y baja después al código.
- La versión va en la ruta (`/v1`). No cambies el significado de un campo de v1: una ruptura abre v2.
- La carga es opaca y su esquema pertenece al consumidor. No metas en el servicio reglas del dominio de ningún productor.
- Estados: `pendiente`, `reclamado`, `aplicado`, `fallido`, `muerto` y `descartado`; solo cambian por las transiciones del contrato. `descartado` es terminal y solo se alcanza desde `muerto`. El lease dura 300 s, hay cinco entregas como máximo y el ack solo vale para la entrega vigente.
- La idempotencia del alta y el bloqueo de fila del reclamo viven en PostgreSQL; el fencing por entrega, en el dominio. No los muevas a memoria ni los sustituyas por un cerrojo global.

## Arquitectura

- Desacoplada: `Domain` sin dependencias, `Application` solo `Domain`, `Infrastructure` de ambas y el host compone todo. No debilites esa separación.
- Toda decisión estructural se documenta como ADR en `docs/adr/`, con su motivo y sus alternativas, y en el índice [`docs/adr/README.md`](docs/adr/README.md).
- `Directory.Build.props` fija la configuración común de compilación y `Directory.Packages.props` la única versión de cada paquete; los `.csproj` no repiten `Nullable`, `ImplicitUsings` ni `Version`.

## Código

Se aplica la guía pública [Convenciones de código](https://github.com/lanuzalorenzo/shared-dotnet/blob/main/docs/convenciones-de-codigo.md):

- **DDD pragmático:** las invariantes del sobre y de sus transiciones viven en `Domain` (agregados sin `set` públicos y objetos de valor cuando hay regla), los casos de uso y puertos en `Application`, los adaptadores de PostgreSQL en `Infrastructure` y la composición en el host; sin MediatR, AutoMapper, CQRS genérico ni repositorio genérico sin ADR. Las pruebas de arquitectura bloquean las dependencias prohibidas entre capas.
- **SOLID:** una responsabilidad por clase, dependencias por constructor, interfaces pequeñas del consumidor, composición frente a herencia, sin service locator ni estado estático mutable; las opciones se enlazan a tipos y se validan al arrancar.
- **TDD y pruebas:** todo cambio de comportamiento empieza con una prueba que falla por la razón esperada; rojo-verde-refactor. Dominio y aplicación con dobles, sin red, reloj real ni esperas; infraestructura con PostgreSQL de prueba y fixtures sintéticos; contrato y arquitectura con pruebas propias. Un control nuevo entra con su prueba y no se debilita una prueba para que pase el código.
- **Código limpio y errores:** nombres que dicen intención; funciones pequeñas, retorno temprano, sin código muerto ni comentado; comentar el porqué; sin abstracción especulativa ni duplicación de reglas o validaciones; el borde valida y devuelve `application/problem+json`; excepciones solo para invariantes rotas; no capturar `Exception` genérica ni tragar errores.
- **Configuración centralizada:** `Directory.Build.props` fija la compilación común (`Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors`, `AnalysisLevel` `latest-recommended`, `EnforceCodeStyleInBuild`, `NuGetAudit` en modo `all` con `NU1901`–`NU1904` como errores) y `Directory.Packages.props` la única versión de cada paquete con `ManagePackageVersionsCentrally` y `CentralPackageTransitivePinningEnabled` en `true`. Los `.csproj` no repiten esas propiedades ni llevan `Version`; `.editorconfig` solo desactiva un analizador con motivo escrito.

## Seguridad

- Security by Design y OWASP API Security Top 10.
- Los controles compartidos se consumen desde `LL.Security` y `LL.Hosting`; no los reimplementes en el host.
- Autenticación: `AddHardenedJwtBearer` con emisor y audiencia obligatorios fuera de Testing; sin valores, el arranque falla. Las pruebas usan `AddLocalJwtBearer` con `LocalJwtIssuer`, nunca un modo anónimo. No añadas ninguna bandera que desactive la autenticación.
- Permisos: `AddPermissionPolicies` con `ClaimType = ClaimTypes.Role` (los roles de aplicación de Entra ID) y `RequirePermission` por operación, según la tabla del contrato (`eventos.publicar`, `eventos.consumir`, `eventos.leer`). El emisor local de pruebas emite el mismo claim. `UseAuthentication`/`UseAuthorization` va antes de los endpoints.
- Las respuestas 401 y 403 llevan `application/problem+json`; si tocas el pipeline, conserva esa página de estado. Fija los títulos del contrato v1, por eso vive en el host: si otro consumidor necesita la misma página, sube a `LL.Hosting` con su prueba.
- CORS con denegación por defecto y orígenes explícitos.
- Dockerfile con usuario no privilegiado (`USER $APP_UID`). El CI construye la imagen, comprueba que no ejecuta como root y la escanea con Trivy; las dependencias se escanean con el mismo Trivy sobre los manifiestos.
- Sin secretos ni cadenas reales en el código: `appsettings.Local.json` (ignorado), user-secrets o variables de entorno. `appsettings.Development.json` se versiona sin secretos.
- **Sin rutas locales ni repos privados:** no se añaden rutas locales del equipo (prefijos de directorio personal o `~`) ni menciones o enlaces a repositorios privados en archivos nuevos, modificados o commits nuevos; en documentos, scripts y evidencias se usan rutas relativas al clon o variables. El historial completo se revisa antes de abrir o publicar un cambio y la exposición histórica se documenta sin reescribir para ocultar errores.
- La sonda `/health` es anónima y queda fuera del limitador; el resto de la API no se abre sin pasar por los controles del host.
- Pruebas de integración en `tests/EventosApi.Tests` para cualquier cambio de comportamiento.

## Observabilidad

- `Telemetria` en `src/EventosApi.Application/Eventos` es la única fuente de `ActivitySource` y `Meter`: fuente `EventosApi`, una traza por operación y `evento.id` en las que operan sobre un evento, y contadores `eventos.publicados`, `eventos.reclamados`, `eventos.aplicados`, `eventos.fallidos`, `eventos.muertos`, `eventos.descartados` y `eventos.leases.vencidos`.
- Los logs de cambio de estado llevan el identificador y nunca la carga. `Microsoft.EntityFrameworkCore.Database.Command` queda en `Warning` para que el SQL no copie el `jsonb`; la prueba de redacción falla si la carga aparece en un log.
- `/health` sigue comprobando la base y es anónima.

## Verificación

```bash
dotnet restore EventosApi.slnx
dotnet build EventosApi.slnx -c Release --no-restore
dotnet test EventosApi.slnx -c Release --no-build --no-restore
dotnet format EventosApi.slnx --verify-no-changes --no-restore
gitleaks detect --source . --redact --verbose --exit-code 2
```

Las pruebas de integración necesitan Docker: `PostgresFixture` levanta PostgreSQL 18 en un contenedor y sin él `dotnet test` falla. Las pruebas no ven la cabecera `Server` porque `TestServer` no la escribe. Para comprobarla, arranca la API y mira `/health`:

```bash
ASPNETCORE_URLS=http://127.0.0.1:8099 dotnet run --project src/EventosApi.Api --no-launch-profile &
curl -sI http://127.0.0.1:8099/health | grep -i '^server:' && echo "publica Server" || echo "sin cabecera Server"
```

El CI usa las acciones de `core` para compilar, escanear secretos, analizar el código y escanear dependencias e imagen. El job de SCA restaura y compila antes de `scan`, como pide `core`; la construcción del contenedor, la comprobación de usuario no privilegiado y la revisión de dependencias van en el mismo workflow. **Definición de cambio listo:** los cinco comandos anteriores sin fallos y el pipeline en verde, sin bypass.

## Dependabot

Si una PR de Dependabot queda `BEHIND`, actualiza su rama con `gh api -X PUT repos/OWNER/REPO/pulls/N/update-branch`; el push resultante dispara CI y el auto-merge la fusiona. No se automatiza con `GITHUB_TOKEN`: sus eventos no disparan workflows y Dependabot rechaza los comandos de `github-actions[bot]`.

## Línea base

Los identificadores y el criterio son los de [`shared-dotnet/docs/linea-base.md`](https://github.com/lanuzalorenzo/shared-dotnet/blob/main/docs/linea-base.md). Esta tabla es la declaración canónica del estado; la evidencia es localizable y no convierte un control montado en un control probado.

| Id | Estado | Evidencia |
|---|---|---|
| `auth` | Parcial | `AddHardenedJwtBearer` con emisor y audiencia obligatorios; `AutenticacionTests` cubre 401 sin token, con otro emisor, otra audiencia, otra clave y token vencido. Falta un registro real de Entra ID con los app roles: hoy el contrato se prueba con el emisor local. |
| `permisos` | Parcial | `AddPermissionPolicies` con `ClaimTypes.Role` y `RequirePermission` en las siete rutas `/v1`; 403 en `AutenticacionTests`. Falta el app role real en Entra ID. |
| `cors` | Parcial | `AddDenyByDefaultCors` con orígenes explícitos y `UseCors("ApiCors")`; sin prueba propia en este repositorio (la cubre `LL.Security.Tests`). |
| `cabeceras` | Parcial | `UseSecurityHeaders`; `HealthTests` comprueba `X-Content-Type-Options` y `X-Frame-Options`. Falta la salida fechada de `/health` sin cabecera `Server`; el comando manual está en §Verificación. |
| `csp` | Pendiente | Sin `SecurityHeadersOptions.Csp` en el host; la API no sirve HTML, pero el control sigue pendiente. |
| `limite` | Parcial | `AddRemoteIpRateLimiting` y `UseRateLimiter()`, con la sonda fuera del cupo; sin prueba de 429 en este repositorio. |
| `problemdetails` | Validado | `AddApiProblemDetails` y `UseApiProblemDetails`; 401 y 403 con `application/problem+json` en `AutenticacionTests`. |
| `salud` | Validado | `AddApiHealthChecks` y `MapApiHealthChecks`; `/health` anónimo en `HealthTests` y `unhealthy` cuando la base no responde. |
| `permisos-workflow` | Validado | `permissions` explícito por workflow y por job; sin `write-all`. Escritura solo donde la operación la exige: `security-events` en SAST, SCA y contenedor, `pull-requests` en la revisión de dependencias y `contents` + `pull-requests` en el auto-merge de Dependabot. |
| `secretos` | Validado | Gitleaks sobre el historial completo en cada push y PR (`.github/workflows/ci.yml`, job `secret-scanning`). |
| `sast` | Validado | Job `sast` con CodeQL y subida de SARIF; verde en el [run sobre `main` 45819366110](https://github.com/lanuzalorenzo/eventos-api/actions/runs/45819366110) (2026-11-26). |
| `sca` | Validado | Job `sca` con Trivy sobre los manifiestos, bloqueante con el umbral por defecto de `core/actions/scan` (`CRITICAL,HIGH`); la subida de SARIF está activa. |
| `contenedor` | Validado | Job `container-security`: construye la imagen, comprueba que el UID no es 0 y la escanea con Trivy. |
| `dependabot` | Validado | `.github/dependabot.yml` para NuGet, Docker y GitHub Actions, y `dependabot-auto-merge.yml` para parche y menor. |
| `enlaces` | Validado | Job `links` con `check-links@v1.8` (entrada `root`) sobre los documentos; verde en el [run sobre `main` 45819366110](https://github.com/lanuzalorenzo/eventos-api/actions/runs/45819366110). |
| `main` | Validado | Ruleset [`main`](https://github.com/lanuzalorenzo/eventos-api/rules/28163092) con pull request, siete checks, rama actualizada, historial lineal, squash y sin bypass; run de `workflow_dispatch` sobre `main` en verde ([45819366110](https://github.com/lanuzalorenzo/eventos-api/actions/runs/45819366110), 2026-11-26). |

## Commits

Formato: `type(scope): imperative summary in English`. Scopes: `api`, `ci`, `tests`, `docs`, `deps`, `repo`. Tipos: `feat`, `fix`, `docs`, `refactor`, `test`, `chore`. Asunto imperativo, conciso y en inglés. El título de la PR y el commit de squash siguen el mismo formato; Dependabot se normaliza a `chore(deps): bump ...`.

Los cambios entran por rama y pull request: `main` exige PR y siete checks del pipeline, sin bypass.
