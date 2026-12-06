# Estados del documento, del firmante y del lote

Qué estados tiene cada entidad, cómo pasa de uno a otro y qué operaciones permite cada estado. Responde al requisito "5. Gestión de documentos": "Define qué operaciones permite cada estado del documento".

Los estados se escriben como aparecen en la API.

## Actores

| Actor | Quién es |
|---|---|
| Cliente | El sistema de una empresa cliente (ERP o sistema propio). Solo ve y modifica sus documentos. |
| Firmante | Una persona identificada por RUT, nombre y correo. Solo actúa sobre su firma. |
| Soporte | El equipo de soporte de la plataforma. Ve los documentos de todos los clientes y reintenta los fallidos. |
| Sistema | Los procesos internos que cambian estados (worker y dispatcher). El historial no distingue entre ellos. El notifier solo envía avisos. |

## Operaciones

| Operación | Quién | Descripción |
|---|---|---|
| Recibir | Cliente | Envía el PDF, sus datos y los firmantes, de a uno o en lote; en un lote se crean los documentos válidos y se informan los errores de los demás ([ADR 0024](adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)). Con una plantilla de flujo, el orden y los roles salen de ella, y los firmantes enviados completan los roles ([ADR 0023](adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)). |
| Guardar plantilla | Cliente | Crea, lista, reemplaza o borra una plantilla de flujo: el orden y los roles, cada uno con un firmante fijo opcional. No es un documento: no tiene estados, historial ni avisos, y cambiarla o borrarla no toca los documentos ya enviados, que guardan su propia copia ([ADR 0023](adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)). |
| Preparar (`document.prepare`) | Sistema | Valida el PDF y abre el flujo. |
| Consultar | Cliente, soporte, firmante | Detalle del documento, sus firmantes y su historial. El firmante, con su token, ve el documento y solo sus propios datos. |
| Listar | Cliente, soporte | Los documentos, con filtros por estado, fecha de creación, firmante y lote, paginados por cursor ([ADR 0019](adr/0019-paginar-los-listados-por-cursor.md)). Soporte ve los de todos los clientes, incluidos los eliminados. |
| Descargar | Cliente, firmante | El cliente descarga el PDF original en cualquier estado y, desde `COMPLETED`, la copia firmada ([ADR 0013](adr/0013-guardar-los-pdfs-en-un-volumen-local.md)). El firmante descarga con su token el PDF original, mientras está en `PENDING`, con el documento en `IN_PROGRESS` y antes de la fecha de vencimiento ([ADR 0007](adr/0007-usar-api-keys-y-token-por-firmante.md)). |
| Actualizar | Cliente | Cambia los datos del documento: título, descripción, tipo y metadatos. No cambia el PDF, los firmantes, el orden ni la fecha de vencimiento. |
| Eliminar | Cliente | Borrado lógico: una marca aparte, no un estado. Solo en un estado final. |
| Cancelar | Cliente | Detiene el flujo. |
| Reemplazar firmante | Cliente | Cambia a un firmante que aún no ha firmado. El nuevo toma su posición, su estado y su rol. |
| Emitir token | Cliente | Genera el token de un firmante y anula el anterior. Vence en un día y queda en el historial, sin aviso ([ADR 0016](adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)). |
| Firmar | Firmante | Pide aplicar su firma. |
| Aplicar firma (`signature.apply`) | Sistema | Llama al proveedor con el SHA-256 del PDF original y guarda su comprobante. La firma que completa el documento genera la copia firmada ([ADR 0013](adr/0013-guardar-los-pdfs-en-un-volumen-local.md)). |
| Rechazar | Firmante | Rechaza indicando un motivo y detiene el flujo. |
| Vencer | Sistema | Revisión periódica del dispatcher, cada minuto por omisión. |
| Reintentar | Soporte | Repite lo que falló, solo si la causa es de la plataforma. Crea trabajos nuevos, cada uno con sus intentos automáticos ([ADR 0005](adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)). |

## Documento

### Estados

