# 0016. Emitir el token del firmante a pedido del cliente, con vencimiento

- Fecha: 2026-12-05
- Requisitos: "3. Flujos y firmantes"

## Contexto

La [ADR 0007](0007-usar-api-keys-y-token-por-firmante.md) genera el token de cada firmante al recibir el documento y al reemplazar un firmante, lo entrega en esa respuesta y en un buzón simulado, y no le pone vencimiento. Eso trae tres problemas:

- **No se puede repetir la respuesta.** Con `Idempotency-Key` ([ADR 0015](0015-usar-idempotency-key-en-las-operaciones-que-crean.md)), un reintento recibe la misma respuesta que el envío original. Como del token solo se guarda el hash, esa respuesta no puede incluirlo, salvo que los tokens se guarden en claro.
- **La invitación llega antes de tiempo.** En un flujo en orden, todos los tokens se entregan al recibir el documento, aunque el firmante pueda firmar días después.
- **Un token filtrado sirve indefinidamente.** Sirve hasta que el firmante actúe, y como la fecha de vencimiento del documento es opcional, eso puede no ocurrir nunca.

## Opciones consideradas

**Cuándo se emite el token**

1. **Al recibir el documento y al reemplazar un firmante**, como dice la ADR 0007.
   - A favor: sin endpoint adicional.
   - En contra: los tres problemas anteriores.
2. **A pedido del cliente**, con un endpoint por firmante, como en la [firma integrada de DocuSign](https://www.docusign.com/blog/developers/deep-dive-the-embedded-signing-recipient-view), donde el cliente pide el enlace de firma cuando el firmante va a firmar.
   - A favor: la respuesta de la recepción no lleva secretos; el cliente pide el token cuando lo va a entregar; emitir uno nuevo sirve para renovarlo.
   - En contra: una llamada más por firmante.
3. **La plataforma envía la invitación por correo**, y el firmante no pasa por el cliente.
   - En contra: el enunciado no pide envío real de correos, y el cliente no podría integrar la firma en su sistema.

**Vencimiento**

1. **Sin vencimiento**, como dice la ADR 0007.
   - En contra: un token filtrado sirve indefinidamente.
2. **Un día después de emitirse, configurable.**
   - A favor: acota el daño de un token filtrado. Con la opción 2 de emisión, renovarlo es una sola llamada.
   - En contra: en un flujo en orden, un token emitido temprano puede vencer antes del turno del firmante.

## Decisión

Emitir el token a pedido del cliente (opción 2) y hacerlo vencer un día después (opción 2), porque así la respuesta de la recepción no lleva secretos y se puede repetir, y un token filtrado deja de servir pronto. Esto reemplaza lo que la ADR 0007 dice sobre cuándo se genera el token, cómo se entrega y su vencimiento. El resto se mantiene: el prefijo `fds_`, el header `X-Signer-Token`, el SHA-256 guardado en la base y que solo sirve mientras el firmante está en `PENDING` y antes de la fecha de vencimiento del documento.

- **Endpoint:** `POST /documents/{documentId}/signers/{signerId}/token`. Solo lo usa el cliente dueño del documento; para otro cliente, el documento no existe (404, [ADR 0008](0008-aislar-clientes-con-filtro-global-de-ef-core.md)).
- **Cuándo se permite:** el firmante debe estar en `WAITING` o `PENDING`, el documento en `RECEIVED` o `IN_PROGRESS` y no debe haber pasado la fecha de vencimiento del documento. Si no, responde 409. Se revisa también el estado del documento porque, cuando un documento termina, los firmantes que no actuaron conservan su estado ([estados](../estados.md#estados)).
- **Un token activo por firmante:** emitir uno nuevo reemplaza el hash guardado, y el anterior deja de servir de inmediato.
- **Vencimiento:** un día después de emitirse, configurable con `SignerTokens__Lifetime`. La respuesta incluye el token y su vencimiento. Un token vencido responde 401, con un detalle que dice que venció, para que el cliente sepa que debe emitir otro.
- **Renovación:** solo la hace el cliente. Si el firmante tiene un token vencido, el cliente le emite otro y se lo hace llegar, igual que el primero. Identificar al firmante sigue a cargo del cliente ([ADR 0007](0007-usar-api-keys-y-token-por-firmante.md)).
- **Buzón simulado:** al emitir el token se escribe la invitación en el buzón, en la misma transacción. El endpoint del buzón sigue siendo solo de demo y desactivado por defecto.
- **Historial:** emitir un token queda registrado como `SIGNER_TOKEN_ISSUED`, con el cliente como actor. No genera aviso al cliente, porque fue él quien lo pidió.
- **Recibir y reemplazar** ya no devuelven tokens. Un firmante reemplazado queda en `REPLACED`, así que no puede firmar con su token anterior (409) y no se le puede emitir uno nuevo.

## Consecuencias

- La respuesta de la recepción no lleva secretos, así que `Idempotency-Key` la puede repetir tal como se guardó.
- El cliente decide cuándo entregar cada token. En un flujo en orden, puede esperar el turno de cada firmante.
- El cliente hace una llamada más por firmante.
- Un token filtrado sirve como mucho un día, y emitir otro lo anula antes.
- En un flujo en orden, un token emitido temprano puede vencer antes del turno del firmante; el cliente emite otro.
- El buzón sigue mostrando los tokens en claro: solo se activa en la demo.

## Cómo se verifica

- Emitir un token devuelve un valor con prefijo `fds_` y su vencimiento, y la base guarda solo su hash.
- Al emitir un segundo token, el primero deja de servir.
- Con un reloj de prueba, un token responde 401 después de un día.
- Emitir un token para un firmante en `SIGNED` o `REPLACED`, o de un documento cancelado, responde 409. Con la clave de otro cliente, 404.
- Tras emitir un token, el buzón muestra la invitación y el historial muestra `SIGNER_TOKEN_ISSUED`.

## Cuándo revisarla

- Si el firmante debe poder renovar su token sin el cliente: un endpoint donde, con el token vencido, pida uno nuevo que llegue solo a su correo y nunca en la respuesta.
- Si la plataforma, y no el cliente, debe identificar al firmante: enviar la invitación por correo en su turno, como dice la ADR 0007.
- Si un día no se ajusta a cómo los clientes entregan los tokens: cambiar `SignerTokens__Lifetime`.
