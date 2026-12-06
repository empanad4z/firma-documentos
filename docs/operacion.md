# Operación

Configuración, salud y logs del sistema que levanta `docker compose`. Para levantarlo, ver el [README](../README.md#cómo-levantar).

## Configuración

Cada variable tiene un valor de demo en `docker-compose.yml`. Para cambiar alguno, copiar [`.env.example`](../.env.example) a `.env` y editarlo: ahí están los puertos de la API y del receptor de avisos, las credenciales de PostgreSQL y Redis, la demora y la tasa de fallas del proveedor de firma simulado ([ADR 0017](adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)), cuántos trabajos procesa a la vez cada réplica del worker, cada cuánto se revisan los vencimientos y los lotes terminados, la activación de la carga inicial, del buzón simulado y de Swagger UI, el permiso del notifier para enviar avisos a redes internas, que el receptor de la demo necesita ([ADR 0022](adr/0022-rechazar-los-destinos-en-redes-internas.md)), y las claves de demo. Si una clave de demo cambia, la carga inicial agrega la nueva y revoca la anterior ([ADR 0012](adr/0012-ejecutar-la-carga-inicial-en-el-bundle-de-migraciones.md)).

Los procesos leen además estas variables, con un valor por omisión en el código:

| Variable | Proceso | Por omisión | Qué define |
|---|---|---|---|
| `Storage__Root` | API y worker | `/data/documents` | Carpeta de los PDFs, en el volumen `documents` ([ADR 0013](adr/0013-guardar-los-pdfs-en-un-volumen-local.md)) |
| `SignerTokens__Lifetime` | API | `1.00:00:00` (un día) | Cuánto dura un token de firmante ([ADR 0016](adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)) |
| `DemoMailbox__Enabled` | API | `false` (el compose lo activa) | Si se guardan las invitaciones, con el token en claro, y existe `GET /demo/mailbox`, que las muestra |
| `OpenApi__Enabled` | API | `false` (el compose y Development lo activan) | Si existen el documento OpenAPI en `/openapi/v1.json` y Swagger UI en `/swagger`, ambos sin clave |
| `Expiration__Interval` | Dispatcher | `00:01:00` (un minuto) | Cada cuánto se pasan a `EXPIRED` los documentos vencidos ([estados](estados.md#vencimiento)) |
| `BatchFinish__Interval` | Dispatcher | `00:01:00` (un minuto) | Cada cuánto se buscan los lotes terminados para avisar con `batch.finished` ([ADR 0025](adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)) |
| `Worker__MaxConcurrentJobs` | Worker | `8` | Cuántos trabajos procesa cada réplica a la vez ([ADR 0026](adr/0026-procesar-hasta-8-trabajos-por-replica-del-worker.md)). Un trabajo pasa casi todo su tiempo esperando al proveedor, sin conexión a PostgreSQL, así que subirlo cuesta sobre todo la memoria de los PDFs en curso. Si todos guardan a la vez, cada uno usa una conexión: réplicas × este valor, más los demás procesos, debe caber en el `max_connections` de PostgreSQL (100) |
| `Webhooks__AllowPrivateNetworks` | Notifier | `false` (el compose lo activa) | Si se envían avisos a direcciones de redes internas, como la del receptor de la demo ([ADR 0022](adr/0022-rechazar-los-destinos-en-redes-internas.md)) |
| `Webhooks__MaxConcurrency` | Notifier | `8` | Cuántos avisos envía cada réplica a la vez ([ADR 0021](adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)) |
| `Webhooks__MaxConcurrencyPerClient` | Notifier | `2` | De esos, cuántos a un mismo cliente, entre 1 y `Webhooks__MaxConcurrency` |

## Salud y logs

- **Health checks.** `GET /health/live` responde si el proceso está vivo y `GET /health/ready`, si además llega a PostgreSQL. No piden clave. La API no usa Redis, así que sigue recibiendo documentos aunque Redis esté caído: los trabajos esperan en la outbox ([ADR 0004](adr/0004-usar-tabla-outbox-para-cola-y-avisos.md)). El worker, el dispatcher y el notifier no exponen endpoints ([ADR 0002](adr/0002-separar-api-worker-y-dispatcher.md), [ADR 0021](adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)): mientras llegan a PostgreSQL y, el worker y el dispatcher, también a Redis, renuevan un archivo de latido que Docker revisa.
- **Logs.** En JSON por la salida estándar (`docker compose logs`). Las líneas que se escriben durante una solicitud llevan su `TraceId` y, si está autenticada, el actor. Las respuestas de error ([RFC 9457](https://www.rfc-editor.org/rfc/rfc9457)) incluyen el mismo `traceId`, para buscarlo en los logs. Ninguna clave, token ni secreto de avisos aparece en ellos.
- **Carga.** Los procesos no exponen métricas. Para la demo, la [simulación](simulacion.md) genera carga y muestra en Grafana la cola, la outbox y la CPU y memoria de cada contenedor.
- **Primer arranque.** En una base nueva, `migrations` registra un error al consultar `__EFMigrationsHistory`, porque el proveedor de PostgreSQL consulta esa tabla antes de crearla. Es esperado: el proceso aplica las migraciones y termina con código 0.
