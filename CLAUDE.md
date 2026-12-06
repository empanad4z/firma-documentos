# CLAUDE.md

Guía para Claude Code al trabajar con el código de este repositorio.

## Proyecto

API de firma de documentos PDF en .NET 10, con procesamiento asíncrono a través de una cola en Redis. Se construye por cortes verticales: hoy existen el compose completo, las migraciones con carga inicial, la autenticación por API key, los health checks, la recepción de documentos (con `Idempotency-Key`), su preparación asíncrona (outbox → dispatcher → Redis → worker), la emisión del token del firmante con el buzón simulado, la firma y el rechazo con ese token (en orden y en paralelo, con un proveedor simulado y reintentos en la outbox), la descarga del original y del documento firmado, y la gestión: listar por cursor con filtros, actualizar, cancelar, eliminar, reemplazar firmantes, vencer (dispatcher) y las rutas `/support` con el reintento. También existen los avisos al cliente: la URL de cada cliente (`/webhook`), un aviso en la outbox con cada cambio que avisa y su envío firmado desde el proceso `notifier`. Y las plantillas de flujo (`/templates`), con las que el cliente envía documentos indicando solo los firmantes que cambian. Los lotes aún no tienen ADR ni código: `docs/estados.md` deja sus preguntas abiertas.

Fuentes de verdad del diseño, que conviene leer antes de implementar una funcionalidad:

- `docs/adr/`: una ADR por decisión. El código cita en comentarios la ADR que aplica, por ejemplo `(ADR 0007)`.
- `docs/estados.md`: estados del documento, del firmante y del lote, transiciones, quién ejecuta cada operación y qué operaciones permite cada estado (si no la permite, 409).
- `README.md`, sección "Supuestos": interpretaciones del enunciado ya fijadas.

## Comandos

Si el SDK de .NET 10 se instaló por usuario en `~/.dotnet` (con `dotnet-install.sh`) y el PATH está en `~/.bashrc`, los shells no interactivos no lo cargan. En ese caso, anteponer a cada comando `dotnet`:

```sh
export DOTNET_ROOT="$HOME/.dotnet" PATH="$PATH:$HOME/.dotnet:$HOME/.dotnet/tools"
```

```sh
dotnet build                                      # los warnings son errores (TreatWarningsAsErrors)
dotnet test                                       # todo; las pruebas de integración necesitan Docker
dotnet test --project tests/FirmaDocs.Domain.Tests                                     # solo dominio, sin Docker
dotnet test --project tests/FirmaDocs.IntegrationTests --filter-method "*Revoked*"     # una prueba
dotnet test --project tests/FirmaDocs.IntegrationTests --filter-class "*SeedTests"     # una clase
```

`global.json` fija Microsoft.Testing.Platform como runner y las pruebas usan xUnit v3: se usa `--project` y `--filter-method`, `--filter-class` o `--filter-query`, no el `--filter` de VSTest.

Sistema completo y pruebas end-to-end, solo con Docker:

```sh
docker compose up --build --wait    # db, redis, migrations, api (localhost:8080), worker (2 réplicas), dispatcher, notifier y webhook-receiver (localhost:8081)
docker compose down -v              # borra también los volúmenes
scripts/e2e.sh                      # proyecto aparte firmadocs-e2e (API en :18080, receptor en :18081), Newman sobre postman/ y down -v
```

Migraciones (la fábrica de diseño vive en Infrastructure, que es proyecto y startup a la vez):

```sh
dotnet tool restore
dotnet ef migrations add <Nombre> --project src/FirmaDocs.Infrastructure --startup-project src/FirmaDocs.Infrastructure --output-dir Persistence/Migrations
```

El CI (`.github/workflows/ci.yml`) ejecuta en cada pull request `build-and-test` (Release) y `e2e` (`scripts/e2e.sh`).

## Arquitectura

### Procesos (ADRs 0002 y 0021)

Un `Dockerfile` con un target por ejecutable: `migrations`, `api`, `worker`, `dispatcher` y `notifier`.

