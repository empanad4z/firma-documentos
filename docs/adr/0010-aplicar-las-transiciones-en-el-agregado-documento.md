# 0010. Aplicar las transiciones de estado en el agregado Documento

- Fecha: 2026-12-04
- Requisitos: "3. Flujos y firmantes" y "5. Gestión de documentos"

## Contexto

Las reglas de [estados](../estados.md) combinan el estado del documento, el de cada uno de sus firmantes y la fecha de vencimiento: por ejemplo, cancelar solo se permite si queda algún firmante en `WAITING` o `PENDING`. Las transiciones se disparan desde la API, el worker y el dispatcher ([ADR 0002](0002-separar-api-worker-y-dispatcher.md)).

Cada cambio de estado debe dejar su registro en el historial (qué pasó, cuándo y quién lo hizo) y sus mensajes en la outbox, en la misma transacción ([ADR 0004](0004-usar-tabla-outbox-para-cola-y-avisos.md)). El documento y sus firmantes se guardan como una unidad, con un solo control de concurrencia.

## Opciones consideradas

**Dónde viven las reglas**

1. **Condicionales en cada caso de uso.**
   - En contra: las reglas quedan repartidas en unas 13 operaciones de tres procesos.
2. **Biblioteca de máquinas de estado** (por ejemplo, Stateless).
   - A favor: las transiciones se declaran en una tabla.
   - En contra: modela un solo estado; las condiciones sobre los firmantes y la fecha quedarían fuera de la máquina, como guardas; una dependencia más.
3. **Agregado con un método por operación.**
   - A favor: las reglas están en un solo lugar, que es la única vía para cambiar un estado; se prueban sin base de datos.
   - En contra: la tabla de transiciones queda escrita como código, no declarada.

**Cómo se registran el historial y la outbox**

1. **Explícitamente en cada caso de uso.**
   - En contra: basta olvidar una línea en una operación.
2. **Eventos del agregado, traducidos en un solo lugar.**
   - A favor: no hay forma de cambiar un estado sin dejar ambos.
   - En contra: una indirección; cada evento debe llevar el actor y la hora.

## Decisión

Aplicar las transiciones en el agregado `Document` (opción 3), que registra un evento por cada cambio (opción 2 del registro), porque así cada regla y su registro existen en un solo lugar y valen igual para los tres procesos.

- **Un método por operación** de [estados](../estados.md) (`Cancel`, `Sign`, `ApplySignature`, `Reject`, `ReplaceSigner`, `Expire`, `Retry`…), que revisa el estado y las condiciones antes de cambiar nada. Los estados solo cambian a través de esos métodos.
- **Entradas explícitas**: cada método recibe el actor y la hora. La hora sale de `TimeProvider` en el caso de uso, para probar vencimientos sin esperar.
- **Operación no permitida**: el método lanza una excepción de dominio con un código, y un solo manejador de la API la responde con 409.
- **Concurrencia**: una columna `Version` del documento se incrementa en cada cambio y se usa como token de concurrencia. No sirve `xmin`, porque no cambia cuando solo se modifica la fila de un firmante.
- **Historial y outbox**: cada método registra un evento (por ejemplo, `DocumentCancelled`, con actor y hora). Antes de confirmar, una sola pieza de Application traduce los eventos en registros del historial y mensajes de la outbox (avisos y trabajos), según la columna "¿Aviso?" de [estados](../estados.md#transiciones), en la misma transacción.

## Consecuencias

- Ningún cambio de estado queda sin historial ni aviso, venga de la API, del worker o del dispatcher.
- Cada fila de las tablas de transiciones y de casos límite tiene su prueba.
- El agregado se carga siempre con todos sus firmantes; son pocos por documento.
- Dos operaciones simultáneas sobre el mismo documento, incluidas dos firmas en paralelo en el mismo instante, confirman solo la primera; la otra responde 409, como define [estados](../estados.md#concurrencia).
- Una operación rechazada usa una excepción; el costo es irrelevante para la frecuencia esperada.

## Cómo se verifica

- Pruebas de dominio, sin base de datos, para cada transición y cada caso límite de [estados](../estados.md).
- Cada método que cambia un estado emite su evento, y ese evento produce su registro del historial.
- Dos contextos que guardan el mismo documento a la vez: uno se confirma y el otro responde 409.

## Cuándo revisarla

- Si el historial debe reconstruir el estado o una auditoría exige registros inmutables: event sourcing.
- Si un documento llega a tener cientos de firmantes: revisar los límites del agregado.
