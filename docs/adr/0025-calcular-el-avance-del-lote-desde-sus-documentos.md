# 0025. Calcular el avance del lote a partir de sus documentos y avisar cuando termina

- Fecha: 2026-12-06
- Requisitos: "1. Recepción de documentos", "4. Avisos al cliente"

## Contexto

El cliente necesita consultar cómo va un lote ([ADR 0024](0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)) y enterarse de cuándo termina, sin revisar sus documentos uno por uno. Cada documento ya tiene su estado y su aviso ([ADR 0020](0020-avisar-al-cliente-con-webhooks-firmados.md)), y lo cambian procesos distintos al mismo tiempo: los workers al preparar y firmar, el cliente al cancelar, el firmante al rechazar y el dispatcher al vencer. Dos workers pueden terminar dos documentos del mismo lote en el mismo instante.

Un documento en `FAILED` no es final mientras soporte pueda reintentarlo ([estados](../estados.md#estados)): con `PDF_UNREADABLE`, o pasada su fecha de vencimiento, ya no se puede, y queda así hasta que el cliente lo cancele.

## Opciones consideradas

Cómo se obtiene el avance:

1. **Contadores en el lote**, actualizados en la misma transacción que cada cambio de estado de sus documentos.
   - A favor: la consulta lee una fila.
   - En contra: todos los documentos del lote escriben la misma fila, así que los workers que los procesan en paralelo chocan entre sí; cada operación del documento debe recordar actualizarla.
2. **Calcularlo al consultar**, contando los documentos del lote por estado.
   - A favor: siempre coincide con los documentos; ningún proceso escribe el lote.
   - En contra: cada consulta cuenta hasta 100 filas.

Cómo se detecta el fin, para avisar:

- **En la transacción del documento que termina**, bloqueando el lote para contar los que faltan. En contra: vuelve a poner una fila compartida en el camino de cada documento, y un `FAILED` que deja de poder reintentarse al pasar su fecha no cambia de estado, así que nadie lo detectaría.
- **Una revisión periódica del dispatcher**, como el vencimiento. En contra: el aviso llega hasta un intervalo después.

## Decisión

Calcular el avance al consultar (opción 2) y detectar el fin con una revisión periódica del dispatcher, porque así ningún documento escribe el lote y la misma regla cubre los documentos que terminan por una operación y los que terminan por el paso del tiempo.

- **Documento asentado:** en un estado final (`COMPLETED`, `REJECTED`, `CANCELLED`, `EXPIRED`), o en `FAILED` sin reintento posible, por su motivo o por su fecha. Es la misma regla con que soporte reintenta, escrita una sola vez en el dominio.
- **Estado del lote:** `IN_PROGRESS` mientras algún documento no esté asentado, y `FINISHED` cuando todos lo están. Un documento asentado no vuelve atrás y un lote no recibe documentos nuevos, así que un lote terminado no se reabre.
- **Consulta:** `GET /batches/{id}` muestra el estado, los documentos creados y rechazados al recibirlo, cuántos hay en cada estado y cuántos eliminó el cliente: un documento eliminado deja de verse ([ADR 0008](0008-aislar-clientes-con-filtro-global-de-ef-core.md)) y ya estaba en un estado final. `GET /batches` los lista por cursor ([ADR 0019](0019-paginar-los-listados-por-cursor.md)), y `GET /documents?batchId=` lista los documentos de un lote con los filtros de siempre.
- **Aviso `batch.finished`:** el dispatcher busca, cada minuto por omisión (`BatchFinish__Interval`), los lotes sin terminar cuyos documentos están todos asentados, de todos los clientes. Como el vencimiento, es un caso en que el dispatcher omite el filtro `Tenant` ([ADR 0008](0008-aislar-clientes-con-filtro-global-de-ef-core.md)): solo los encuentra, y marca cada uno con su cliente como el actual. En una transacción, guarda el momento en que terminó y agrega a la outbox el aviso, que el notifier envía como los demás ([ADR 0021](0021-enviar-los-avisos-desde-un-proceso-propio.md)). Ese momento es el control de concurrencia: si dos dispatchers marcan el mismo lote, solo el primero lo guarda, y el aviso sale una vez.
- **Contenido del aviso:** `data` lleva `batchId`, `documentCount`, cuántos documentos hay en cada estado en ese momento y cuántos eliminó el cliente, igual que la consulta, sin datos personales, como los demás avisos ([ADR 0020](0020-avisar-al-cliente-con-webhooks-firmados.md)).

## Consecuencias

- Los documentos de un lote no chocan entre sí por el lote: ningún worker lo escribe.
- La consulta siempre coincide con los documentos.
- El aviso llega hasta un intervalo después de que la consulta muestra `FINISHED`, igual que `EXPIRED` llega después de la fecha.
- Un documento en `FAILED` que soporte todavía puede reintentar, sin fecha de vencimiento, deja el lote abierto hasta que soporte lo reintente o el cliente lo cancele: alguien tiene que decidir qué hacer con él.
- La revisión recorre los lotes abiertos de todos los clientes cada minuto, con un índice solo sobre los abiertos.

## Cómo se verifica

- Dominio: la regla de documento asentado, en cada estado y en `FAILED` con cada motivo, antes y después de la fecha.
- Integración: el lote muestra cuántos documentos hay en cada estado y pasa a `FINISHED` cuando se cancelan todos.
- Integración: la revisión agrega un solo `batch.finished`, también con dos revisiones a la vez, y ninguno mientras quede un documento sin asentar; un `FAILED` reintentable termina el lote al pasar su fecha.
- Integración: otro cliente recibe 404 al consultar el lote, no lo ve en el listado y no ve sus documentos con `batchId`.
- La colección de Postman cancela los documentos de un lote, lo consulta hasta ver `FINISHED` y verifica la firma del aviso `batch.finished` en el receptor.

## Cuándo revisarla

- Si los lotes crecen a miles de documentos, o la consulta se vuelve frecuente: contadores mantenidos de forma asíncrona, por ejemplo por el mismo dispatcher.
- Si los clientes necesitan el aviso apenas termina el lote: detectar el fin en la transacción del último documento, bloqueando el lote, y dejar la revisión periódica solo para el paso del tiempo.
- Si los clientes necesitan filtrar sus lotes por estado: guardar el estado al terminar, que ya se marca para el aviso.
