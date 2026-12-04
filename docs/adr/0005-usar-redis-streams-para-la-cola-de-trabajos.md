# 0005. Usar Redis Streams con un grupo de consumidores para la cola de trabajos

- Fecha: 2026-12-04
- Requisitos: "Contexto y objetivo" (Stack), "1. Recepción de documentos" y "2. Firma"

## Contexto

El enunciado exige que el procesamiento ocurra después de responder, a través de una cola en Redis. El proveedor de firma tarda entre 1 y 10 segundos por operación y no siempre está disponible. Si en hora punta llega una firma por segundo, con 5,5 s de promedio hay unas 6 operaciones del proveedor en curso a la vez.

La outbox ([ADR 0004](0004-usar-tabla-outbox-para-cola-y-avisos.md)) registra cada trabajo y el dispatcher lo publica en la cola. El worker corre con varias réplicas que pueden caerse a mitad de un trabajo ([ADR 0002](0002-separar-api-worker-y-dispatcher.md)), y no se deben gastar operaciones del proveedor en trabajos repetidos.

## Opciones consideradas

1. **Pub/Sub**: Redis reparte cada mensaje entre los suscriptores conectados.
   - A favor: lo más simple.
   - En contra: no guarda mensajes; sin un worker conectado, se pierden.
2. **Listas**, moviendo cada trabajo a una lista de trabajos en proceso (`BLMOVE`).
   - A favor: simple.
   - En contra: no confirma ni cuenta entregas; recuperar lo de un worker caído se programa a mano.
3. **Biblioteca de trabajos sobre Redis** (por ejemplo, Hangfire).
   - A favor: reintentos y panel incluidos.
   - En contra: repite lo que ya hace la outbox y oculta el manejo de la cola.
4. **Redis Streams con un grupo de consumidores**.
   - A favor: cada mensaje va a un solo worker y queda pendiente, con dueño y contador de entregas, hasta que se confirma; lo de un worker caído se puede reclamar.
   - En contra: no programa entregas futuras; lo confirmado queda en el stream si no se borra.

## Decisión

Usar Redis Streams (opción 4), con el stream `signing:jobs` y el grupo `workers`, porque es la única opción que confirma, cuenta entregas y recupera el trabajo de un worker caído sin código propio. La durabilidad y la versión de Redis se deciden en la [ADR 0006](0006-usar-redis-8-6-con-aof-en-cada-escritura.md).

**Trabajos.** `document.prepare`, por cada documento recibido, valida el PDF y abre el flujo sin llamar al proveedor. `signature.apply`, cuando un firmante firma, llama al proveedor, guarda la nueva versión del PDF y avanza el flujo. Rechazar, cancelar, reemplazar y vencer no pasan por la cola. El mensaje lleva solo identificadores (tipo, versión del formato, `jobId` de la outbox, intento, documento, firmante, cliente y `traceId`); el worker lee el estado actual en PostgreSQL.

**Consumo.**

- Cada réplica es un consumidor con el nombre de su contenedor, procesa hasta 4 trabajos a la vez y consulta la cola a intervalos cortos, porque StackExchange.Redis no permite lecturas bloqueantes.
- Procesa un mensaje solo si su trabajo sigue enviado y con el mismo intento. Guarda el resultado y marca el trabajo completado en una transacción, y luego confirma y borra el mensaje con `XACKDEL` (modo `ACKED`).
- Dos firmas del mismo documento se resuelven con concurrencia optimista: si otra guardó antes una versión del PDF, el worker repite la suya sobre la nueva.
- Si PostgreSQL no responde, deja de leer y de reclamar, para no gastar el contador de entregas.

**Fallas.**

- **Worker caído**: otro reclama sus mensajes tras 60 s sin actividad. La llamada al proveedor tiene un límite de 20 s, para que un worker lento no pierda su mensaje.
- **Falla transitoria del proveedor**: el worker confirma el mensaje y reprograma el trabajo en la outbox, porque Streams no programa entregas. Son 5 intentos, con esperas de 30 s, 1, 2 y 4 min más una variación aleatoria; después, Error y aviso al cliente.
- **Falla permanente** (PDF ilegible, flujo cancelado): Error sin reintentar.
- **Mensaje que bota al worker**: con más de 3 entregas no se procesa; el documento pasa a Error, con historial y aviso, y soporte puede reintentarlo.

**Duplicados al publicar.** El dispatcher publica con `XADD … IDMP outbox-relay <jobId>:<intento>`: si cae entre publicar y marcar la fila, Redis descarta la segunda publicación. La ventana se amplía a 1 hora y 10.000 identificadores, y solo se configura si cambió, porque configurarla la vacía.

## Consecuencias

- La entrega es "al menos una vez": si un worker cae durante o después de la llamada al proveedor, la operación se repite.
- Se acepta que, si dos firmas del mismo documento se aplican a la vez, se repita una operación del proveedor, algo probable en pruebas que firman a dos firmantes seguidos. Reservar el documento antes de llamar al proveedor lo evitaría, pero agrega un mecanismo para un caso poco frecuente.
- Dos réplicas del worker dan 8 firmas simultáneas, sobre las 6 de la hora punta; `XLEN signing:jobs` mide la cola.
- Un worker caído demora 60 s en liberar sus mensajes, y al apagarse necesita 30 s de `stop_grace_period` para terminar lo que tiene en curso.
- Una caída del proveedor de más de 7,5 minutos agota los intentos de los documentos afectados.

## Cómo se verifica

- Con `docker compose up --scale worker=3`, cada documento de un lote de 100 se firma una sola vez.
- Al matar un worker a mitad de una firma, otro la termina.
- Con el proveedor simulado fallando el 30 % de las veces, todo termina firmado; al 100 %, en Error tras 5 intentos.
- Con PostgreSQL detenido 5 minutos, ningún documento termina en Error.
- Publicar dos veces el mismo trabajo deja una sola entrada en el stream.

## Cuándo revisarla

- Si un cliente con lotes grandes atrasa a los demás: un stream por cliente o prioridades.
- Si las caídas largas del proveedor son frecuentes: un circuit breaker que pause el consumo.
- Si las firmas en paralelo de un mismo documento son frecuentes o el proveedor cobra por operación: reservar el documento antes de llamarlo.