- `migrations`: bundle de EF Core de un solo uso. Aplica el esquema y la carga inicial, y termina; los demás procesos arrancan después (`service_completed_successfully`).
- `FirmaDocs.Api`: Minimal APIs, sin estado entre solicitudes.
- `FirmaDocs.Worker` (2 réplicas en el compose, `--scale worker=N` para cambiarlo): `SigningJobConsumer` consume el stream `signing:jobs` con el grupo `workers`, hasta 4 trabajos a la vez, y ejecuta `ProcessJob` en un scope por mensaje con el cliente del mensaje (ADR 0005).
- `FirmaDocs.Dispatcher`: `OutboxRelay` publica en Redis los trabajos de la outbox, nunca los avisos, `Housekeeping` borra la outbox completada, los avisos fallidos con más de 7 días y las claves de idempotencia vencidas (ADR 0004) y `ExpirationCheck` vence los documentos pasada su fecha cada `Expiration__Interval` (1 min; 1 s en el e2e): los busca en todos los clientes y vence cada uno en su propio scope con `SetJobClient`, como el worker.
- `FirmaDocs.Notifier` (ADR 0021): `NoticeRelay` envía los avisos al cliente, hasta `Webhooks__MaxConcurrency` (8) a la vez y `Webhooks__MaxConcurrencyPerClient` (2) por cliente: reserva solo tantos como envíos libres tenga (`ReserveDueNotices`), envía cada uno en su propio scope (`DeliverNotice`) y busca más cada segundo o en cuanto termina un envío. Está aparte del dispatcher para que una falla al llamar a la URL de un cliente no detenga la publicación ni el vencimiento, y escala solo (`--scale notifier=N`). Usa solo PostgreSQL, sin la conexión a Redis, y en el compose está en la red `notices`, que solo comparte con `db` y el receptor de la demo (`webhook-receiver`): no llega a Redis ni a la API.
- Los procesos no se llaman entre sí: solo comparten PostgreSQL y Redis (el notifier, solo PostgreSQL). El worker, el dispatcher y el notifier no exponen HTTP; su salud es el archivo `/tmp/healthy`, que `HeartbeatFilePublisher` renueva mientras los chequeos pasan y Docker revisa.

### Capas (ADR 0009)

Domain ← Application ← Infrastructure ← ejecutables.

- `FirmaDocs.Domain` solo referencia la biblioteca base de .NET; `LayerDependencyTests` lo comprueba.
- Application define los puertos (`ICurrentActor`, `IApiKeyAuthenticator`, `IClientQueries`…) e Infrastructure los implementa como clases `internal sealed`.
- Cada ejecutable registra solo los adaptadores que usa, con un método de extensión por adaptador (`AddPersistence`, `AddApiKeyStore`, `AddSignerTokenStore`, `AddDemoMailbox`, `AddActorTenant` o `AddJobTenant`, `AddLocalFileStorage`, `AddPdfInspector`, `AddSignedCopyGenerator`, `AddSimulatedSigningProvider`, `AddJobQueue`, `AddWebhookSender`, `AddDatabaseCheck`, `AddRedisCheck`, `AddHeartbeatFile`). El tenant se registra antes de `AddPersistence`, que deja por omisión uno sin cliente. Los casos de uso los registra cada ejecutable, porque Application no tiene paquetes.
- Carpetas por funcionalidad, no por tipo técnico (`Clients/`, `Documents/`, `Templates/`, `Jobs/`, `Queue/`, `Storage/`, `Pdf/`, `Mailbox/`, `Tenancy/`…); `Infrastructure/Persistence/` solo guarda lo transversal (DbContext, fábrica de diseño, migraciones y carga inicial). Un caso de uso por clase, inyectado directamente, sin mediador.
- Las escrituras pasan por el agregado; los listados y el detalle se leen con proyecciones detrás de un puerto de consulta (`ClientQueries` es el ejemplo). `DocumentReads` tiene las proyecciones del documento que comparten `DocumentQueries` (cliente) y `SupportDocumentQueries` (soporte); quien llama decide qué filtros aplican.

### Autenticación y autorización (ADR 0007)

