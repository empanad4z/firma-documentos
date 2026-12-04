# API de firma de documentos

Servicio backend que recibe documentos PDF para firma, los procesa de forma asíncrona mediante una cola en Redis y permite administrarlos.

**Estado:** en diseño.

## Cómo levantar

_Pendiente._

## Cómo usar

_Pendiente._

## Arquitectura

_Pendiente._

## Decisiones

Las decisiones de arquitectura se registran como ADRs en [`docs/adr/`](docs/adr/README.md).

## Supuestos

Puntos que el enunciado no especifica, con el valor que se asumió:

- **Hora punta de firmas: 1 firma por segundo.** El enunciado da el pico de documentos recibidos (cientos en pocos minutos), pero no el de firmas. Con ese ritmo y 5,5 s de promedio por operación hacen falta unas 6 firmas simultáneas; dos réplicas del worker cubren 8 ([ADR 0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)).
- **Tolerancia a una caída del proveedor de firma: 7,5 minutos.** Una falla transitoria se reintenta 5 veces, con esperas de 30 s, 1, 2 y 4 min. Si el proveedor sigue caído, el documento pasa a Error y soporte puede reintentarlo ([ADR 0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)).

## Pruebas

_Pendiente._

## Uso de IA

Se usó un asistente de IA (Claude Code) en la implementación del código, para avanzar más rápido en .NET. El foco del trabajo está en el diseño del sistema, en las decisiones y su justificación (ver [`docs/adr/`](docs/adr/README.md)) y en verificar que el sistema funcione como se espera.

## Qué haría con más tiempo

- **Respaldos y réplica de PostgreSQL.** Hoy hay una sola instancia sin respaldos: si se pierde su volumen, se pierden los datos. Agregar respaldos periódicos con recuperación a un punto en el tiempo y una réplica para alta disponibilidad.
- **Réplica de Redis con Sentinel.** Redis corre en una sola instancia: si se cae el nodo, la cola se detiene hasta que vuelve. Una réplica con Sentinel permite seguir operando; como la replicación es asíncrona, un cambio de nodo puede perder las últimas escrituras.
- **Reconciliador de trabajos.** Si se pierden los datos de Redis sin perder los de PostgreSQL (por ejemplo, al borrar su volumen o al restaurar PostgreSQL desde un respaldo), los documentos cuyos trabajos ya se publicaron quedan detenidos. Una tarea periódica que vuelva a publicar los trabajos sin avance por más de cierto tiempo los recuperaría; la idempotencia del worker hace seguro publicarlos de nuevo.
- **Almacenamiento de PDFs tipo S3, con respaldos.** Los PDFs están en un volumen local: se pierden si se pierde el volumen y no sirven si los procesos corren en varias máquinas.
- **Circuit breaker para el proveedor de firma.** Si el proveedor está caído por mucho tiempo, cada documento agota sus reintentos y termina en error. Un circuit breaker pausaría el consumo mientras el proveedor no responde, sin gastar intentos.
