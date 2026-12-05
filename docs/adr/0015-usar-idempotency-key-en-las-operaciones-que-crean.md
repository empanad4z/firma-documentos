# 0015. Usar el header Idempotency-Key en las operaciones que crean

- Fecha: 2026-12-05
- Requisitos: "1. Recepción de documentos"

## Contexto

Los clientes envían documentos desde sus sistemas, a veces cientos en pocos minutos. Si la conexión se corta o el cliente deja de esperar antes de recibir la respuesta, no sabe si el documento se creó, y lo reenvía. Sin protección, ese reintento crea un documento duplicado y cada firmante recibe dos invitaciones.

Cancelar, firmar y rechazar ya están protegidas: si se repiten, el agregado responde 409 ([ADR 0010](0010-aplicar-las-transiciones-en-el-agregado-documento.md)). Las operaciones que crean, en cambio, crean algo nuevo en cada envío. Hoy es solo la recepción de documentos; más adelante serán también los lotes y las plantillas. El contenido no basta para detectar un reintento, porque un cliente puede enviar a propósito el mismo PDF con los mismos firmantes dos veces.

## Opciones consideradas

1. **Detectar duplicados por contenido**: el mismo PDF y los mismos firmantes dentro de una ventana de tiempo.
   - A favor: el cliente no cambia nada.
   - En contra: no distingue un reintento de un envío repetido a propósito.
2. **Un identificador del cliente en el cuerpo** (por ejemplo, `externalId`), único por cliente.
   - A favor: sirve también para buscar el documento con el identificador del sistema del cliente.
   - En contra: es una convención propia; queda ocupado para siempre; mezcla los datos del documento con el control de reintentos.
3. **El header `Idempotency-Key`**, según el [borrador de la IETF](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/) (versión 09, del 2026-11-21, todavía no es RFC), como en [Stripe](https://docs.stripe.com/api/idempotent_requests).
   - A favor: un estándar en camino, conocido por quienes integran APIs; separa el control de reintentos de los datos; vence.
   - En contra: una tabla y una lógica propias, y el borrador todavía puede cambiar.

## Decisión

Usar el header `Idempotency-Key` (opción 3) en las operaciones que crean: hoy `POST /documents`, y los lotes y las plantillas cuando existan.

- **Opcional, pero muy recomendada** para todo cliente que reintente. Sin clave, cada envío crea un documento nuevo. Si fuera obligatoria, quien prueba con curl o Postman recibiría un 400 por olvidarla, y tampoco protegería de un cliente que genera una clave nueva en cada reintento. Un duplicado se ve y se puede cancelar. Stripe la acepta sin exigirla.
- **Un UUID por cliente.** Si la clave no es un UUID, responde 400. Dos clientes pueden usar la misma clave sin chocar.
- **Huella de la solicitud:** el SHA-256 del PDF y de los datos ya interpretados del JSON, no del cuerpo tal como llega. El separador del multipart cambia en cada envío, y así un reintento con otros espacios u otro orden de campos en el JSON cuenta como la misma solicitud.
- **Qué se guarda:** el cliente, la clave, la operación (`documents.receive`), la huella, el cuerpo de la respuesta y el vencimiento. Se guarda en la misma transacción que el documento: si fueran transacciones separadas, una caída entre ambas dejaría un documento sin clave, que el reintento duplicaría, o una clave sin documento. Solo se guardan respuestas exitosas, así que el estado es siempre 202 y el `Location` sale del id del documento.
- **Un 400 o un 500 no consumen la clave.** Una solicitud inválida no llega a guardar nada, y una falla deshace la transacción completa, así que reintentar con la misma clave es seguro. Stripe, en cambio, guarda y repite los 500.
- **La misma clave con la misma huella** responde lo mismo, sin crear nada: 202, el mismo cuerpo y el mismo `Location`. Es la respuesta del momento en que se creó el documento, con el estado `RECEIVED`; el estado actual se consulta en el `Location`.
- **La misma clave con otra huella u otra operación** responde 422. Repetir la respuesta anterior escondería el error: si un cliente reutiliza la clave del contrato A para enviar el contrato B, recibiría el id de A y creería que B quedó enviado.
- **Dos envíos simultáneos con la misma clave:** el segundo espera en el índice único (cliente, clave) a que termine el primero. Si el primero se guardó, el segundo deshace su transacción, borra el PDF que escribió y responde lo mismo que el primero, o 422 si la huella es distinta. Si el primero falló, el segundo crea el documento. El borrador sugiere responder 409 mientras el primero sigue en curso. Para eso habría que registrar la clave como "en curso" en una transacción aparte, y liberar las que queden en ese estado si el proceso muere. Se prefiere esperar: el cliente recibe la respuesta final y no hay un estado intermedio que mantener.
- **Retención de 24 horas.** El dispatcher borra periódicamente las claves vencidas. Hasta que las borra, siguen respondiendo, así que la garantía es de al menos 24 horas. Después, la misma clave crea un documento nuevo.

## Consecuencias

- Un cliente que reintenta con la misma clave nunca crea un duplicado, aunque reintente mientras el primer envío sigue en curso.
- Un cliente que no envía la clave no queda protegido: un reintento crea otro documento.
- Se agrega una tabla, que la limpieza mantiene acotada a las claves de las últimas 24 horas.
- La respuesta repetida no lleva secretos, porque el token del firmante se emite aparte ([ADR 0016](0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)).
- La idempotencia vive en cada caso de uso que crea, no en un middleware, porque la huella depende de los datos ya interpretados.
- En un envío simultáneo, el segundo escribe un PDF que después borra.

## Cómo se verifica

- Dos envíos con la misma clave y el mismo contenido responden lo mismo, y queda un solo documento.
- La misma clave con otro PDF responde 422.
- Una solicitud inválida (400) no consume la clave: una vez corregida, se acepta con la misma clave.
- Dos clientes que usan la misma clave crean un documento cada uno.
- Una clave que no es UUID responde 400.

## Cuándo revisarla

- Si el borrador se publica como RFC con reglas distintas, por ejemplo con el 409 obligatorio para envíos simultáneos.
- Si los clientes reintentan sin clave y los duplicados se vuelven un problema: hacerla obligatoria, con 400 si falta.
- Si los clientes reintentan después de más de 24 horas, por ejemplo con colas que reintentan al día siguiente: extender la retención.