`X-Api-Key` → `ApiKeyAuthenticationHandler` → `IApiKeyAuthenticator` (busca el SHA-256 en cada solicitud, sin caché, para que una revocación aplique de inmediato) → claims (`ActorClaims`) → `ICurrentActor`, que es lo único que lee el resto del sistema. El firmante sigue el mismo camino con `X-Signer-Token` → `SignerTokenAuthenticationHandler` → `ISignerTokenAuthenticator`; el esquema por omisión (`Actor`) elige el handler según el header.

- `ICurrentActor.ClientId` es el cliente de los datos: el de la clave o, para un firmante, el de su documento (claim `client_id`). `ActorTenant` lo usa, así que el filtro aplica igual al firmante.

- La política de respaldo exige autenticación: un endpoint nuevo queda cerrado por defecto y uno público necesita `.AllowAnonymous()`.
- Un grupo de rutas por actor, con su política (`/documents` → `Client`, `/support` → `Support`, `/signer` → `Signer`). Sin clave ni token, o con uno inválido, revocado, anulado por uno más nuevo o vencido: 401 (el vencido lo dice en `detail`); con uno sin el rol: 403. El token de un firmante en `REPLACED` sigue autenticando, pero sus operaciones responden 409. Las rutas `/signer` no llevan IDs: el token dice qué firmante y qué documento.
- Formato de clave: `fdk_` más 43 caracteres base64url (`ApiKeyFormat`). Las claves y los tokens nunca van a los logs ni a los mensajes de error.

### Persistencia (ADRs 0003 y 0012)

- `FirmaDocsDbContext.Configure` es la única configuración del proveedor (Npgsql y nombres en snake_case). La usan los procesos, la fábrica de diseño y las pruebas, para que todos vean el mismo modelo. Cada entidad se configura con `IEntityTypeConfiguration` en la carpeta de su funcionalidad (por ejemplo, `Infrastructure/Clients/ClientConfiguration.cs`).
- La carga inicial (`DemoDataSeeder`) corre solo con `UseSeeding` en `DesignTimeDbContextFactory`, es decir, dentro del bundle de migraciones; la API, el worker, el dispatcher y el notifier nunca la ejecutan. Es idempotente y, si una clave de demo cambia en el entorno, agrega la nueva y revoca la anterior.
- Configuración por variables de entorno (`ConnectionStrings__Postgres`, `Seed__Enabled`, `Seed__ApiKeys__*`). `docker-compose.yml` trae un valor por omisión para cada una (`${VAR:-demo}`), así que no hace falta un `.env`.
- En una base nueva, el bundle registra un error al consultar `__EFMigrationsHistory` antes de crearla. Es esperado: termina con código 0.

### Reglas decididas

Las que ya tienen código se aplican igual a lo que falta implementar.

