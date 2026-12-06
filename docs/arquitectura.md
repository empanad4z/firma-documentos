# Arquitectura

Estilos y patrones del sistema, el problema que resuelve cada uno, y sus vistas. El resumen de los procesos está en el [README](../README.md#arquitectura).

## Estilos y patrones

| Estilo o patrón | Qué problema resuelve | ADR |
|---|---|---|
| **Capas con puertos y adaptadores**: Domain ← Application ← Infrastructure, y los ejecutables encima | La API, el worker y el dispatcher aplican las mismas reglas; se cambia el almacenamiento, el proveedor de firma o la autenticación sin tocarlas, y el dominio se prueba sin base de datos | [0009](adr/0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md) |
| **Procesos separados por carga** | Recibir, firmar y avisar tienen cargas distintas: cada uno escala y falla sin arrastrar a los otros | [0002](adr/0002-separar-api-worker-y-dispatcher.md), [0021](adr/0021-enviar-los-avisos-desde-un-proceso-propio.md) |
| **Arquitectura orientada a eventos (EDA)** | La firma es lenta, falla a veces y los documentos llegan en picos: la API responde de inmediato y cada cambio de estado dispara de forma asíncrona el trabajo que sigue y el aviso. Los eventos quedan como historial; no es *event sourcing* | [0004](adr/0004-usar-tabla-outbox-para-cola-y-avisos.md), [0010](adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md) |
| **Transactional outbox** | PostgreSQL y Redis no comparten transacción: el cambio y su trabajo se guardan juntos o ninguno, y la API recibe aunque Redis esté caído | [0004](adr/0004-usar-tabla-outbox-para-cola-y-avisos.md) |
| **Consumidores competidores** (Redis Streams con un grupo) | Repartir los trabajos entre N workers, cada uno procesado por uno solo, y retomar los de un worker caído | [0005](adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md), [0018](adr/0018-procesar-un-mensaje-mientras-su-trabajo-no-este-completado.md) |
| **Publicación/suscripción con webhooks** | El cliente se entera de cómo terminó sin consultar: se suscribe con su URL y recibe `document.status_changed`, `signature.applied` y `batch.finished` | [0020](adr/0020-avisar-al-cliente-con-webhooks-firmados.md), [0025](adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md) |
| **Agregado con máquina de estados y concurrencia optimista** | Una sola fuente de reglas para la API, el worker y el dispatcher; dos cambios simultáneos no se pisan (`409`) | [0010](adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md) |
| **Escrituras por el agregado, lecturas por proyecciones** | Los listados y el detalle se leen sin cargar el agregado | [0009](adr/0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md) |
| **Idempotencia de punta a punta** (`Idempotency-Key`, consumidor idempotente, `webhook-id`) | Las entregas son "al menos una vez": repetir una solicitud, un mensaje o un aviso no duplica nada | [0015](adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md), [0018](adr/0018-procesar-un-mensaje-mientras-su-trabajo-no-este-completado.md), [0020](adr/0020-avisar-al-cliente-con-webhooks-firmados.md) |
| **Reintentos con espera creciente y azar** | El proveedor de firma y las URLs de los clientes fallan de forma transitoria | [0005](adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md), [0020](adr/0020-avisar-al-cliente-con-webhooks-firmados.md) |
| **Compartimentos (*bulkhead*) en el notifier** | Un límite de envíos total y otro por cliente: la URL lenta de un cliente no atrasa los avisos de los demás | [0021](adr/0021-enviar-los-avisos-desde-un-proceso-propio.md) |
| **Filtro por cliente cerrado por defecto** | Un cliente nunca ve ni modifica datos de otro, aunque una consulta olvide filtrar | [0008](adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md) |

## Vistas

Contenedores, volúmenes y redes del compose, y quién inicia cada comunicación:

![Vista de despliegue](arquitectura/vista-despliegue.svg)

Componentes de código, sus puertos y adaptadores, y el ejecutable que los contiene:

![Vista lógica](arquitectura/vista-logica.svg)
