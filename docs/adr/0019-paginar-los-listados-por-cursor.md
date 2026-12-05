# 0019. Paginar los listados por cursor, con el total a pedido

- Fecha: 2026-12-05
- Requisitos: "El problema" y "5. Gestión de documentos"

## Contexto

El enunciado pide listar documentos con filtros por estado, fechas y firmante. Soporte necesita además revisar qué documentos hay, en qué estado está cada uno y quién falta por firmar, en todos los clientes ([ADR 0008](0008-aislar-clientes-con-filtro-global-de-ef-core.md)). Un listado no puede devolver todo de una vez, así que se entrega por páginas.

Quienes más listan son los sistemas de los clientes (ERP o sistemas propios), que recorren el listado completo, por ejemplo para sincronizar estados; no hay una pantalla donde una persona salte a la página 7. A fin de mes llegan cientos de documentos en pocos minutos, así que un listado ordenado por los más recientes cambia mientras se recorre.

Los documentos tienen un id UUIDv7, ordenado por fecha, y la tabla ya tiene un índice por `(client_id, created_at)`.

## Opciones consideradas

1. **Offset**: `?page=3&pageSize=20`, que se traduce en `LIMIT 20 OFFSET 40`, con el total en cada respuesta.
   - A favor: permite saltar a cualquier página y mostrar "página 3 de 12"; se puede ordenar por cualquier columna; es lo más simple de implementar y de usar.
   - En contra: si llegan documentos mientras se recorre, la página siguiente repite filas, y si se elimina uno, se omite otra. Según la [documentación de PostgreSQL](https://www.postgresql.org/docs/current/queries-limit.html), "the rows skipped by an OFFSET clause still have to be computed inside the server", así que cada página cuesta más que la anterior. El total es un `COUNT` con los mismos filtros en cada solicitud.
2. **Cursor (keyset)**: `?limit=20&cursor=…`, donde el cursor indica el último documento entregado y la siguiente página empieza después de él (`WHERE (created_at, id) < (…)`).
   - A favor: no repite ni omite filas aunque lleguen o se eliminen documentos, porque la posición la marca un documento y no un número de filas; con un índice, cada página cuesta lo mismo.
   - En contra: no se puede saltar a la página N ni hay total; cada orden necesita su índice y su cursor; el cursor hay que codificarlo y validarlo.

Es el mismo cambio que hizo [Slack](https://slack.engineering/evolving-api-pagination-at-slack/), que pasó de offset a cursor porque, con datos que se escriben con frecuencia, "the page window becomes unreliable, potentially skipping or returning duplicate results". [Stripe](https://docs.stripe.com/api/pagination) también pagina sus listados por cursor.

## Decisión

Paginar por cursor (opción 2), porque los listados los recorren sobre todo otros sistemas, y para ellos importa más no repetir ni omitir documentos que saltar a una página. Se aplica a `GET /documents` y a `GET /support/documents`, y servirá igual para los lotes y las plantillas.

- **Orden fijo:** por fecha de creación, del más reciente al más antiguo, con el id como desempate para dos documentos creados en el mismo instante.
- **Cursor opaco:** la fecha de creación y el id del último documento entregado, en base64url. El cliente no lo interpreta: lo devuelve tal cual. Si no se puede leer, responde 400.
- **Tamaño:** `limit` entre 1 y 100, 20 por omisión. Se pide un documento más del límite para saber si hay otra página.
- **Respuesta:** `items` y `nextCursor`, que es `null` en la última página.
- **El cursor vale con los mismos filtros.** Si los filtros cambian, se empieza sin cursor.
- **Total a pedido:** con `includeTotal=true`, la respuesta agrega `total`, un `COUNT` con los mismos filtros. Se calcula solo si se pide, así que una pantalla lo pide en la primera página y avanza sin él.
- **Índices:** `(client_id, created_at, id)` para el listado de cada cliente, y `(created_at, id)` para el de soporte.

## Consecuencias

- Un sistema que recorre el listado mientras llegan documentos no ve repetidos ni pierde ninguno, y cada página cuesta lo mismo.
- No se salta a una página. Para llegar a una fecha se filtra: `createdTo=2026-12-01T00:00:00-03:00` empieza en fin de noviembre.
- El total es una foto del momento en que se pidió: si llegan documentos mientras se recorre, deja de coincidir con las páginas.
- El total cuesta según el tamaño del resultado. Por cliente y con filtros es barato; en soporte, sin filtros, recorre todos los documentos.
- Ordenar por otro campo exige otro índice y otro cursor; hoy el orden es fijo.

## Cómo se verifica

- Una prueba de integración recorre un listado mientras se reciben documentos nuevos: ningún documento aparece dos veces ni falta uno de los que existían al empezar.
- Con `includeTotal=true`, el total coincide con los documentos que cumplen los filtros.
- Un cursor alterado responde 400.

## Cuándo revisarla

- Si el conteo de soporte se vuelve lento: acotarlo y responder "más de 10.000", como hacen los buscadores.
- Si una pantalla necesita ordenar por otro campo (por ejemplo, por vencimiento): un índice y un cursor por cada orden.
- Si una pantalla para personas necesita saltar de página: offset solo en esa ruta, con el riesgo de repetidos anotado.