| Estado | Significado | ¿Final? |
|---|---|---|
| `RECEIVED` | Recibido. El PDF aún no se valida y el flujo no está abierto. | No |
| `IN_PROGRESS` | Flujo abierto, esperando firmas. | No |
| `COMPLETED` | Todas las firmas aplicadas. | Sí |
| `REJECTED` | Un firmante rechazó. | Sí |
| `CANCELLED` | El cliente lo canceló. | Sí |
| `EXPIRED` | Pasó la fecha de vencimiento con firmantes pendientes. | Sí |
| `FAILED` | Falló la preparación o una firma. | No, mientras soporte pueda reintentar |

- **`FAILED`** es el estado que la ADR 0005 llama "Error". El documento guarda el motivo de la falla, para distinguir un PDF ilegible (`PDF_UNREADABLE`, no se reintenta) de una falla de la plataforma (`PROCESSING_ERROR`) o del proveedor de firma tras agotar sus intentos (`SIGNING_PROVIDER_UNAVAILABLE`, [ADR 0017](adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)), que sí se reintentan.
- **Un flujo cancelado no pasa a `FAILED`.** La ADR 0005 lo cuenta entre las fallas permanentes, pero lo que falla es el trabajo, que se descarta; el documento sigue en `CANCELLED`.
- **Eliminar no cambia el estado.** El documento conserva su estado y recibe una marca de eliminación: deja de aparecer para el cliente (404) y soporte lo sigue viendo. Solo se elimina un documento en un estado final: uno en curso se cancela antes, para que ningún flujo siga corriendo sin que el cliente lo vea.
- **Los firmantes que no actuaron conservan su estado** cuando el documento termina; el estado del documento explica por qué no firmaron. La excepción son las firmas en curso (ver "Firmante").

### Diagrama

```mermaid
stateDiagram-v2
    [*] --> RECEIVED : recibir
    RECEIVED --> IN_PROGRESS : preparar
    RECEIVED --> FAILED : falla al preparar
    RECEIVED --> CANCELLED : cancelar
    RECEIVED --> EXPIRED : vencer
    IN_PROGRESS --> COMPLETED : se aplica la última firma
    IN_PROGRESS --> REJECTED : rechazar
    IN_PROGRESS --> CANCELLED : cancelar
    IN_PROGRESS --> EXPIRED : vencer
    IN_PROGRESS --> FAILED : falla una firma
    FAILED --> RECEIVED : reintentar la preparación
    FAILED --> IN_PROGRESS : reintentar las firmas
    FAILED --> CANCELLED : cancelar
    COMPLETED --> [*]
    REJECTED --> [*]
    CANCELLED --> [*]
    EXPIRED --> [*]
```

### Transiciones

