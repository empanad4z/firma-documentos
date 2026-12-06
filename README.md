# API de firma de documentos

Servicio backend que recibe documentos PDF para firma, los procesa de forma asíncrona mediante una cola en Redis y permite administrarlos. Atiende a varias empresas clientes, a sus firmantes y al equipo de soporte de la plataforma.

**Estado:** en desarrollo. Cubre los requisitos funcionales del enunciado:

| Requisito | Cómo se cumple |
|---|---|
| 1. Recepción | `POST /documents` y `POST /batches` (hasta 100 documentos) responden `202`; el worker procesa después, a través de Redis Streams. `GET /batches/{id}` muestra el avance del lote. |
| 2. Firma | Proveedor simulado de 1 a 10 s por firma, con fallas y reintentos; `GET /documents/{id}/signed` descarga la copia con su hoja de firmas. |
| 3. Flujos y firmantes | En orden o en paralelo; el firmante firma o rechaza con su token; vencimiento, cancelar, reemplazar firmantes y plantillas de flujo (`/templates`). |
| 4. Avisos | Cada cliente registra su URL (`PUT /webhook`) y recibe avisos firmados según Standard Webhooks. |
| 5. Gestión | Crear, consultar con historial, actualizar, eliminar y listar con filtros; [operaciones permitidas por estado](docs/estados.md#operaciones-permitidas-por-estado). |
| 6. Varios clientes | Una API key por cliente y un filtro por cliente en cada consulta: el documento de otro cliente responde `404`. |

[Cómo levantar](#cómo-levantar) · [Cómo usar](#cómo-usar) · [Arquitectura](#arquitectura) · [Falencias](#falencias-y-mitigaciones) · [Decisiones](#decisiones-principales) · [Supuestos](#supuestos) · [Pruebas](#pruebas) · [Uso de IA](#uso-de-ia) · [Qué haría con más tiempo](#qué-haría-con-más-tiempo)

## Cómo levantar

Requisito: Docker con Docker Compose v2. Todo se compila dentro de Docker, así que no hace falta el SDK de .NET.

```sh
docker compose up --build --wait
```

Levanta PostgreSQL, Redis, las migraciones con la carga inicial, la API, dos réplicas del worker, el dispatcher, el notifier y un receptor de avisos para la demo, y termina cuando todos están sanos.

| Servicio | Dirección |
|---|---|
| API | `http://localhost:8080` |
| Swagger UI | [`http://localhost:8080/swagger`](http://localhost:8080/swagger) |
| Receptor de avisos de la demo | `http://localhost:8081` |

```sh
curl http://localhost:8080/health/ready
curl -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" http://localhost:8080/me
```

`docker compose down` lo detiene y conserva los datos; con `-v`, borra también la base de datos, la cola y los PDFs. La configuración, los health checks y los logs están en [Operación](docs/operacion.md).

### Simulación de carga

Con el sistema arriba, `docker compose -f docker-compose.simulation.yml up -d` deja a los clientes enviando documentos sin parar y a personas simuladas firmándolos, y muestra en [`http://localhost:3000`](http://localhost:3000) un panel de Grafana con la cola, la outbox y la CPU y memoria de cada proceso. Los parámetros y los experimentos están en [Simulación](docs/simulacion.md).

### Claves de demo

La carga inicial crea dos clientes y dos personas de soporte. La clave viaja en el header `X-Api-Key`, y la base guarda solo su hash ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)).

| Actor | ID | Clave |
|---|---|---|
| Empresa Demo A (cliente) | `11111111-1111-1111-1111-111111111111` | `fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4` |
| Empresa Demo B (cliente) | `22222222-2222-2222-2222-222222222222` | `fdk_cWAXvtrGc08G-vvdfIFTJPs3tmmBj7b9dMfRaz1_Dc0` |
| Soporte Demo 1 | `33333333-3333-3333-3333-333333333333` | `fdk_NZPPewgOVeY2zz3p8bjp7zagQtyeim9ny5zOjeWtlfQ` |
| Soporte Demo 2 | `44444444-4444-4444-4444-444444444444` | `fdk_KpDhNRU9ENRMJlNaiAaVdDzF5k5fKdXjVtsnQtFHNtA` |

## Cómo usar

La forma más rápida es Swagger UI: con **Authorize** se ingresa una clave de demo en `ApiKey` o, para las rutas `/signer`, el token del firmante en `SignerToken`. `POST /documents` y `POST /batches` traen un ejemplo y piden el PDF, por ejemplo [`postman/fixtures/valid.pdf`](postman/fixtures/valid.pdf).

El flujo mínimo con `curl`, como Empresa Demo A:

```sh
KEY=fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4

# 1. Registrar la URL de avisos. El receptor de la demo muestra lo que llega en http://localhost:8081/s/$SESSION
SESSION=$(uuidgen)
curl -X PUT http://localhost:8080/webhook -H "X-Api-Key: $KEY" -H "Content-Type: application/json" \
  -d "{\"url\": \"http://webhook-receiver:8080/$SESSION\"}"

# 2. Enviar un documento: responde 202 con el documento en RECEIVED, y el worker lo prepara después
curl -i http://localhost:8080/documents -H "X-Api-Key: $KEY" -H "Idempotency-Key: $(uuidgen)" \
  -F "file=@postman/fixtures/valid.pdf;type=application/pdf" \
  -F 'document={"title": "Contrato laboral", "signingOrder": "SEQUENTIAL",
                "signers": [{"rut": "11.111.111-1", "name": "Ana Pérez", "email": "ana@example.com", "position": 1}]}'

# 3. Consultarlo hasta verlo en IN_PROGRESS y emitir el token del firmante
curl http://localhost:8080/documents/<id> -H "X-Api-Key: $KEY"
curl -X POST http://localhost:8080/documents/<id>/signers/<signerId>/token -H "X-Api-Key: $KEY"

# 4. Firmar como firmante: responde 202, y el worker aplica la firma con el proveedor simulado
curl -X POST http://localhost:8080/signer/sign -H "X-Signer-Token: fds_…"

# 5. Descargar el documento firmado cuando está COMPLETED
curl -o firmado.pdf http://localhost:8080/documents/<id>/signed -H "X-Api-Key: $KEY"
```

La [guía de uso](docs/guia-de-uso.md) recorre cada operación con su ejemplo: plantillas, lotes, listados con filtros, actualizar, reemplazar firmantes, cancelar y eliminar, rechazar, soporte, el formato y la verificación de los avisos, y los códigos de error. La colección [`postman/`](postman) tiene las mismas solicitudes.

## Arquitectura

Cuatro procesos, que no se llaman entre sí: se comunican solo a través de PostgreSQL y Redis. Un quinto, `migrations`, aplica el esquema y la carga inicial antes que los demás, y termina.

| Proceso | Qué hace | Réplicas | Usa |
|---|---|---|---|
| `api` | Recibe y administra documentos; responde sin esperar la firma | 1, sin estado | PostgreSQL, volumen de PDFs |
| `worker` | Consume la cola: valida el PDF, abre el flujo y aplica cada firma con el proveedor | 2 (`--scale worker=N`) | PostgreSQL, Redis, volumen de PDFs |
| `dispatcher` | Publica en Redis los trabajos de la outbox, vence documentos, termina lotes y limpia | 1 | PostgreSQL, Redis |
| `notifier` | Envía los avisos firmados a la URL de cada cliente | 1 (`--scale notifier=N`) | Solo PostgreSQL |

**Recorrido de un documento:** la API guarda el documento y su trabajo en la outbox en una sola transacción y responde `202` → el dispatcher publica el trabajo en Redis Streams → un worker lo toma y prepara el documento → cada cambio queda en el historial y, si el cliente debe enterarse, como aviso en la outbox → el notifier envía el aviso firmado. Una firma sigue el mismo camino: la API la registra y el worker la aplica.

### Estilos y patrones

| Estilo o patrón | Qué problema resuelve | ADR |
|---|---|---|
| **Capas con puertos y adaptadores**: Domain ← Application ← Infrastructure, y los ejecutables encima | Cuatro procesos aplican las mismas reglas; se cambia el almacenamiento, el proveedor de firma o la autenticación sin tocarlas, y el dominio se prueba sin base de datos | [0009](docs/adr/0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md) |
| **Procesos separados por carga** | Recibir, firmar y avisar tienen cargas distintas: cada uno escala y falla sin arrastrar a los otros | [0002](docs/adr/0002-separar-api-worker-y-dispatcher.md), [0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md) |
| **Arquitectura orientada a eventos (EDA)** | La firma es lenta, falla a veces y los documentos llegan en picos: la API responde de inmediato y cada cambio de estado dispara de forma asíncrona el trabajo que sigue y el aviso. Los eventos quedan como historial; no es *event sourcing* | [0004](docs/adr/0004-usar-tabla-outbox-para-cola-y-avisos.md), [0010](docs/adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md) |
| **Transactional outbox** | PostgreSQL y Redis no comparten transacción: el cambio y su trabajo se guardan juntos o ninguno, y la API recibe aunque Redis esté caído | [0004](docs/adr/0004-usar-tabla-outbox-para-cola-y-avisos.md) |
| **Consumidores competidores** (Redis Streams con un grupo) | Repartir los trabajos entre N workers, cada uno procesado por uno solo, y retomar los de un worker caído | [0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md), [0018](docs/adr/0018-procesar-un-mensaje-mientras-su-trabajo-no-este-completado.md) |
| **Publicación/suscripción con webhooks** | El cliente se entera de cómo terminó sin consultar: se suscribe con su URL y recibe `document.status_changed`, `signature.applied` y `batch.finished` | [0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md), [0025](docs/adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md) |
| **Agregado con máquina de estados y concurrencia optimista** | Una sola fuente de reglas para la API, el worker y el dispatcher; dos cambios simultáneos no se pisan (`409`) | [0010](docs/adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md) |
| **Escrituras por el agregado, lecturas por proyecciones** | Los listados y el detalle se leen sin cargar el agregado | [0009](docs/adr/0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md) |
| **Idempotencia de punta a punta** (`Idempotency-Key`, consumidor idempotente, `webhook-id`) | Las entregas son "al menos una vez": repetir una solicitud, un mensaje o un aviso no duplica nada | [0015](docs/adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md), [0018](docs/adr/0018-procesar-un-mensaje-mientras-su-trabajo-no-este-completado.md), [0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md) |
| **Reintentos con espera creciente y azar** | El proveedor de firma y las URLs de los clientes fallan de forma transitoria | [0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md), [0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md) |
| **Compartimentos (*bulkhead*) en el notifier** | Un límite de envíos total y otro por cliente: la URL lenta de un cliente no atrasa los avisos de los demás | [0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md) |
| **Filtro por cliente cerrado por defecto** | Un cliente nunca ve ni modifica datos de otro, aunque una consulta olvide filtrar | [0008](docs/adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md) |

### Vistas

Contenedores, volúmenes y redes del compose, y quién inicia cada comunicación:

![Vista de despliegue](docs/arquitectura/vista-despliegue.svg)

Componentes de código, sus puertos y adaptadores, y el ejecutable que los contiene:

![Vista lógica](docs/arquitectura/vista-logica.svg)

### Estructura del código

```text
src/
  FirmaDocs.Domain/          agregados Document, FlowTemplate y Batch, reglas de estado y eventos
  FirmaDocs.Application/     casos de uso y puertos
  FirmaDocs.Infrastructure/  adaptadores: PostgreSQL, Redis, PDFs, proveedor simulado y avisos
  FirmaDocs.Api/             ejecutable: endpoints HTTP y su documento OpenAPI
  FirmaDocs.Worker/          ejecutable: consume la cola y firma
  FirmaDocs.Dispatcher/      ejecutable: publica trabajos, vence documentos, termina lotes y limpia
  FirmaDocs.Notifier/        ejecutable: envía los avisos al cliente
tests/                       pruebas de dominio y de integración
postman/, scripts/e2e.sh     pruebas end-to-end
simulation/                  simulación de carga con k6 y su panel de Grafana (docker-compose.simulation.yml)
docs/                        ADRs, estados, guía de uso, operación, pruebas, simulación y diagramas
```

## Falencias y mitigaciones

| Falencia | Qué la mitiga hoy | Qué faltaría |
|---|---|---|
| **PostgreSQL es un punto único de falla**: guarda el estado, la outbox y los avisos. Si cae, la API responde error y nada avanza | Volumen persistente, reinicio automático y procesos que registran el error y reintentan, sin perder lo confirmado | Réplica con conmutación automática (Patroni o un servicio administrado) y respaldos con recuperación a un punto en el tiempo |
| **Redis en una sola instancia**: si cae, la cola se detiene | La API sigue recibiendo, porque los trabajos esperan en la outbox; AOF en cada escritura y `noeviction` | Réplica con Sentinel y un reconciliador que vuelva a publicar los trabajos sin avance |
| **PDFs en un volumen local**: se pierden con el volumen e impiden repartir los procesos en varias máquinas | El volumen sobrevive a reinicios y a `docker compose down` | Almacenamiento tipo S3 con versiones y respaldos |
| **Todo corre en una máquina con Docker Compose**, que reinicia un contenedor que termina, pero no uno que deja de estar sano | Health checks y archivo de latido en cada proceso | Un orquestador con sondas en varios nodos, como Kubernetes |
| **Una réplica de la API, sin balanceador ni límite de solicitudes**: un cliente puede saturarla | La API no guarda estado, así que admite réplicas | Un balanceador con límite por clave y por IP (`429`) |
| **PostgreSQL también hace de cola** (outbox), consultada a intervalos: hasta 1 s para publicar un trabajo y 1 min para vencer documentos o terminar lotes | `FOR UPDATE SKIP LOCKED` y limpieza periódica de la outbox | `LISTEN/NOTIFY` para despertar al dispatcher, y particionar la outbox |
| **El aislamiento entre clientes lo aplica solo la aplicación** | Filtro global cerrado por defecto, SQL a mano que filtra por cliente y pruebas de aislamiento | Row-Level Security y un usuario de base de datos sin permisos sobre el esquema |
| **Una caída larga del proveedor de firma** deja documentos en `FAILED` | 5 intentos con espera (unos 7,5 min) y reintento desde soporte | Un circuit breaker que pause el consumo sin gastar intentos |
| **Los procesos solo escriben logs**: no exponen métricas ni hay alertas | Logs en JSON con el `TraceId` de cada solicitud; para la demo, un [panel de Grafana](docs/simulacion.md) que mide la cola, la outbox y cada contenedor desde fuera | OpenTelemetry con métricas de cada proceso, trazas y alertas |

## Decisiones principales

- **.NET 10 (LTS)** como plataforma, con soporte hasta noviembre de 2028 y dependencias estables ([0001](docs/adr/0001-usar-dotnet-10-lts.md)).
- **PostgreSQL 18 con EF Core** como fuente de verdad: un cambio de estado, su historial y sus mensajes se guardan en una transacción ([0003](docs/adr/0003-usar-postgresql-con-ef-core.md)).
- **Redis 8.6 con AOF y escritura a disco en cada comando**: lo que la cola confirma no se pierde si cae la máquina ([0006](docs/adr/0006-usar-redis-8-6-con-aof-en-cada-escritura.md)).
- **API keys para clientes y soporte, y un token por firmante** que el cliente emite cuando lo necesita y que vence en un día ([0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md), [0016](docs/adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)).
- **Validación en tres niveles**: la forma de la solicitud (`400`), la operación según el estado (`409`) y el PDF legible, en el worker ([0011](docs/adr/0011-usar-minimal-apis-con-validacion-en-tres-niveles.md)).
- **PDFs inmutables en un volumen local**, con la copia firmada generada al completar el documento, y **PdfPig** (Apache 2.0) para validarlos y agregar la hoja de firmas ([0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md), [0014](docs/adr/0014-usar-pdfpig-para-validar-pdfs-y-generar-la-copia-firmada.md)).
- **Proveedor de firma simulado como adaptador del worker**, reemplazable por uno real detrás del mismo puerto ([0017](docs/adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)).
- **Listados paginados por cursor**, sin repetir ni omitir documentos mientras llegan otros ([0019](docs/adr/0019-paginar-los-listados-por-cursor.md)).
- **Avisos según Standard Webhooks**, enviados desde un proceso propio que rechaza destinos en redes internas ([0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md), [0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md), [0022](docs/adr/0022-rechazar-los-destinos-en-redes-internas.md)).
- **Plantillas copiadas a cada documento** al enviarlo ([0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)), y **lotes con aceptación parcial** cuyo avance se calcula a partir de sus documentos ([0024](docs/adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md), [0025](docs/adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)).

El [índice de ADRs](docs/adr/README.md) tiene cada decisión con su contexto, sus opciones y sus consecuencias, y [estados](docs/estados.md), los estados del documento, del firmante y del lote, y qué operaciones permite cada uno.

## Supuestos

Lo que el enunciado no especifica, con el valor que se asumió:

- **Hora punta de 1 firma por segundo**: con 5,5 s de promedio por firma hacen falta unas 6 simultáneas. Cada worker procesa 8, así que uno solo cubre la punta si el otro cae ([ADR 0026](docs/adr/0026-procesar-hasta-8-trabajos-por-replica-del-worker.md)).
- **El proveedor de firma puede caer hasta 7,5 minutos**: se intenta 5 veces, con esperas de 30 s, 1, 2 y 4 min más hasta un 20 %; después, `FAILED`, y soporte reintenta ([ADR 0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)).
- **El proveedor simulado vive en el worker y falla 1 de cada 10 veces** en el compose (0 % en el end-to-end), detrás de un puerto que admite uno real ([ADR 0017](docs/adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)).
- **Soporte es el equipo de la plataforma**: ve los documentos de todos los clientes y reintenta los que fallaron por la plataforma, no los de PDF ilegible ([estados](docs/estados.md#actores)).
- **El cliente define la fecha de vencimiento, que es opcional** ([estados](docs/estados.md#vencimiento)).
- **Para el vencimiento cuenta el momento en que el firmante firma**: pasada la fecha no empieza nada nuevo, pero lo que estaba en curso termina ([estados](docs/estados.md#vencimiento)).
- **El vencimiento se detecta cada minuto**: las operaciones comparan con la fecha al momento, y el estado `EXPIRED` llega hasta un minuto después ([estados](docs/estados.md#vencimiento)).
- **En un flujo en orden, el siguiente firmante se habilita cuando la firma del anterior queda aplicada** ([estados](docs/estados.md#cuándo-puede-actuar)).
- **Las firmas se aplican sobre el PDF original, y la copia firmada se genera al completar el documento**: no hay un documento firmado a medias que descargar ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).
- **El cliente descarga el original siempre y el firmado al completarse; el firmante, el original mientras puede firmar** ([estados](docs/estados.md#operaciones-permitidas-por-estado)).
- **El firmante ve el documento y solo sus propios datos**, no el RUT ni el correo de los otros firmantes.
- **El firmante se identifica con un token que el cliente pide y le hace llegar**: vence en un día y uno nuevo anula el anterior; identificar a la persona queda a cargo del cliente ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md), [ADR 0016](docs/adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)).
- **Los datos del documento son un título obligatorio, una descripción, un tipo y metadatos libres** (un objeto JSON de hasta 4 KB); las reglas de cada campo están en la [guía de uso](docs/guia-de-uso.md#2-recibir-un-documento).
- **Un documento tiene hasta 10 firmantes**, que cubren los contratos y anexos habituales.
- **Un PDF pesa hasta 10 MB**, suficiente para contratos, anexos y finiquitos ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).
- **El correo del firmante no distingue mayúsculas**: se guarda en minúsculas, así que se encuentra igual en el listado, el buzón y la huella de idempotencia ([ADR 0015](docs/adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md)).
- **Una plantilla guarda el orden y los roles, cada uno con un firmante fijo opcional**; el título, los datos y el vencimiento se envían con cada documento ([ADR 0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).
- **Un documento copia la plantilla al enviarse**: cambiarla o borrarla no toca los documentos ya enviados ([ADR 0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).
- **Un lote crea sus documentos válidos e informa los errores de los demás** por su posición; si ninguno es válido, no se crea ([ADR 0024](docs/adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)).
- **Un lote tiene hasta 100 documentos y 50 MB**: los cientos de fin de mes caben en pocas solicitudes ([ADR 0024](docs/adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)).
- **Un lote termina cuando cada documento está en un estado final o en `FAILED` sin reintento posible**, y el dispatcher avisa hasta un minuto después ([ADR 0025](docs/adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)).
- **Un lote no se cancela, no se actualiza ni se elimina**: sus documentos sí, uno por uno ([estados](docs/estados.md#lote)).
- **Se puede cancelar un documento recién recibido** (`RECEIVED`), porque ningún firmante ha actuado ([estados](docs/estados.md#operaciones-permitidas-por-estado)).
- **Eliminar es un borrado lógico, y solo de documentos terminados**: el cliente deja de verlo y soporte lo sigue viendo ([estados](docs/estados.md#estados)).
- **Actualizar cambia solo el título, la descripción, el tipo y los metadatos**, mientras el documento no termine; `metadata` se reemplaza completa ([estados](docs/estados.md#operaciones-permitidas-por-estado)).
- **Un firmante se reemplaza con las reglas con que se le emite un token**; el nuevo puede repetir el RUT del reemplazado, pero no el de otro firmante activo ([estados](docs/estados.md#operaciones-permitidas-por-estado)).
- **Los listados se recorren por cursor**, y el total se entrega solo si se pide ([ADR 0019](docs/adr/0019-paginar-los-listados-por-cursor.md)).
- **La cola en Redis es para procesar documentos, no para los avisos**: el notifier los lee de la outbox en PostgreSQL ([ADR 0004](docs/adr/0004-usar-tabla-outbox-para-cola-y-avisos.md), [ADR 0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)).
- **Recibir un documento no genera aviso**, porque la respuesta ya lo informa ([estados](docs/estados.md#transiciones)).
- **Cada cliente registra una sola URL de avisos**, que recibe todos sus avisos ([ADR 0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).
- **También se avisa cuando se aplica una firma** (`signature.applied`), para que en un flujo en orden el cliente sepa cuándo emitir el siguiente token ([ADR 0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).
- **"Un solo comando" significa sin pasos previos**: el compose trae un valor de demo para cada variable, sin `.env`; en producción, los secretos vendrían de un gestor de secretos.
- **Los clientes se crean con una carga inicial**, sin un alta por API ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)).

## Pruebas

| Nivel | Qué cubre | Cómo se ejecuta |
|---|---|---|
| Dominio | Cada regla de [estados](docs/estados.md), sin base de datos; una prueba recorre cada operación en cada estado | `dotnet test` |
| Integración | Lo que cada ADR promete, contra PostgreSQL y Redis reales con Testcontainers, incluidas las carreras, forzadas en un orden fijo | `dotnet test` (necesita Docker) |
| End-to-end | Los flujos completos con Newman contra el sistema levantado con `docker compose` | `scripts/e2e.sh` (solo Docker) |

El CI ejecuta los tres niveles en cada pull request. El detalle de qué cubre cada nivel está en [Pruebas](docs/pruebas.md).

## Uso de IA

Se usó IA asistida (Claude Code) para la implementación del código, las pruebas y la documentación, con criterios propios de revisión y validación:

- Las decisiones de diseño y los supuestos se revisan y aprueban antes de implementar cada corte, y quedan registrados como ADRs.
- Cada corte se valida con pruebas de dominio, de integración y end-to-end, que el CI ejecuta en cada pull request.
- Antes de cada pull request se revisa la coherencia entre el código, las ADRs, los estados, el README y los diagramas.

Las reglas que sigue el asistente en este repositorio están en [CLAUDE.md](CLAUDE.md).

## Qué haría con más tiempo

**Disponibilidad y operación**
- Cerrar las [falencias](#falencias-y-mitigaciones): réplica de PostgreSQL con respaldos, Redis con Sentinel, almacenamiento tipo S3, un orquestador, un balanceador con límite de solicitudes, un circuit breaker y OpenTelemetry.
- Un reconciliador que vuelva a publicar los trabajos sin avance si Redis pierde sus datos y PostgreSQL no ([ADR 0006](docs/adr/0006-usar-redis-8-6-con-aof-en-cada-escritura.md)).
- Una tarea que borre los PDFs huérfanos, que quedan si el guardado en la base falla después de escribir el archivo ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).
- Pruebas de carga del pico de fin de mes con umbrales en el CI, sobre la [simulación](docs/simulacion.md) que hoy se observa a mano; pruebas de caos (detener workers, Redis y PostgreSQL a mitad de un lote) y un umbral de cobertura en el CI.

**Seguridad**
- OAuth 2.0 client credentials para los clientes y SSO con MFA para soporte, en vez de API keys que no vencen ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)).
- Un usuario de base de datos solo con permisos sobre los datos, separado del dueño del esquema, y Row-Level Security como segunda barrera ([ADR 0008](docs/adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md), [ADR 0012](docs/adr/0012-ejecutar-la-carga-inicial-en-el-bundle-de-migraciones.md)).
- Cifrar el secreto de avisos con una clave de un gestor de secretos y rotarlo sin cortes ([ADR 0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).
- Exigir `https` en las URLs de avisos y enviarlos a través de un proxy de salida ([ADR 0022](docs/adr/0022-rechazar-los-destinos-en-redes-internas.md)).
- Imágenes sin shell (*chiseled*), con las sondas hechas desde un orquestador.

**Avisos**
- Rutas para ver y reenviar los avisos fallidos, y desactivar una URL que responde `410` o falla durante días ([ADR 0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).
- Respetar `429` y `Retry-After` sin gastar intentos.
- Un límite global de envíos por cliente: hoy es de 2 por réplica del notifier ([ADR 0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)).

**Funcionalidad**
- Una versión del PDF por firma, como en una firma PAdES real, y un proveedor de firma real detrás del mismo puerto ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md), [ADR 0017](docs/adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)).
- Una invitación por correo a cada firmante cuando le toca firmar, enviada a través de la outbox.
- Plantillas versionadas, y firmantes adicionales en los documentos enviados con una plantilla en paralelo ([ADR 0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).
- Lotes más grandes, con los PDFs subidos aparte y campos comunes, y cancelar un lote completo ([ADR 0024](docs/adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)).
- Endpoints de soporte para crear clientes y emitir, rotar y revocar sus claves.

## Cómo contribuir

Ramas cortas sobre `main`, commits convencionales y CI en cada pull request: ver [CONTRIBUTING.md](CONTRIBUTING.md).