- **Agregado `Document`** (ADR 0010): un método por operación de `docs/estados.md`, que recibe el actor y la hora (`TimeProvider` en el caso de uso). Una operación no permitida lanza una excepción de dominio con código, que un solo manejador de la API traduce a 409. La columna `Version` es el token de concurrencia (no `xmin`). Cada cambio registra un evento, y una sola pieza de Application los traduce a historial y outbox en la misma transacción. Cada evento lleva la `Version` en que deja al documento (1 al recibirlo, sin huecos); el historial la guarda con un índice único `(document_id, version)` y se ordena por ella, porque los eventos de un mismo guardado comparten la hora. EF Core inserta el historial antes de actualizar el documento, así que el segundo de dos guardados simultáneos choca primero con ese índice: `UnitOfWork` traduce esa violación a `ConcurrencyConflictException`, igual que el control de `Version`.
- **Outbox** (ADR 0004): tabla en PostgreSQL para trabajos y avisos, tomada con `FOR UPDATE SKIP LOCKED`. Los avisos no pasan por Redis: los envía el notifier, que los lee de la outbox (ADR 0021). `Kind` (`Job` o `Notice`) los separa: el dispatcher toma solo trabajos (`Outbox.LockDueJobsAsync`) y el notifier solo avisos (`LockDueNoticesAsync`); las pruebas que buscan el trabajo de un documento filtran por `Kind`.
- **Cola** (ADRs 0005, 0006 y 0018): Redis Streams con `XADD … IDMP` y `XACKDEL`. Una falla transitoria del proveedor de firma reprograma el trabajo en la outbox (`OutboxMessage.Reschedule`: sube el intento, vuelve a `Pending` con `AvailableAt` futuro y el worker confirma el mensaje); si un trabajo falla por la plataforma, el mensaje queda pendiente, otro worker lo reclama tras 60 s sin actividad y, con más de 3 entregas, el documento pasa a `FAILED` con `PROCESSING_ERROR`. Redis corre con AOF, `appendfsync always` y `noeviction`. Solo el dispatcher configura la ventana de `IDMP` (configurarla la vacía). El worker procesa un mensaje si su trabajo no está `Completed` y el intento coincide, es decir, en `Pending` o `Sent`: el dispatcher marca `Sent` en la misma transacción que publica, así que un worker rápido puede ver todavía `Pending` (ADR 0018, comentario en `ProcessJob` y prueba en `ProcessJobTests`).
- **Aislamiento** (ADR 0008): filtro global de EF Core con nombre `Tenant`, cerrado por defecto. El cliente sale siempre de la clave, nunca del cuerpo ni de la ruta. Un documento de otro cliente responde 404. Se omite con `IgnoreQueryFilters(["Tenant"])` solo en los tres casos de la ADR: soporte (`SupportDocumentQueries`, `DocumentRepository.FindForSupportAsync`), el dispatcher (`ExpiringDocuments`) y el token del firmante (`SignerTokenAuthenticator`); el SQL escrito a mano filtra por cliente explícitamente. El borrado lógico es un segundo filtro con nombre, `Deleted` (`DeletedAt == null`), que solo soporte omite. `templates` tiene el filtro `Tenant` y ninguna excepción. La outbox no es un dato del cliente: no tiene filtro y su SQL (`Outbox.LockDueJobsAsync` y `LockDueNoticesAsync`) recorre todos los clientes. `clients` tampoco tiene filtro, así que el notifier lee la URL de cada cliente sin omitir nada.
- **Validación** (ADRs 0011 y 0014): forma de la solicitud con FluentValidation (400), con un filtro de endpoint en el grupo para los cuerpos JSON y los parámetros de los listados, e invocando el validador directamente en un multipart. Un cuerpo JSON que no se puede enlazar responde 400 con `body` en `BadRequestExceptionHandler`, en todo entorno (`ThrowOnBadRequest`; `MalformedBodyTests` corre en Production, como el compose); operación permitida en el dominio (409); PDF legible en el worker (`FAILED` con `PDF_UNREADABLE`, que no se reintenta). La API solo revisa que el archivo no esté vacío, no supere los 10 MB y empiece con `%PDF-`; nunca interpreta el PDF.
- **Almacenamiento** (ADR 0013): volumen local detrás de `IDocumentStorage`, en `{clientId}/{documentId}/{fileId}.pdf`, con archivos inmutables (temporal y luego renombrado). Primero el archivo y después la base; un huérfano se acepta. Las firmas se aplican sobre el PDF original y la firma que completa el documento genera una copia con hoja de firmas.
- **PDFs** (ADR 0014): PdfPig valida en el worker (abre, no cifrado, al menos una página y cada página legible). La copia firmada (`PdfPigSignedCopyGenerator`) copia las páginas del original y agrega la hoja de firmas con Liberation Sans, embebida como recurso en `Infrastructure/Pdf/Fonts/` con su licencia OFL.
- **Idempotencia** (ADR 0015): header `Idempotency-Key` opcional en las operaciones que crean (`POST /documents` y `POST /templates`, con `IdempotencyKeyHeader`); UUID por cliente (400 si no lo es). La huella es el SHA-256 del PDF y de los datos ya interpretados (`metadata` compacta y con las claves ordenadas, vencimiento en UTC); otra huella con la misma clave responde 422. Se guarda en la misma transacción que lo creado y se retiene 24 h.
- **Gestión** (`docs/estados.md` y supuestos del README): actualizar solo `title`, `description`, `documentType` y `metadata` (JSON Merge Patch, salvo `metadata`, que se reemplaza completa; leído a mano en `DocumentPatchRequest.BindAsync` para distinguir un campo ausente de uno en `null`) mientras el documento no termine; eliminar solo en un estado final; cancelar y actualizar no comparan con la fecha. Reemplazar sigue las reglas de emitir token: el nuevo firmante toma la posición y el estado, puede repetir el RUT del reemplazado pero no el de otro activo (`DUPLICATE_SIGNER`), y el índice único de posición excluye a los `REPLACED`. Un `REPLACED` es final: preparar y habilitar al siguiente en orden solo tocan a los firmantes en `WAITING`. Reintentar (soporte) solo `PROCESSING_ERROR` o `SIGNING_PROVIDER_UNAVAILABLE` antes de la fecha (si no, `NOT_RETRYABLE` o `DOCUMENT_EXPIRED`), con trabajos nuevos en la outbox.
- **Listados** (ADR 0019): keyset sobre `(created_at, id)` descendente con comparación de tuplas (`EF.Functions.LessThan`), cursor opaco `PageCursor` (con `Page<T>`, en `Application/Listing`, compartidos por los listados), `limit` de 1 a 100 (20), `limit + 1` filas para saber si hay otra página y `COUNT` solo con `includeTotal=true`. Los filtros por firmante ignoran a los `REPLACED`. El correo se guarda en minúsculas (`Email.TryParse`), así que `signerEmail`, el buzón y la huella de idempotencia no distinguen mayúsculas. `GET /support/documents` lee `clientId` como texto (`SupportDocumentListRequest`) para que un valor inválido responda 400 con su nombre.
- **Firmante** (ADRs 0007 y 0016): token `fds_` en el header `X-Signer-Token`, guardado como SHA-256. Lo emite el cliente con `POST /documents/{id}/signers/{signerId}/token` (firmante en `WAITING` o `PENDING`, documento en `RECEIVED` o `IN_PROGRESS` y antes del vencimiento); vence en un día (`SignerTokens__Lifetime`), uno nuevo anula el anterior, se escribe en el buzón simulado solo si está activado (`DemoMailbox__Enabled`, así ningún token queda en claro fuera de la demo) y queda en el historial como `SIGNER_TOKEN_ISSUED`, sin aviso. Con él, el firmante consulta su documento (solo sus datos), descarga el original, firma (`202`, `SIGNING`) o rechaza con motivo de hasta 500 caracteres (`200`, documento `REJECTED` al instante, sin cola).
- **Proveedor de firma** (ADRs 0005, 0013 y 0017): `ISigningProvider` firma el SHA-256 del original con el id del firmante como `RequestId` estable; `SimulatedSigningProvider` (`SigningProvider__MinDelay`, `__MaxDelay`, `__FailureRate`) solo lo registra el worker. `ApplySignature` llama al proveedor una vez, sin transacción y con 20 s de límite (`SigningSettings`); una falla o el límite reprograman con 30 s, 1, 2 y 4 min más hasta 20 %, y el quinto intento fallido deja `FAILED` con `SIGNING_PROVIDER_UNAVAILABLE`. Ante un conflicto de concurrencia repite solo el guardado (`IUnitOfWork.DiscardChanges`, releer y el mismo comprobante); si el firmante ya no está aplicando (rechazo), descarta el resultado. La firma que completa el documento genera y guarda la copia firmada antes de guardar.

