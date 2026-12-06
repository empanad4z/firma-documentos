# API de firma de documentos

Servicio backend que recibe documentos PDF para firma, los procesa de forma asíncrona con una cola en Redis y permite administrarlos. Atiende a varias empresas clientes, a sus firmantes y al equipo de soporte.

| Requisito | Cómo se cumple |
|---|---|
| 1. Recepción | `POST /documents` y `POST /batches` (hasta 100 documentos) responden `202` y un worker procesa después; `GET /batches/{id}` muestra el avance del lote |
| 2. Firma | Proveedor simulado de 1 a 10 s, con fallas y reintentos; `GET /documents/{id}/signed` descarga la copia con su hoja de firmas |
| 3. Flujos y firmantes | En orden o en paralelo; firmar o rechazar con un token por firmante; vencimiento, cancelar, reemplazar firmantes y plantillas (`/templates`) |
| 4. Avisos | `PUT /webhook` registra la URL del cliente, que recibe un aviso firmado en cada cambio de estado |
| 5. Gestión | Crear, consultar con historial, actualizar, eliminar y listar con filtros; [operaciones por estado](docs/estados.md#operaciones-permitidas-por-estado) |
| 6. Varios clientes | Una API key por cliente y un filtro por cliente en cada consulta: el documento de otro cliente responde `404` |

[Cómo levantar](#cómo-levantar) · [Cómo usar](#cómo-usar) · [Arquitectura](#arquitectura) · [Decisiones](#decisiones) · [Supuestos](#supuestos) · [Pruebas](#pruebas) · [Uso de IA](#uso-de-ia) · [Qué haría con más tiempo](#qué-haría-con-más-tiempo)

## Cómo levantar

Solo hace falta Docker con Compose v2; todo se compila dentro de Docker.

```sh
docker compose up --build --wait
```

Levanta PostgreSQL, Redis, las migraciones con la carga inicial, la API, dos workers, el dispatcher, el notifier y un receptor de avisos para la demo. `docker compose down -v` lo detiene y borra los datos.

| Servicio | Dirección |
|---|---|
| Swagger UI | [`http://localhost:8080/swagger`](http://localhost:8080/swagger) |
| API | `http://localhost:8080` |
| Receptor de avisos de la demo | `http://localhost:8081` |

La configuración, los health checks y los logs están en [Operación](docs/operacion.md); una simulación de carga con k6 y un panel de Grafana, en [Simulación](docs/simulacion.md).

### Claves de demo

La carga inicial crea dos clientes y dos personas de soporte. La clave va en el header `X-Api-Key` ([ADR 0007][0007]).

| Actor | ID | Clave |
|---|---|---|
| Empresa Demo A (cliente) | `11111111-1111-1111-1111-111111111111` | `fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4` |
| Empresa Demo B (cliente) | `22222222-2222-2222-2222-222222222222` | `fdk_cWAXvtrGc08G-vvdfIFTJPs3tmmBj7b9dMfRaz1_Dc0` |
| Soporte Demo 1 | `33333333-3333-3333-3333-333333333333` | `fdk_NZPPewgOVeY2zz3p8bjp7zagQtyeim9ny5zOjeWtlfQ` |
| Soporte Demo 2 | `44444444-4444-4444-4444-444444444444` | `fdk_KpDhNRU9ENRMJlNaiAaVdDzF5k5fKdXjVtsnQtFHNtA` |

## Cómo usar

En [Swagger UI](http://localhost:8080/swagger), **Authorize** recibe una clave de demo (`ApiKey`) o el token de un firmante (`SignerToken`).

- [Recorrido](docs/recorrido.md): el flujo principal paso a paso, con capturas.
- [Guía de uso](docs/guia-de-uso.md): cada operación con su ejemplo en `curl` y los códigos de error.
- [`postman/`](postman): las mismas solicitudes, para importar en Postman.

## Arquitectura

Cuatro procesos que no se llaman entre sí: solo comparten PostgreSQL y Redis (el notifier, solo PostgreSQL).

| Proceso | Qué hace | Réplicas |
|---|---|---|
| `api` | Recibe y administra documentos; responde sin esperar la firma | 1, sin estado |
| `worker` | Consume la cola: valida el PDF y aplica cada firma con el proveedor | 2 (`--scale worker=N`) |
| `dispatcher` | Publica en Redis los trabajos de la outbox, vence documentos y termina lotes | 1 |
| `notifier` | Envía los avisos firmados a la URL de cada cliente | 1 (`--scale notifier=N`) |

Un documento recorre este camino: la API lo guarda junto con su trabajo en la outbox y responde `202` → el dispatcher publica el trabajo en Redis → un worker lo procesa → cada cambio queda en el historial y, si el cliente debe enterarse, como aviso en la outbox → el notifier lo envía.

![Vista de despliegue](docs/arquitectura/vista-despliegue.svg)

Los patrones, el problema que resuelve cada uno y la vista lógica están en [Arquitectura](docs/arquitectura.md).

```text
src/
  FirmaDocs.Domain/          agregados Document, FlowTemplate y Batch, reglas de estado y eventos
  FirmaDocs.Application/     casos de uso y puertos
  FirmaDocs.Infrastructure/  adaptadores: PostgreSQL, Redis, PDFs, proveedor simulado y avisos
  FirmaDocs.Api/             ejecutable: endpoints HTTP y su documento OpenAPI
  FirmaDocs.Worker/          ejecutable: consume la cola y firma
  FirmaDocs.Dispatcher/      ejecutable: publica trabajos, vence documentos y termina lotes
  FirmaDocs.Notifier/        ejecutable: envía los avisos al cliente
tests/                       pruebas de dominio y de integración
postman/, scripts/e2e.sh     pruebas end-to-end
simulation/                  simulación de carga con k6 y Grafana
docs/                        ADRs, estados, arquitectura, guía de uso, recorrido, operación, pruebas y simulación
```

## Decisiones

Estas son las decisiones que más pesan en el diseño. Cada una tiene su ADR, con las opciones que descarté y sus consecuencias ([índice](docs/adr/README.md)).

- **Separé el sistema en procesos según su carga.** Recibir, firmar y avisar se comportan distinto: la API debe responder rápido, la firma es lenta y falla, y avisar depende de servidores ajenos. Cada proceso escala por separado y aísla sus fallas: con Redis caído la API sigue recibiendo, y la URL lenta de un cliente no atrasa las firmas ni los avisos de los demás ([0002], [0021]).
- **PostgreSQL es la fuente de verdad; Redis solo reparte el trabajo.** El estado, el historial, la outbox y los avisos se guardan en una misma transacción. Redis corre con AOF en cada escritura, para no perder lo que la cola ya confirmó ([0003], [0006]).
- **Usé una outbox transaccional.** PostgreSQL y Redis no comparten transacción, así que el documento y su trabajo se guardan juntos en la base y el dispatcher los publica después. Nunca queda un documento sin su trabajo, ni un trabajo de un documento que no se guardó ([0004]).
- **Asumí que todo se entrega al menos una vez, y lo hice idempotente.** Redis Streams reparte los trabajos entre los workers y reasigna los de uno caído; un worker procesa un mensaje solo si su trabajo no está completado. Hacia afuera, `Idempotency-Key` en lo que crea y `webhook-id` en los avisos evitan duplicados ([0005], [0015], [0018]).
- **Puse las reglas de estado en el agregado `Document`.** La API, el worker y el dispatcher aplican las mismas transiciones: lo no permitido responde `409`, y dos cambios simultáneos no se pisan gracias a la versión del documento. Cada cambio deja un evento que se convierte en historial y en aviso ([0010]).
- **El aislamiento entre clientes no depende de acordarse de filtrar.** El cliente sale siempre de la API key, y un filtro global de EF Core, cerrado por defecto, se aplica a cada consulta ([0007], [0008]).
- **Los avisos siguen Standard Webhooks.** Van firmados con HMAC, con 8 intentos en algo más de un día, un límite de envíos por cliente y rechazo de destinos en redes internas ([0020], [0021], [0022]).
- **Separé el dominio de la infraestructura con puertos y adaptadores.** El proveedor de firma, el almacenamiento y la autenticación se cambian sin tocar las reglas, y el dominio se prueba sin base de datos ([0009], [0017]).
- **Elegí versiones con soporte largo y maduras**: .NET 10 (LTS), PostgreSQL 18 con EF Core, Redis 8.6 y PdfPig para los PDFs ([0001], [0003], [0006], [0014]).

## Supuestos

Lo que el enunciado no especifica, con el valor que asumí. El detalle está en [estados](docs/estados.md) y en las ADRs.

**Capacidad y firma**
- Hora punta de 1 firma por segundo: con 5,5 s por firma bastan unas 6 simultáneas, y cada worker procesa 8, así que uno solo la cubre ([0026]).
- El proveedor de firma puede caer hasta 7,5 min: se intenta 5 veces con espera creciente; después, `FAILED`, y soporte puede reintentar.
- El proveedor simulado falla 1 de cada 10 veces en el compose (0 % en el end-to-end).
- Un PDF pesa hasta 10 MB y un documento tiene hasta 10 firmantes.

**Flujo**
- En orden, el siguiente firmante se habilita cuando la firma del anterior queda aplicada.
- El vencimiento es opcional y lo define el cliente. Cuenta el momento en que el firmante firma, y `EXPIRED` llega hasta 1 min después de la fecha.
- Las firmas se aplican sobre el PDF original y la copia firmada se genera al completar el documento: no hay un firmado a medias.
- El cliente descarga el original siempre y el firmado al completarse; el firmante, el original mientras puede firmar.
- El firmante se identifica con un token que el cliente pide y le hace llegar. Vence en un día, uno nuevo anula el anterior y el firmante ve solo sus propios datos.
- Se puede cancelar un documento recién recibido. Eliminar es un borrado lógico, solo de documentos terminados, que soporte sigue viendo.
- Actualizar cambia solo el título, la descripción, el tipo y los metadatos, mientras el documento no termine.
- El firmante nuevo puede repetir el RUT del reemplazado, pero no el de otro firmante activo.

**Datos y listados**
- Un documento tiene un título obligatorio, una descripción, un tipo y metadatos JSON libres de hasta 4 KB.
- El correo del firmante no distingue mayúsculas.
- Los listados se recorren por cursor, y el total se entrega solo si se pide.

**Plantillas y lotes**
- Una plantilla guarda el orden y los roles, con un firmante fijo opcional. Cada documento la copia al enviarse, así que cambiarla no toca lo ya enviado.
- Un lote tiene hasta 100 documentos y 50 MB: crea los válidos e informa los errores de los demás.
- Un lote termina cuando cada documento está en un estado final o en `FAILED` sin reintento posible. No se cancela ni se elimina; sus documentos sí, uno por uno.

**Avisos**
- Cada cliente registra una sola URL de avisos.
- Recibir un documento no genera aviso, porque la respuesta ya lo informa.
- También se avisa cada firma aplicada (`signature.applied`), para que el cliente sepa cuándo emitir el token del siguiente firmante.

**Operación**
- Soporte es el equipo de la plataforma: ve los documentos de todos los clientes y reintenta los que fallaron por la plataforma.
- "Un solo comando" significa sin pasos previos: el compose trae un valor de demo para cada variable, sin `.env`.
- Los clientes se crean con la carga inicial, sin un alta por API.

## Pruebas

| Nivel | Qué cubre | Cómo se ejecuta |
|---|---|---|
| Dominio | Cada regla de [estados](docs/estados.md), sin base de datos; una prueba recorre cada operación en cada estado | `dotnet test` |
| Integración | Lo que cada ADR promete, contra PostgreSQL y Redis reales con Testcontainers, incluidas las carreras, forzadas en un orden fijo | `dotnet test` (necesita Docker) |
| End-to-end | Los flujos completos con Newman contra el sistema levantado con `docker compose` | `scripts/e2e.sh` (solo Docker) |

El CI ejecuta los tres niveles en cada pull request. El detalle está en [Pruebas](docs/pruebas.md).

## Uso de IA

Se usó IA asistida (Claude Code) para implementar el código, las pruebas y la documentación, con criterios propios de revisión:

- Las decisiones de diseño y los supuestos se revisan y aprueban antes de implementar cada corte, y quedan como ADRs.
- Cada corte se valida con pruebas de dominio, de integración y end-to-end, que el CI ejecuta en cada pull request.
- Antes de cada pull request se revisa la coherencia entre el código, las ADRs, los estados, el README y los diagramas.

Las reglas que sigue el asistente en este repositorio están en [CLAUDE.md](CLAUDE.md).

## Qué haría con más tiempo

| Límite de hoy | Qué haría |
|---|---|
| PostgreSQL es un punto único de falla: guarda el estado, la outbox y los avisos | Réplica con conmutación automática y respaldos con recuperación a un punto en el tiempo |
| Redis corre en una sola instancia: si cae, la cola se detiene (la API sigue recibiendo) | Sentinel, y un reconciliador que vuelva a publicar los trabajos sin avance si Redis pierde sus datos ([0006]) |
| Los PDFs están en un volumen local, en una sola máquina | Almacenamiento tipo S3 con versiones y respaldos, y una tarea que borre los PDFs huérfanos ([0013]) |
| Todo corre en una máquina, con una sola API y sin límite de solicitudes | Un orquestador como Kubernetes, y un balanceador con límite por clave (`429`) |
| La outbox se consulta a intervalos: hasta 1 s para publicar un trabajo | `LISTEN/NOTIFY` para despertar al dispatcher, y particionar la outbox |
| El aislamiento entre clientes lo aplica solo la aplicación | Row-Level Security y un usuario de base de datos sin permisos sobre el esquema |
| Una caída larga del proveedor de firma deja documentos en `FAILED` | Un circuit breaker que pause el consumo sin gastar intentos |
| Solo hay logs; la [simulación](docs/simulacion.md) mide la carga desde fuera | OpenTelemetry con métricas, trazas y alertas |
| La carga se observa a mano | Pruebas de carga con umbrales en el CI, pruebas de caos y un umbral de cobertura |

**Seguridad:** OAuth 2.0 para los clientes y SSO con MFA para soporte, en vez de API keys que no vencen; el secreto de avisos cifrado y rotable; `https` obligatorio en las URLs de avisos.

**Funcionalidad:** una versión del PDF por firma, como en una firma PAdES real, y un proveedor real detrás del mismo puerto ([0013], [0017]); invitación por correo al firmante; reenviar los avisos fallidos y un límite global de envíos por cliente; plantillas versionadas; cancelar un lote completo; alta de clientes y rotación de claves por API.

## Cómo contribuir

Ramas cortas sobre `main`, commits convencionales y CI en cada pull request: ver [CONTRIBUTING.md](CONTRIBUTING.md).

[0001]: docs/adr/0001-usar-dotnet-10-lts.md
[0002]: docs/adr/0002-separar-api-worker-y-dispatcher.md
[0003]: docs/adr/0003-usar-postgresql-con-ef-core.md
[0004]: docs/adr/0004-usar-tabla-outbox-para-cola-y-avisos.md
[0005]: docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md
[0006]: docs/adr/0006-usar-redis-8-6-con-aof-en-cada-escritura.md
[0007]: docs/adr/0007-usar-api-keys-y-token-por-firmante.md
[0008]: docs/adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md
[0009]: docs/adr/0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md
[0010]: docs/adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md
[0013]: docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md
[0014]: docs/adr/0014-usar-pdfpig-para-validar-pdfs-y-generar-la-copia-firmada.md
[0015]: docs/adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md
[0017]: docs/adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md
[0018]: docs/adr/0018-procesar-un-mensaje-mientras-su-trabajo-no-este-completado.md
[0020]: docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md
[0021]: docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md
[0022]: docs/adr/0022-rechazar-los-destinos-en-redes-internas.md
[0026]: docs/adr/0026-procesar-hasta-8-trabajos-por-replica-del-worker.md
