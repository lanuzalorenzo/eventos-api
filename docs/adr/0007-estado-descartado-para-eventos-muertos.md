# ADR-0007 — Estado `descartado` para eventos muertos

> **Estado:** Aceptada · 2026-12-13
> **Ámbito:** `src/EventosApi.Domain/Evento.cs`, los casos de uso y el endpoint de descarte, `src/EventosApi.Infrastructure/Persistencia/Migraciones`, `contracts/evento.v1.schema.json`, `contracts/eventos.v1.openapi.json` y las pruebas de dominio, contrato, persistencia, integración y observabilidad.
> **Evidencia:** los cinco comandos de `## Verificación` del repositorio en verde el 2026-12-13, con las pruebas nuevas de descarte en dominio, contrato, persistencia, HTTP y contador; la migración `EstadoDescartado` sustituye el `check` de la tabla y la suite de integración la aplica contra PostgreSQL 18.
> **Relacionada con:** [ADR-0001](0001-contrato-del-evento.md), que fija los estados y las transiciones; [ADR-0002](0002-persistencia-postgres-esquema-cola.md), que fija el `check` de la tabla; [ADR-0004](0004-ack-nack-consulta-y-listado.md), que cierra el ciclo de entrega; y [ADR-0005](0005-observabilidad-de-la-cola.md), que fija los contadores.

## 1. Contexto

Un evento llega a `muerto` cuando agota sus cinco entregas. Hasta ahora no había forma de distinguir un muerto que el consumidor todavía quiere inspeccionar de uno que ya decidió abandonar. La cola conserva todos los muertos y el panel no puede separar los que requieren atención de los que ya están cerrados.

Borrar la fila resolvería el ruido, pero perdería el historial del evento y su motivo de muerte, y rompería la consulta por identificador. Hace falta un estado terminal explícito que diga «este evento se abandonó a propósito» sin cambiar el significado de los estados anteriores ni de las rutas existentes.

## 2. Decisión

1. **`EstadoEvento.Descartado` se añade al final del enum.** El valor se serializa como `descartado`, en minúsculas como el resto. Es un cambio aditivo de v1: no cambia el significado de ningún campo ni de las rutas existentes; un cliente que no lo conozca debe tolerar valores de estado desconocidos, igual que ya ocurre con cualquier ampliación del enum.
2. **Solo se alcanza desde `muerto`.** `Evento.Descartar()` exige `Estado == Muerto`, pasa a `Descartado`, deja `LeaseHasta` y `DisponibleEn` nulos y conserva `Resultado`, que explica por qué se abandonó. Cualquier otro estado lanza `TransicionInvalidaException`. `Descartado` no admite ninguna transición posterior; en particular, descartar dos veces no es una operación de dominio repetible y la idempotencia se resuelve en el caso de uso.
3. **Un endpoint sin cuerpo y con el permiso del consumidor.** `POST /v1/eventos/{id}/descartar` exige `eventos.consumir`: el consumidor es el dueño del ciclo de vida del evento muerto y no se añade un cuarto permiso. Responde 204 al descartar y al repetir sobre un evento ya descartado, 409 si el estado no es `muerto`, 404 si el identificador válido no existe y 400 si el identificador está mal formado. No se borran filas.
4. **La tabla admite el valor con una migración.** La migración `EstadoDescartado` elimina y vuelve a crear `ck_evento_estado` con los seis valores; no toca columnas, índices ni datos. El snapshot y el `Designer` de la migración quedan alineados con el modelo.
5. **El contrato se amplía en los dos ficheros.** `contracts/evento.v1.schema.json` y `contracts/eventos.v1.openapi.json` añaden `descartado` al enum, la ruta nueva con su permiso y sus respuestas, y las descripciones del estado terminal. El mensaje de error del filtro `estado` del listado también lo incluye.
6. **Telemetría propia.** El contador `eventos.descartados` sigue el patrón de `Telemetria`: se suma una sola vez por descarte confirmado, después del commit, y no cuenta la repetición idempotente. La traza `eventos.descartar` lleva `evento.id` y el log de cambio de estado no copia la carga.

## 3. Alternativas descartadas

- **Borrar la fila del evento muerto.** Pierde el historial, el motivo de la muerte y la respuesta 404/200 coherente por identificador; además convierte una decisión de negocio en una pérdida de datos.
- **Un estado `archivado` o `cancelado` genérico.** El evento ya está muerto cuando se descarta; nombrar la operación por lo que ocurre evita confundirla con una cancelación previa a la entrega.
- **Permitir `descartado` desde `fallido` o desde `pendiente`.** Cambiaría el significado de la muerte y permitiría abandonar trabajo que aún tiene entregas disponibles; el motivo de la muerte dejaría de ser la condición de entrada.
- **Un cuarto permiso `eventos.descartar`.** El consumidor ya es el dueño del ciclo de vida del evento muerto; añadir un permiso obligaría a tocar los roles de Entra ID y el contrato sin separar responsabilidades reales.
- **Reutilizar `POST /ack` o `POST /nack` con un campo de intención.** Mezcla dos operaciones con precondiciones distintas y rompe la idempotencia del cierre de entrega.
- **Un `enum` nativo de PostgreSQL.** Sigue descartado por ADR-0002: cada valor nuevo exigiría una migración de tipo y complicaría la reversión.

## 4. Consecuencias

- Un evento descartado sigue existiendo en `cola.evento`, se consulta por identificador, aparece en el listado con `estado=descartado` y conserva `resultado`, `intentos` y `publicado_en`.
- Republicar un evento descartado responde 409, porque `Actualizar` solo admite `pendiente` o `fallido`; el descarte es definitivo.
- Repetir el descarte responde 204 sin cambiar la fila ni volver a sumar `eventos.descartados`; el cliente puede reintentar la petición sin efecto.
- La reversión de la migración vuelve a dejar el `check` en los cinco estados anteriores; antes de revertir hay que asegurarse de que no quedan filas en `descartado`, o PostgreSQL rechazará la restricción.
- El contrato v1 sigue siendo compatible: el valor nuevo solo aparece en respuestas y en el filtro del listado; ningún cliente existente recibe un estado distinto para un evento que no se haya descartado.
