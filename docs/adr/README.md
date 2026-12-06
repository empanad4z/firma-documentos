# Registro de decisiones de arquitectura (ADR)

Una ADR (Architecture Decision Record) registra una decisión de arquitectura relevante: el contexto que la motivó, las opciones consideradas, la decisión tomada y sus consecuencias. El objetivo es que cualquier persona entienda por qué el sistema es como es sin tener que preguntar.

## Convenciones

- Un archivo por decisión: `NNNN-titulo-en-kebab-case.md`, con número correlativo de cuatro dígitos según el orden en que se escribe.
- Cada ADR parte de la [plantilla](plantilla.md) y debería caber en una página.
- La documentación está en español; el código, sus identificadores y los mensajes de commit, en inglés.
- Si una decisión cambia, no se edita la ADR original: se escribe una nueva que la referencia, y el índice anota en la original qué ADR la reemplaza, en todo o en parte.

## Proceso

1. Copiar la plantilla con el siguiente número disponible.
2. Revisarla, por ejemplo en un pull request.
3. Agregarla al índice.
4. Registrarla con un commit `docs(adr): NNNN <título en inglés>`.

## Índice

| Nº | Título | Fecha | Reemplazada en parte por |
|---|---|---|---|
| [0001](0001-usar-dotnet-10-lts.md) | Usar .NET 10 (LTS) como plataforma del backend | 2026-12-04 | |
| [0002](0002-separar-api-worker-y-dispatcher.md) | Separar la API, el worker y el dispatcher en procesos independientes | 2026-12-04 | [0021](0021-enviar-los-avisos-desde-un-proceso-propio.md) |
| [0003](0003-usar-postgresql-con-ef-core.md) | Usar PostgreSQL 18 con EF Core como base de datos | 2026-12-04 | |
| [0004](0004-usar-tabla-outbox-para-cola-y-avisos.md) | Usar una tabla outbox en PostgreSQL para encolar trabajos y avisos | 2026-12-04 | [0021](0021-enviar-los-avisos-desde-un-proceso-propio.md) |
| [0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md) | Usar Redis Streams con un grupo de consumidores para la cola de trabajos | 2026-12-04 | [0013](0013-guardar-los-pdfs-en-un-volumen-local.md), [0018](0018-procesar-un-mensaje-mientras-su-trabajo-no-este-completado.md), [0026](0026-procesar-hasta-8-trabajos-por-replica-del-worker.md) |
| [0006](0006-usar-redis-8-6-con-aof-en-cada-escritura.md) | Usar Redis 8.6 con AOF y escritura a disco en cada comando | 2026-12-04 | |
| [0007](0007-usar-api-keys-y-token-por-firmante.md) | Usar API keys para clientes y soporte, y un token por firmante | 2026-12-04 | [0016](0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md) |
| [0008](0008-aislar-clientes-con-filtro-global-de-ef-core.md) | Aislar los datos de cada cliente con un filtro global de EF Core | 2026-12-04 | [0025](0025-calcular-el-avance-del-lote-desde-sus-documentos.md) |
| [0009](0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md) | Organizar el código en dominio, aplicación e infraestructura | 2026-12-04 | [0021](0021-enviar-los-avisos-desde-un-proceso-propio.md) |
| [0010](0010-aplicar-las-transiciones-en-el-agregado-documento.md) | Aplicar las transiciones de estado en el agregado Documento | 2026-12-04 | |
| [0011](0011-usar-minimal-apis-con-validacion-en-tres-niveles.md) | Usar Minimal APIs, con validación en tres niveles | 2026-12-04 | |
| [0012](0012-ejecutar-la-carga-inicial-en-el-bundle-de-migraciones.md) | Ejecutar la carga inicial con UseSeeding en el bundle de migraciones | 2026-12-04 | |
| [0013](0013-guardar-los-pdfs-en-un-volumen-local.md) | Guardar los PDFs en un volumen local y generar la copia firmada al completar el documento | 2026-12-05 | |
| [0014](0014-usar-pdfpig-para-validar-pdfs-y-generar-la-copia-firmada.md) | Usar PdfPig para validar los PDFs y generar la copia firmada | 2026-12-05 | |
| [0015](0015-usar-idempotency-key-en-las-operaciones-que-crean.md) | Usar el header Idempotency-Key en las operaciones que crean | 2026-12-05 | [0023](0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md) |
| [0016](0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md) | Emitir el token del firmante a pedido del cliente, con vencimiento | 2026-12-05 | |
| [0017](0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md) | Simular el proveedor de firma como un adaptador del worker | 2026-12-05 | |
| [0018](0018-procesar-un-mensaje-mientras-su-trabajo-no-este-completado.md) | Procesar un mensaje de la cola mientras su trabajo no esté completado | 2026-12-05 | |
| [0019](0019-paginar-los-listados-por-cursor.md) | Paginar los listados por cursor, con el total a pedido | 2026-12-05 | |
| [0020](0020-avisar-al-cliente-con-webhooks-firmados.md) | Avisar al cliente con webhooks firmados según Standard Webhooks | 2026-12-05 | [0025](0025-calcular-el-avance-del-lote-desde-sus-documentos.md) |
| [0021](0021-enviar-los-avisos-desde-un-proceso-propio.md) | Enviar los avisos desde un proceso propio | 2026-12-05 | |
| [0022](0022-rechazar-los-destinos-en-redes-internas.md) | Rechazar los destinos en redes internas al enviar un aviso | 2026-12-05 | |
| [0023](0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md) | Guardar plantillas de flujo con roles y copiarlas a cada documento | 2026-12-06 | |
| [0024](0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md) | Recibir un lote en una solicitud y aceptar sus documentos válidos | 2026-12-06 | |
| [0025](0025-calcular-el-avance-del-lote-desde-sus-documentos.md) | Calcular el avance del lote a partir de sus documentos y avisar cuando termina | 2026-12-06 | |
| [0026](0026-procesar-hasta-8-trabajos-por-replica-del-worker.md) | Procesar hasta 8 trabajos a la vez en cada réplica del worker | 2026-12-06 | |
