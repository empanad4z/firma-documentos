# 0002. Separar la API, el worker y el dispatcher en procesos independientes

- Fecha: 2026-12-04
- Requisitos: "1. Recepción de documentos", "2. Firma" y "Restricciones y qué evaluamos"

## Contexto

La API debe responder de inmediato y el procesamiento ocurre después, a través de una cola en Redis. La firma tarda entre 1 y 10 segundos por operación y los documentos llegan en picos (cientos en pocos minutos a fin de mes). Recibir y procesar tienen cargas distintas: la recepción depende de cuántas solicitudes llegan; el procesamiento, de cuántos documentos esperan en la cola.

Además de la firma hay trabajos livianos en segundo plano, como publicar trabajos en la cola, avisar al cliente y detectar vencimientos, que se definen en otras ADRs. La firma crece con el volumen de documentos; los trabajos livianos no. Todo el sistema se levanta con un solo comando en Docker.

## Opciones consideradas

1. **Un solo proceso**: la API ejecuta también los trabajos en segundo plano.
   - A favor: un solo contenedor que construir y desplegar.
   - En contra: escalar la recepción escala el procesamiento y viceversa; un pico de firmas compite por recursos con las respuestas de la API; un reinicio detiene ambos.
2. **API y un worker para todos los trabajos**.
   - A favor: la recepción y el procesamiento escalan por separado.
   - En contra: escalar la firma multiplica también los trabajos livianos; una falla en la firma detiene los avisos y los vencimientos.
3. **API y un ejecutable de worker con roles**: según una variable de entorno, el mismo ejecutable firma o ejecuta los trabajos livianos.
   - A favor: los roles escalan por separado con una sola imagen.
   - En contra: lo que corre cada contenedor depende de una variable que puede quedar mal configurada; cada contenedor carga dependencias que no usa.
4. **API, worker y dispatcher como ejecutables separados**: el worker consume la cola y firma; el dispatcher publica trabajos en la cola, envía avisos y detecta vencimientos.
   - A favor: cada proceso arranca exactamente sus componentes, y escala y falla por separado.
   - En contra: un proyecto y una imagen más.

## Decisión

Separar la API, el worker y el dispatcher en tres ejecutables (opción 4), porque la recepción, la firma y los trabajos livianos tienen cargas distintas y deben escalar por separado, y porque un ejecutable por proceso deja explícito qué corre en cada uno.

- **API sin estado**: no guarda nada en memoria entre solicitudes; el estado vive en la base de datos, en Redis y en el almacenamiento de PDFs. Cualquier réplica puede atender cualquier solicitud.
- **Worker**: consume la cola y firma documentos. Corre con N réplicas.
- **Dispatcher**: publica trabajos en la cola, envía avisos y detecta vencimientos. Corre con una réplica y puede subir a dos por redundancia.
- **Cada trabajo es un componente independiente** dentro de su proceso, para que moverlo a otro sea un cambio acotado.
- **Sin llamadas directas** entre procesos: se comunican solo a través de la cola y de la base de datos. El worker y el dispatcher no exponen endpoints.
- **Migraciones en un proceso de un solo uso**: aplica el esquema y termina; los demás procesos arrancan después.
- **Una solución con tres ejecutables** y una biblioteca con el código que comparten. Su organización interna se define en otra ADR.

## Consecuencias

- Un pico de documentos se acumula en la cola, no en la API, y se absorbe agregando réplicas del worker sin multiplicar los trabajos livianos.
- Si cae el worker, los avisos y los vencimientos siguen funcionando. Si cae el dispatcher, se sigue firmando lo que ya está en la cola, pero no se publican trabajos nuevos ni se envían avisos hasta que vuelve.
- La API puede tener varias réplicas, pero necesita un balanceador delante que el `docker-compose` de la prueba no incluye: ahí corre una sola.
- Con varias réplicas, ningún trabajo puede aplicarse dos veces, ni siquiera los periódicos como los vencimientos. Se resuelve en las ADRs de la cola y de los flujos.
- La API y el worker leen y escriben los mismos PDFs, así que el almacenamiento debe ser compartido entre procesos.
- Hay tres imágenes que construir; un mismo Dockerfile con un destino por ejecutable evita repetir la configuración.
- Un cambio en el código compartido obliga a desplegar todos los procesos.

## Cómo se verifica

- `docker-compose.yml` define los servicios `migrations`, `api`, `worker` y `dispatcher`; los tres últimos arrancan solo si `migrations` terminó con éxito.
- Con el worker detenido, la API sigue recibiendo documentos; quedan en la cola y se firman cuando vuelve.
- `docker compose up --scale worker=3` firma con tres réplicas sin firmar dos veces el mismo documento.

## Cuándo revisarla

- Si uno de los trabajos del dispatcher necesita escalar distinto de los otros (por ejemplo, los avisos se acumulan mientras la publicación está al día): moverlo a su propio proceso.
