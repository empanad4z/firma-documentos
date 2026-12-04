# 0004. Usar una tabla outbox en PostgreSQL para encolar trabajos y avisos

- Fecha: 2026-12-04
- Requisitos: "1. Recepción de documentos" y "4. Avisos al cliente"

## Contexto

Cada cambio de estado de un documento provoca trabajo posterior: al recibirlo hay que encolar su firma en Redis, y cada cambio de estado debe avisarse en la URL del cliente. Guardar en PostgreSQL y escribir en Redis son dos escrituras sin una transacción común: si el proceso cae entre ambas, queda un documento que nunca se firma o un trabajo sobre un documento que no existe.

PostgreSQL es la fuente de verdad ([ADR 0003](0003-usar-postgresql-con-ef-core.md)) y el worker y el dispatcher son procesos separados que pueden correr con varias réplicas ([ADR 0002](0002-separar-api-worker-y-dispatcher.md)). La URL del cliente puede fallar, así que los avisos necesitan reintentos con espera.

## Opciones consideradas

1. **Escribir en PostgreSQL y luego en Redis desde la API.**
   - A favor: simple y sin demora.
   - En contra: una caída entre ambas escrituras pierde el trabajo; la API no puede recibir documentos si Redis no está disponible.
2. **Escritura doble más un proceso que reencola lo atascado.**
   - A favor: corrige las pérdidas sin tablas nuevas.
   - En contra: la corrección llega tarde y depende de definir con tiempos qué está "atascado"; el mismo trabajo tiene dos caminos de entrada.
3. **Tabla outbox** (patrón *transactional outbox*): el cambio de estado y los mensajes que provoca se guardan en la misma transacción, y otro proceso los procesa después.
   - A favor: se guardan ambos o ninguno; la API no depende de Redis; un solo mecanismo para trabajos y avisos.
   - En contra: un mensaje puede procesarse más de una vez; hay una demora de sondeo; la tabla hay que limpiarla.

## Decisión

Usar una tabla outbox en PostgreSQL (opción 3), porque es la única opción en la que un cambio de estado y su trabajo posterior no pueden separarse. Cada operación que cambia el estado (recibir, firmar, rechazar, cancelar, vencer) guarda en la misma transacción los mensajes que provoca:

- **Trabajos de firma**: el dispatcher los publica en la cola de Redis y los marca como enviados; el worker los consume y firma. La tabla outbox no reemplaza a la cola: garantiza que cada trabajo quede registrado, y repartirlo entre las réplicas del worker sigue siendo tarea de la cola.
- **Avisos al cliente**: el dispatcher los lee directamente de PostgreSQL y los envía, sin pasar por Redis. El enunciado exige Redis para el procesamiento, no para los avisos, y los reintentos con espera son más simples en una fila (intentos y próximo intento) que en Redis Streams, que no permite programar entregas.
- Si el dispatcher corre con más de una réplica, cada una toma filas distintas (`FOR UPDATE SKIP LOCKED`).
- Antes de enviar un aviso, el dispatcher lo reserva por un tiempo y confirma la transacción, para no mantener filas bloqueadas mientras espera la respuesta de la URL del cliente. Si la reserva vence sin que la entrega quede registrada, el aviso vuelve a estar disponible.
- Quien procesa un mensaje revisa antes el estado del documento y omite lo que ya está hecho.

## Consecuencias

- Un documento aceptado siempre termina con su trabajo en la cola, aunque Redis o un proceso fallen en medio.
- La API recibe documentos aunque Redis esté caído; los trabajos se publican cuando vuelve.
- Si cae el worker, los trabajos se acumulan en la cola; si cae el dispatcher, esperan en PostgreSQL hasta que vuelve.
- La entrega es "al menos una vez": si el dispatcher cae después de publicar y antes de marcar, el mensaje se repite. Por eso el procesamiento debe tolerar duplicados y cada aviso lleva un identificador para que el cliente los descarte.
- Entre la confirmación y la publicación hay una demora de hasta un intervalo de sondeo (alrededor de un segundo).
- Los mensajes procesados se eliminan periódicamente para que la tabla no crezca sin límite.
- Lo que se pierda dentro de Redis después de publicado se trata en la ADR de la cola.

## Cómo se verifica

- Una prueba de integración comprueba que si la transacción de recepción falla no queda ni el documento ni su mensaje, y si se confirma quedan ambos.
- Con `docker compose stop redis`, la API sigue aceptando documentos; al levantar Redis se publican y se firman.
- Procesar dos veces el mismo mensaje no firma dos veces ni cambia el resultado.
- Con `docker compose up --scale dispatcher=2`, ningún mensaje se publica ni se avisa en paralelo desde las dos réplicas.

## Cuándo revisarla

- Si la demora o la carga del sondeo se vuelven relevantes: despertar al dispatcher con `LISTEN/NOTIFY` de PostgreSQL en vez de consultar a intervalos.
- Si los avisos necesitan otros consumidores además del cliente (por ejemplo, auditoría externa): publicarlos también en Redis.
