# 0018. Procesar un mensaje de la cola mientras su trabajo no esté completado

- Fecha: 2026-12-05
- Requisitos: "1. Recepción de documentos" y "2. Firma"

## Contexto

La [ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md) procesa un mensaje "solo si su trabajo sigue enviado y con el mismo intento". El dispatcher publica el trabajo en Redis y lo marca como enviado en una transacción que confirma después de publicar ([ADR 0006](0006-usar-redis-8-6-con-aof-en-cada-escritura.md)). Hay dos casos en que el worker lee el mensaje con el trabajo todavía en `PENDING`:

- Lo lee antes de que el dispatcher confirme.
- La transacción del dispatcher se deshace después de publicar. Al publicar de nuevo, Redis descarta el mensaje como repetido (`IDMP`), así que el primero es el único.

Con la regla de la ADR 0005, el worker omite y confirma ese mensaje. En el segundo caso, el documento queda detenido en `RECEIVED`.

## Opciones consideradas

1. **Omitir el mensaje sin confirmarlo**, para reclamarlo más tarde.
   - En contra: demora 60 s el primer caso; en el segundo, el trabajo sigue en `PENDING` en cada entrega y, tras 3, el documento pasa a `FAILED` sin que nada haya fallado.
2. **Marcar el trabajo como enviado antes de publicarlo**, en otra transacción.
   - En contra: si la publicación falla, queda marcado como enviado un trabajo que no está en Redis, lo que la ADR 0006 evita.
3. **Procesar el mensaje si su trabajo no está completado y tiene el mismo intento**, en `PENDING` o `SENT`.
   - A favor: los dos casos se procesan de inmediato, sin cambiar el dispatcher.
   - En contra: un trabajo en `PENDING` puede estar procesándose.

## Decisión

Procesar el mensaje si su trabajo no está completado y tiene el mismo intento (opción 3). Esto reemplaza la condición de "Consumo" de la ADR 0005; el resto se mantiene. Al marcar el trabajo completado, el worker espera el bloqueo del dispatcher sobre la fila, así que lo que queda al final es `COMPLETED`.

## Consecuencias

- Ningún documento queda detenido porque el worker leyó su mensaje antes de que el dispatcher confirmara.
- `PENDING` en la outbox ya no asegura que ningún worker procese el trabajo. Lo que evita aplicarlo dos veces sigue siendo el estado del documento y la columna `Version` ([ADR 0010](0010-aplicar-las-transiciones-en-el-agregado-documento.md)), como con cualquier mensaje repetido.

## Cómo se verifica

- Prueba de integración: con el dispatcher detenido entre publicar y confirmar, el worker procesa el mensaje, espera el bloqueo y el trabajo termina en `COMPLETED`.
- Un mensaje repetido o de un intento ya reprogramado se sigue omitiendo.

## Cuándo revisarla

- Si el dispatcher deja de publicar y marcar en la misma transacción, o la outbox deja de bloquear la fila al publicar.