"Aviso" indica si se avisa al cliente en su URL, con `document.status_changed` ([ADR 0020](adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).

| Desde | Hacia | Disparador | Quién | ¿Aviso? |
|---|---|---|---|---|
| — | `RECEIVED` | Recibir | Cliente | No: la respuesta a la solicitud lo informa |
| `RECEIVED` | `IN_PROGRESS` | El PDF es válido y se abre el flujo | Sistema | Sí |
| `RECEIVED` | `FAILED` | Falla la preparación: PDF ilegible o falla de la plataforma | Sistema | Sí |
| `RECEIVED` | `CANCELLED` | Cancelar | Cliente | Sí |
| `RECEIVED` | `EXPIRED` | Pasa la fecha de vencimiento | Sistema | Sí |
| `IN_PROGRESS` | `COMPLETED` | Se aplica la última firma | Sistema | Sí |
| `IN_PROGRESS` | `REJECTED` | Un firmante rechaza | Firmante | Sí |
| `IN_PROGRESS` | `CANCELLED` | Cancelar, si queda algún firmante en `WAITING` o `PENDING` | Cliente | Sí |
| `IN_PROGRESS` | `EXPIRED` | Pasa la fecha y no quedan firmas en curso | Sistema | Sí |
| `IN_PROGRESS` | `FAILED` | Una firma pasa a `FAILED` | Sistema | Sí |
| `FAILED` | `RECEIVED` | Reintentar, si falló la preparación | Soporte | Sí |
| `FAILED` | `IN_PROGRESS` | Reintentar, si fallaron firmas | Soporte | Sí |
| `FAILED` | `CANCELLED` | Cancelar | Cliente | Sí |

### Operaciones permitidas por estado

✓ = permitida; — = no permitida. Si la operación no está permitida en el estado actual, la API responde 409 Conflict.

La prueba de dominio `DocumentOperationsByStateTests` lee esta tabla y comprueba cada celda en el agregado `Document`, así que cada celda debe empezar con ✓ o —.

| Estado | Consultar | Descargar | Actualizar | Eliminar | Cancelar | Reemplazar firmante | Emitir token | Firmar / Rechazar | Reintentar |
|---|---|---|---|---|---|---|---|---|---|
| `RECEIVED` | ✓ | ✓ ⁶ | ✓ ⁷ | — | ✓ | ✓ ² | ✓ ⁵ | — | — |
| `IN_PROGRESS` | ✓ | ✓ ⁶ | ✓ ⁷ | — | ✓ ¹ | ✓ ² | ✓ ⁵ | ✓ ³ | — |
| `COMPLETED` | ✓ | ✓ ⁶ | — | ✓ | — | — | — | — | — |
| `REJECTED` | ✓ | ✓ ⁶ | — | ✓ | — | — | — | — | — |
| `CANCELLED` | ✓ | ✓ ⁶ | — | ✓ | — | — | — | — | — |
| `EXPIRED` | ✓ | ✓ ⁶ | — | ✓ | — | — | — | — | — |
| `FAILED` | ✓ | ✓ ⁶ | ✓ ⁷ | — | ✓ | — | — | — | ✓ ⁴ |

1. Solo si queda algún firmante en `WAITING` o `PENDING`. Si todos firmaron, el documento terminará en `COMPLETED`.
2. Solo firmantes en `WAITING` o `PENDING` y antes de la fecha de vencimiento. El nuevo firmante puede tener el RUT del reemplazado, para corregir su nombre o su correo, pero no el de otro firmante activo.
3. Solo el firmante en `PENDING` y antes de la fecha de vencimiento.
4. Solo soporte, si la causa es de la plataforma y antes de la fecha de vencimiento.
5. Solo firmantes en `WAITING` o `PENDING` y antes de la fecha de vencimiento.
6. El cliente descarga el original en cualquier estado y la copia firmada solo en `COMPLETED` (409 en los demás). El firmante descarga el original solo en `PENDING`, con el documento en `IN_PROGRESS` y antes de la fecha de vencimiento.
7. Solo los datos del documento. En los estados finales no se actualiza, porque la copia firmada ya muestra el título y el historial cerró el flujo.

## Firmante

### Estados

| Estado | Significado | ¿Final? |
|---|---|---|
| `WAITING` | Todavía no puede actuar: el documento está en `RECEIVED` o no es su turno. | No |
| `PENDING` | Puede firmar o rechazar. | No |
| `SIGNING` | Firmó y su firma se está aplicando. | No |
| `SIGNED` | Firma aplicada. | Sí |
| `FAILED` | Su firma no se pudo aplicar. | No, mientras soporte pueda reintentar |
| `REJECTED` | Rechazó, con motivo. | Sí |
| `REPLACED` | Fue reemplazado por otro firmante. | Sí |
| `INTERRUPTED` | Firmó, pero el documento se canceló o se rechazó antes de aplicar su firma. | Sí |

`SIGNING` siempre significa que la firma está en curso. Mientras quedan reintentos automáticos, el firmante sigue en `SIGNING`.

### Diagrama

```mermaid
stateDiagram-v2
    [*] --> WAITING : se recibe el documento o reemplaza a un firmante en WAITING
    [*] --> PENDING : reemplaza a un firmante en PENDING
    WAITING --> PENDING : se abre el flujo o llega su turno
    WAITING --> REPLACED : reemplazar
    PENDING --> SIGNING : firmar
    PENDING --> REJECTED : rechazar
    PENDING --> REPLACED : reemplazar
    SIGNING --> SIGNED : se aplica la firma
    SIGNING --> FAILED : se agotan los reintentos
    SIGNING --> INTERRUPTED : el documento se cancela o se rechaza
    FAILED --> SIGNING : reintentar
    SIGNED --> [*]
    REJECTED --> [*]
    REPLACED --> [*]
    INTERRUPTED --> [*]
```

### Transiciones

| Desde | Hacia | Disparador | Quién |
|---|---|---|---|
| — | `WAITING` | Se recibe el documento o reemplaza a un firmante en `WAITING` | Cliente |
| — | `PENDING` | Reemplaza a un firmante en `PENDING` | Cliente |
| `WAITING` | `PENDING` | El documento pasa a `IN_PROGRESS` (en paralelo, todos; en orden, el primero) o, en orden, se aplica la firma del anterior | Sistema |
| `WAITING`, `PENDING` | `REPLACED` | Reemplazar, con el documento en `RECEIVED` o `IN_PROGRESS` y antes de la fecha. El nuevo firmante toma su posición y su estado | Cliente |
| `PENDING` | `SIGNING` | Firmar, antes de la fecha de vencimiento | Firmante |
| `PENDING` | `REJECTED` | Rechazar con motivo, antes de la fecha. El documento pasa a `REJECTED` | Firmante |
| `SIGNING` | `SIGNED` | Se aplica la firma | Sistema |
| `SIGNING` | `FAILED` | Se agotan los reintentos o el mensaje bota al worker. El documento pasa a `FAILED` | Sistema |
| `SIGNING` | `INTERRUPTED` | El documento pasa a `CANCELLED` o `REJECTED` | Quien cancela o rechaza |
| `FAILED` | `SIGNING` | Reintentar, antes de la fecha | Soporte |

De los cambios del firmante, solo la firma aplicada (`SIGNING` → `SIGNED`) se avisa al cliente, con `signature.applied`: en un flujo en orden, así sabe cuándo emitir el token del siguiente firmante. Los demás no se avisan por sí solos; los que cambian el estado del documento llegan en el aviso del documento ([ADR 0020](adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).

### Cuándo puede actuar

Un firmante puede firmar o rechazar si está en `PENDING`, el documento está en `IN_PROGRESS`, no pasó la fecha de vencimiento y su token no venció ([ADR 0016](adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)).

- **En paralelo**, todos los firmantes pasan a `PENDING` cuando se abre el flujo.
- **En orden**, pasa a `PENDING` el primero, y cada siguiente cuando la firma del anterior queda aplicada (`SIGNED`). Todos firman el PDF original; la copia firmada se genera al completar el documento ([ADR 0013](adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).

## Vencimiento

- La fecha de vencimiento es opcional y la define el cliente al enviar el documento.
- Para el plazo cuenta el momento en que el firmante firma, no el momento en que se aplica la firma. **Después de la fecha no empieza nada nuevo, pero lo que estaba en curso termina:**
  - Los firmantes ya no pueden firmar ni rechazar.
  - Soporte ya no puede reintentar.
  - Las firmas en `SIGNING` se terminan de aplicar, incluidos sus reintentos automáticos.
- Las operaciones comparan con la fecha, no con el estado: entre la fecha y la revisión periódica, el documento sigue en `IN_PROGRESS`, pero no acepta firmas.
- La revisión periódica pasa a `EXPIRED` los documentos en `RECEIVED` o `IN_PROGRESS` que tienen la fecha vencida y ninguna firma en curso. Los documentos en `FAILED` no cambian.
- La revisión corre cada minuto por omisión (`Expiration__Interval`), así que un documento puede pasar a `EXPIRED` hasta un intervalo después de la fecha.
- Cancelar y actualizar no comparan con la fecha: no empiezan nada nuevo en el flujo. Un documento cancelado entre la fecha y la revisión queda en `CANCELLED`.

## Concurrencia

- El documento y sus firmantes se guardan como una unidad, con un solo control de concurrencia: cualquier cambio en un firmante cambia la versión del documento. Si dos operaciones leen el mismo estado, solo la primera en guardar se confirma; la otra responde 409.
- Una firma aplicada se guarda con el mismo control de concurrencia. Si otra operación cambió el documento mientras el proveedor firmaba, el worker lo vuelve a leer y guarda la firma solo si el firmante sigue en `SIGNING` y el documento está en `IN_PROGRESS` o `FAILED`; si no, descarta el resultado.

## Lote

Un lote son los documentos que un cliente envía en una sola solicitud ([ADR 0024](adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)). Se crean los documentos válidos y la respuesta informa los errores de los demás, por su posición en el lote; si ninguno es válido, no se crea el lote. Cada documento del lote es un documento como cualquier otro: se consulta, se firma, se cancela y avisa uno por uno.

### Estados

El estado del lote no se guarda: se calcula al consultarlo, a partir de sus documentos ([ADR 0025](adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)).

| Estado | Significado | ¿Final? |
|---|---|---|
| `IN_PROGRESS` | Algún documento no está asentado. | No |
| `FINISHED` | Todos sus documentos están asentados. | Sí |

Un documento está **asentado** cuando nada lo cambiará sin que alguien lo decida: en un estado final (`COMPLETED`, `REJECTED`, `CANCELLED` o `EXPIRED`), o en `FAILED` sin reintento posible, porque su motivo es `PDF_UNREADABLE` o porque pasó su fecha de vencimiento (nota 4 de [Operaciones permitidas por estado](#operaciones-permitidas-por-estado)). Un documento asentado no vuelve atrás y un lote no recibe documentos nuevos, así que un lote en `FINISHED` no vuelve a `IN_PROGRESS`.

### Transiciones

| Desde | Hacia | Disparador | Quién | ¿Aviso? |
|---|---|---|---|---|
| — | `IN_PROGRESS` | Recibir un lote con al menos un documento válido | Cliente | No: la respuesta a la solicitud lo informa |
| `IN_PROGRESS` | `FINISHED` | Su último documento queda asentado, por una operación o por el paso de su fecha | Sistema | Sí, `batch.finished`, hasta un intervalo después |

El aviso `batch.finished` lo registra una revisión periódica del dispatcher, cada minuto por omisión (`BatchFinish__Interval`), así que la consulta puede mostrar `FINISHED` antes de que llegue el aviso. Lleva cuántos documentos hay en cada estado en ese momento y cuántos eliminó el cliente, como la consulta.

### Operaciones

| Operación | Quién | Descripción |
|---|---|---|
| Recibir lote | Cliente | Hasta 100 documentos y 50 MB por solicitud. Acepta `Idempotency-Key` ([ADR 0015](adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md)). |
| Consultar lote | Cliente | El estado, cuántos documentos se crearon y cuántos se rechazaron al recibirlo, cuántos hay en cada estado y cuántos se eliminaron. Sus documentos se listan con `GET /documents?batchId=`. |
| Listar lotes | Cliente | Los lotes del cliente, paginados por cursor ([ADR 0019](adr/0019-paginar-los-listados-por-cursor.md)). |

Un lote no se cancela, no se actualiza ni se elimina: sus documentos sí, uno por uno. Eliminar un documento del lote lo saca de los conteos por estado y lo suma a los eliminados; como solo se elimina en un estado final, no cambia el estado del lote.

## Casos límite

| Situación | Resultado |
|---|---|
| Cancelar con una firma en curso | Si queda algún firmante en `WAITING` o `PENDING`, el documento pasa a `CANCELLED` y la firma en curso a `INTERRUPTED`, sin aplicarse. |
| Cancelar cuando la firma en curso es la última | No se permite (409): todos firmaron y el documento terminará en `COMPLETED`. |
| Cancelar y firmar al mismo tiempo | Solo una se confirma; la otra falla por concurrencia y responde 409. |
| Cancelar un documento en `FAILED` | Se permite. Las firmas en `SIGNING` pasan a `INTERRUPTED`; los firmantes en `FAILED` quedan así. |
| Vencer con una firma en curso | La firma se aplica. Si era la última, `COMPLETED`; si no, `EXPIRED` cuando terminen las firmas en curso. |
| Rechazar en paralelo mientras otra firma está en curso | `REJECTED`; la firma en curso pasa a `INTERRUPTED`. No puede ser la última firma, porque quien rechaza aún no ha firmado. |
| Reemplazar a un firmante con su firma en curso | No se permite (409): solo se reemplaza desde `WAITING` o `PENDING`. |
| Reemplazar a un firmante con el RUT de otro firmante activo | No se permite (409, `DUPLICATE_SIGNER`). Con el RUT del mismo firmante reemplazado sí, para corregir su nombre o su correo. |
| Reemplazar a un firmante con el documento en `FAILED` o después de la fecha | No se permite (409). En `FAILED`, el nuevo firmante tampoco podría recibir su token hasta que soporte reintente. |
| El firmante reemplazado usa su token | Su token sigue identificándolo, pero no puede firmar, rechazar ni descargar (409): está en `REPLACED` ([ADR 0016](adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)). |
| Eliminar un documento en curso (`RECEIVED`, `IN_PROGRESS` o `FAILED`) | No se permite (409): el cliente lo cancela antes y después lo elimina. |
| Dos firmantes en paralelo firman en el mismo instante | Solo una se confirma; la otra falla por concurrencia y responde 409 (`CONCURRENCY_CONFLICT`). Ese firmante sigue en `PENDING` y puede volver a firmar. |
| Se aplican a la vez las firmas de dos firmantes en paralelo | Ambas firmas se aplican. Como las dos firman el PDF original, la que guarda después solo repite el guardado, sin volver a llamar al proveedor ([ADR 0013](adr/0013-guardar-los-pdfs-en-un-volumen-local.md)). Solo si el guardado choca tres veces seguidas, el worker repite el trabajo completo y vuelve a llamar al proveedor, con el mismo identificador de solicitud ([ADR 0017](adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)). Si eran las últimas, la segunda deja el documento en `COMPLETED` y genera la copia firmada. |
| Firmar después de la fecha de vencimiento, antes de que el sistema marque el documento como vencido | No se permite (409): se compara con la fecha, no con el estado. |
| El firmante envía su firma dos veces | La segunda responde 409: el firmante ya no está en `PENDING`. |
| El proveedor falla en todos los reintentos | El firmante y el documento pasan a `FAILED`, con aviso al cliente. |
| En paralelo, falla una firma mientras otra está en curso | El documento pasa a `FAILED` y la otra firma termina (`SIGNED`). Cuando soporte reintenta la fallida, el documento puede quedar en `COMPLETED`. |
| Reintentar un documento en `FAILED` | Solo soporte, si la causa es de la plataforma y antes de la fecha. Si hay firmantes en `FAILED`, pasan a `SIGNING` y el documento a `IN_PROGRESS`; si no, falló la preparación y el documento vuelve a `RECEIVED`. Cada reintento crea trabajos nuevos en la outbox, con sus 5 intentos automáticos. |
| Reintentar un documento con `PDF_UNREADABLE` | No se permite (409, `NOT_RETRYABLE`): repetir no arregla el PDF. El cliente envía uno nuevo. |
| Pasa la fecha de vencimiento con el documento en `FAILED` | Sigue en `FAILED` y ya no se puede reintentar. |
| Un documento de un lote queda en `FAILED` por una causa de la plataforma | El lote sigue en `IN_PROGRESS` hasta que soporte lo reintente, el cliente lo cancele o pase su fecha de vencimiento ([ADR 0025](adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)). |
| Dos dispatchers detectan a la vez que un lote terminó | Solo uno guarda el fin del lote; el otro falla por concurrencia y lo salta, así que `batch.finished` sale una vez. |

## Decisiones relacionadas

- [ADR 0004](adr/0004-usar-tabla-outbox-para-cola-y-avisos.md): los cambios de estado y los avisos se guardan en la misma transacción.
- [ADR 0005](adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md): trabajos `document.prepare` y `signature.apply`, reintentos automáticos y fallas.
- [ADR 0010](adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md): el agregado `Document` aplica estas reglas, con un método por operación y la columna `Version` como control de concurrencia.
- [ADR 0013](adr/0013-guardar-los-pdfs-en-un-volumen-local.md): las firmas se aplican sobre el PDF original y la copia firmada se genera al completar el documento.
- [ADR 0016](adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md): el cliente emite el token de cada firmante, que vence en un día.
- [ADR 0017](adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md): el motivo `SIGNING_PROVIDER_UNAVAILABLE` cuando se agotan los intentos del proveedor.
- [ADR 0019](adr/0019-paginar-los-listados-por-cursor.md): los listados se paginan por cursor.
- [ADR 0020](adr/0020-avisar-al-cliente-con-webhooks-firmados.md): qué cambios se avisan al cliente y con qué formato.
- [ADR 0023](adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md): un documento enviado con una plantilla copia su orden y sus roles.
- [ADR 0024](adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md): un lote crea sus documentos válidos e informa los errores de los demás.
- [ADR 0025](adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md): el estado del lote se calcula a partir de sus documentos, y el dispatcher avisa cuando termina.