- **Avisos** (ADRs 0020, 0021 y 0022): `PUT`, `GET` y `DELETE /webhook` (política `Client`) registran, muestran y borran la URL del cliente, una por cliente (`Client.IsValidWebhookUrl`); el secreto `whsec_` (`WebhookSecret.New`) se conserva al cambiar la URL, se borra con ella y se guarda en claro, nunca en los logs. `DocumentEventTranslator` agrega un aviso (`OutboxMessage.Notice`, con `Attempt` 0) en cada cambio de estado con aviso en `docs/estados.md` (`document.status_changed`; uno de `FAILED` a `FAILED` no avisa) y en cada firma aplicada (`signature.applied`). `NoticePayload` arma el cuerpo breve con la `Version` del evento, que el detalle también muestra, y se guarda en una columna `text` para firmar y enviar siempre los mismos bytes. `ReserveDueNotices` toma en una transacción corta los avisos que caben en los envíos libres y en el límite por cliente (`row_number()` por cliente; la consulta externa repite las condiciones para que `FOR UPDATE SKIP LOCKED` no reserve dos veces una fila recién reservada), cuenta el intento, corre el siguiente 1 min y confirma; `DeliverNotice` envía fuera de la transacción a la URL vigente y registra el resultado solo si el intento sigue siendo el reservado. Un 2xx en 15 s (`WebhookSenderSettings`) lo entrega; si no, `NoticeSchedule` (5 s, 5 min, 30 min, 2 h, 5 h, 10 h y 10 h, más hasta 20 %), y el octavo intento lo deja `Failed`; sin URL, `Completed` con `NO_WEBHOOK`. `HttpWebhookSender` usa un solo `HttpClient` sin redirecciones ni proxy y revisa en `ConnectCallback` la IP resuelta (`DestinationGuard`): un destino en una red interna deja el aviso `Failed` con `REJECTED_DESTINATION`, sin reintentos, salvo con `Webhooks__AllowPrivateNetworks=true`, que solo usa el compose.
- **Plantillas** (ADR 0023): `FlowTemplate` guarda un nombre, el orden y de 1 a 10 roles en orden (`TemplateRole`: nombre único sin distinguir mayúsculas y firmante fijo opcional), en una columna `jsonb`; no tiene historial ni avisos. `/templates` (política `Client`): `POST` con `Idempotency-Key` (`templates.create`, 201), `GET` por cursor, `GET`, `PUT` (reemplazo completo; si llegan dos, gana el último) y `DELETE` (definitivo); la plantilla de otro cliente responde 404. Con `templateId` en `POST /documents` no se envían `signingOrder` ni `position` y cada firmante lleva `role`. `ReceiveDocument` busca primero la clave de idempotencia (la huella lleva el `templateId`, no la plantilla combinada), lee la plantilla y llama a `FlowTemplate.Fill`, que devuelve el orden y los firmantes en el orden de la plantilla, o errores que la API responde con 400 (`templateId`, `signers[i].role`, `signers[i].rut` o `signers`). El documento guarda `TemplateId` sin FK y cada firmante su `Role`, que hereda quien lo reemplaza; sin plantilla, `role` es una etiqueta opcional.

