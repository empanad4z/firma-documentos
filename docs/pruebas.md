# Pruebas

Tres niveles, que el CI ejecuta en cada pull request: `dotnet test` en el job `build-and-test` y `scripts/e2e.sh` en el job `e2e`. Las pruebas de carga con umbrales, las de caos y un umbral de cobertura quedan en ["Qué haría con más tiempo"](../README.md#qué-haría-con-más-tiempo); la [simulación](simulacion.md) permite observar la carga a mano.

| Nivel | Qué cubre | Cómo se ejecuta |
|---|---|---|
| Dominio (`FirmaDocs.Domain.Tests`) | Las reglas de estados completas, sin base de datos | `dotnet test` |
| Integración (`FirmaDocs.IntegrationTests`) | Lo que las ADRs prometen, contra PostgreSQL y Redis reales | `dotnet test` (necesita Docker) |
| End-to-end ([`postman/`](../postman)) | Los flujos completos contra el sistema levantado con `docker compose` | `scripts/e2e.sh` (solo Docker) |

## Dominio

Las reglas de [estados](estados.md) completas: cada transición y cada caso límite del agregado `Document`. Cubre recibir, preparar y fallar un documento, emitir el token del firmante, firmar, aplicar y fallar una firma, rechazar, cancelar, eliminar, actualizar, reemplazar firmantes, vencer y reintentar; el RUT y el correo; las plantillas de flujo y cómo las completan los firmantes enviados; cuándo un documento de un lote está asentado, y que el dominio no dependa de otras capas.

`DocumentOperationsByStateTests` lee la tabla de [operaciones por estado](estados.md#operaciones-permitidas-por-estado) y recorre cada operación en cada estado: un cambio en la tabla o en el agregado sin el otro la hace fallar.

## Integración

Solo lo que las ADRs prometen verificar, contra PostgreSQL y Redis reales con Testcontainers. Las carreras se fuerzan en el mismo orden en cada ejecución, sin esperas fijas.

- **Autenticación, validación y carga inicial**: 401 y 403 ([0007](adr/0007-usar-api-keys-y-token-por-firmante.md)); el carácter nulo (U+0000) en cada texto, que responde 400 sin guardar nada (en un lote, rechaza solo ese documento) ([0011](adr/0011-usar-minimal-apis-con-validacion-en-tres-niveles.md)); la carga inicial idempotente ([0012](adr/0012-ejecutar-la-carga-inicial-en-el-bundle-de-migraciones.md)).
- **Aislamiento**: entre clientes, documentos eliminados y lo que soporte ve de todos los clientes ([0008](adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md)).
- **Estados y concurrencia**: 409 por estado y por concurrencia, también al cancelar y firmar a la vez, y el historial en el orden de los cambios aunque ocurran en el mismo instante ([0010](adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md)).
- **Listados**: por cursor, sin repetir ni omitir documentos mientras llegan otros, con sus filtros y el total ([0019](adr/0019-paginar-los-listados-por-cursor.md)).
- **Outbox y dispatcher**: el vencimiento de los documentos de todos los clientes, que espera a una firma en curso; el reintento desde soporte con trabajos nuevos; la atomicidad de la outbox; dos dispatchers a la vez, y la limpieza de los trabajos completados y de los avisos fallidos ([0004](adr/0004-usar-tabla-outbox-para-cola-y-avisos.md)).
- **Cola**: publicación sin duplicados, reclamo de mensajes y el mensaje leído antes del commit del dispatcher ([0018](adr/0018-procesar-un-mensaje-mientras-su-trabajo-no-este-completado.md)); dos workers con el mismo mensaje, y el worker que al arrancar reclama lo que dejó uno caído y lo abandona tras 3 entregas ([0005](adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)).
- **PDFs**: el almacenamiento ([0013](adr/0013-guardar-los-pdfs-en-un-volumen-local.md)); los PDFs ilegibles ([0014](adr/0014-usar-pdfpig-para-validar-pdfs-y-generar-la-copia-firmada.md)); la copia firmada con su hoja de firmas, también cuando dos firmas en paralelo se guardan a la vez o un rechazo llega mientras se aplica una firma ([0013](adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).
- **Idempotencia**: `Idempotency-Key`, también con envíos simultáneos y claves vencidas ([0015](adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md)).
- **Firmantes y proveedor de firma**: tokens de firmante, también emitidos a la vez o mientras el worker prepara el documento, y tokens desconocidos, anulados por uno más nuevo o vencidos ([0016](adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)); reintentos del proveedor con espera, intentos agotados y límite de tiempo ([0017](adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)).
- **Avisos**: la URL de cada cliente y su secreto; un aviso por cada cambio que avisa, en la misma transacción y en orden de versión; uno solo con dos cancelaciones a la vez; los tres headers, con una firma que la prueba calcula por su cuenta; los reintentos por un 500, una redirección o el límite de tiempo hasta quedar fallido; el cliente sin URL y el cambio de URL entre intentos ([0020](adr/0020-avisar-al-cliente-con-webhooks-firmados.md)). La reserva vencida con el mismo `webhook-id`, dos notifiers sin duplicados y los envíos simultáneos en total y por cliente ([0021](adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)). Los destinos en redes internas, rechazados sin reintentos ([0022](adr/0022-rechazar-los-destinos-en-redes-internas.md)).
- **Plantillas**: aisladas por cliente, con `Idempotency-Key` y listadas por cursor; dos reemplazos a la vez sin mezclarlos; el documento enviado con una, que sigue su orden con sus roles y no cambia si después se reemplaza o borra; el reintento con la misma clave después de cambiarla, y los 400 cuando los firmantes no la completan ([0023](adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).
- **Lotes**: los documentos válidos creados y los errores de los demás por su posición, un PDF compartido, el 400 sin documentos válidos o fuera de los límites, y `Idempotency-Key` ([0024](adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)); los conteos por estado, aislados por cliente, el filtro `batchId` y el listado por cursor, un solo `batch.finished`, también con dos revisiones a la vez, y un `FAILED` reintentable que termina el lote al pasar su fecha ([0025](adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)).
- **OpenAPI**: el documento y Swagger UI existen solo con su ajuste y sin clave, cada endpoint está descrito, incluidos los cuerpos que la API lee a mano, y cada operación pide la credencial de su política.

## End-to-end

Colección de Postman ejecutada con Newman contra el sistema levantado con `docker compose`. Lo asíncrono se comprueba consultando el estado hasta verlo, nunca con una espera fija.

- **Base**: health checks, el documento OpenAPI, 401 y 403.
- **Recepción**: recibir un documento y consultarlo hasta verlo en `IN_PROGRESS`, un PDF ilegible hasta verlo en `FAILED`, la misma `Idempotency-Key`, 400, 404 entre clientes, el token y el buzón.
- **Firma**: firmar en orden hasta ver `COMPLETED` y descargar el documento firmado, rechazar en paralelo, y 401, 403 y 409 del firmante.
- **Gestión**: actualizar, reemplazar un firmante, listar por cursor y con filtros, cancelar, eliminar, lo que ve soporte, un reintento no permitido y un documento que vence hasta verlo en `EXPIRED`.
- **Avisos**: registrar la URL de avisos en el receptor de la demo, firmar un documento, verificar en el receptor la firma de cada aviso con CryptoJS y su orden por versión, y borrar la URL.
- **Plantillas**: guardar la plantilla del ejemplo, enviar un documento indicando solo al trabajador hasta verlo en `IN_PROGRESS` con los roles en orden, los 400 de un rol desconocido y de la plantilla de otro cliente, y reemplazarla y borrarla sin que el documento cambie.
- **Lotes**: enviar un lote con un documento inválido, repetirlo con la misma clave, el 400 sin documentos válidos, listar sus documentos, el 404 de otro cliente, cancelar sus documentos hasta ver el lote en `FINISHED` y verificar en el receptor la firma de `batch.finished`.

`scripts/e2e.sh` levanta el sistema desde cero en un proyecto de Compose aparte (`firmadocs-e2e`, con la API en el puerto 18080 y el receptor de avisos en el 18081), con los valores de `.env.example`, salvo el proveedor de firma, que ahí responde en menos de un segundo y sin fallas, y las revisiones de vencimientos y de lotes, que corren cada segundo. Ejecuta la colección y lo baja con sus volúmenes, así que no toca el entorno de desarrollo. Para usar la colección en Postman, importar también `postman/local.postman_environment.json`.