### Convenciones de la API

- Enums en JSON como `SNAKE_CASE_UPPER` (`IN_PROGRESS`, `CLIENT`), igual que en `docs/estados.md`.
- Errores como ProblemDetails (RFC 9457), con el `traceId` de la solicitud. Los 409 salen solo de `ConflictExceptionHandler`, con `code`. Los errores de validación nombran los campos como el JSON (`signers[0].rut`).
- Logs en JSON con scopes: `TraceId` y el actor (`UseActorLogScope`). En Development, formato simple de una línea.

## Pruebas

- **Dominio** (`FirmaDocs.Domain.Tests`): las reglas completas de `docs/estados.md`, sin base de datos. `DocumentOperationsByStateTests` lee la tabla "Operaciones permitidas por estado" de `docs/estados.md` (copiada a la salida por el `.csproj`) y prueba cada operación en cada estado: un cambio en la tabla o en el agregado sin el otro la hace fallar.
- **Integración** (`FirmaDocs.IntegrationTests`): solo lo que las ADRs prometen verificar (401 y 403, carga inicial idempotente, aislamiento entre clientes, 409 por concurrencia, atomicidad de la outbox, cola, almacenamiento, PDFs, idempotencia, tokens, listados, vencimiento, limpieza del dispatcher, avisos, plantillas y condiciones de carrera). Un contenedor PostgreSQL 18 por ejecución (`PostgresFixture`, fixture de ensamblado) y una base nueva por prueba (`postgres.NewConnectionString("<prefijo>")`); un Redis 8.6.8 por clase que lo pida (`IClassFixture<RedisFixture>`). La API se levanta con `WebApplicationFactory<Program>` y `UseSetting("ConnectionStrings:Postgres", …)` (más `Storage:Root` temporal); los servicios del worker y del dispatcher, con `JobServices.Build` (`AddWorkerJobs()` registra lo mismo que el `Program` del worker, con el proveedor simulado sin demora ni fallas). `ScriptedSigningProvider` reemplaza al proveedor para fallar, colgarse o pausar, y `TestClock` mueve la hora para esperas y vencimientos. `TestSystem` junta la API, los servicios del worker y un mismo `TestClock` sobre una base nueva, para recorrer un flujo completo ejecutando cada trabajo cuando la prueba lo indica; con el reloj detenido, todo queda con la misma hora: el historial sale igual en orden, porque se ordena por versión, pero lo que se ordena por fecha de creación y un UUID v7 (los firmantes de una misma posición, los trabajos de la outbox) no tiene un orden fijo, así que ahí se avanza el reloj entre las operaciones cuyo orden se comprueba. `TestDatabase.Open(connectionString, tenant)` abre un contexto como lo ve un cliente, o sin cliente con `null`. Los PDFs de prueba están en `Fixtures/` (`TestPdfs`). Los avisos se prueban con `NoticeScenario`: una base nueva, un `WebhookReceiver` (Kestrel en `127.0.0.1` con un puerto libre, que guarda los headers y los bytes recibidos y responde 200, otro código o se detiene en un `Hook`) y un `TestClock`; cada `Notifier()` es una réplica con `AddNotifierServices()`, lo mismo que registra el `Program` del notifier, con las redes internas permitidas salvo en `DestinationGuardTests`, y `StartDueAsync` más `WhenIdleAsync` ejecutan una pasada y esperan sus envíos. `DemoKeys.New()` genera claves aleatorias y `MigrateAndSeed` pasa por la misma fábrica que el bundle, así que ninguna prueba depende de `.env.example`.
- **Condiciones de carrera** (integración): se fuerzan en el mismo orden en cada ejecución, nunca con esperas fijas. `Races.Decorate<T>` envuelve un servicio con un decorador de `PausingServices.cs` (o `RecordingJobQueue`), que llama a un `Hook` en el punto donde se decide la carrera; la prueba lo arma con un `Checkpoint` (detenerse ahí hasta que la prueba lo libere) o un `Rendezvous(n)` (esperar a que lleguen todos), con un límite de 10 s. `TestDatabase.WaitForLockWaitAsync` espera a que una operación quede bloqueada por una fila de otra transacción. El worker se prueba con `SigningJobConsumer` real, que es `public` para eso; un mensaje de un worker caído se simula con `XCLAIM … IDLE … RETRYCOUNT … JUSTID`.
- **End-to-end** (`postman/`): lo asíncrono se comprueba consultando el estado hasta verlo, nunca con una espera fija. Los avisos se leen de la API del receptor de la demo (`receiverUrl`) y su firma se verifica con CryptoJS.

## Convenciones del repositorio

- Documentación en español, en forma impersonal (decisiones en infinitivo: "Usar X"). Código, identificadores, comentarios y commits en inglés.
- Conventional Commits; las ADRs con `docs(adr): NNNN <título en inglés>`. Cada commit deja el repositorio compilando, porque los PRs se fusionan con merge commit, sin squash.
- Ramas cortas `<tipo>/<descripción>` sobre `main`, una por corte vertical. PR con título convencional en inglés y descripción en español según `.github/pull_request_template.md`.
- Una ADR decidida no se edita: se escribe otra que la reemplaza. Las nuevas parten de `docs/adr/plantilla.md` y se agregan al índice de `docs/adr/README.md`.
- Las versiones de paquetes están solo en `Directory.Packages.props`; los `.csproj` los referencian sin versión. La versión de .NET aparece en `Directory.Build.props`, `global.json` y el `Dockerfile`.
- Un proyecto nuevo se agrega también a `FirmaDocs.slnx` y, si lo usa un ejecutable, al paso de restore del `Dockerfile`, que copia cada `.csproj` antes del código.
