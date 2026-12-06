# 0020. Avisar al cliente con webhooks firmados según Standard Webhooks

- Fecha: 2026-12-05
- Requisitos: "4. Avisos al cliente" y "3. Flujos y firmantes"

## Contexto

El enunciado pide que cada cliente registre una URL propia y que el sistema le avise ahí cuando uno de sus documentos cambia de estado. La [ADR 0004](0004-usar-tabla-outbox-para-cola-y-avisos.md) ya decide cómo se guardan los avisos: cada cambio deja su aviso en la tabla outbox, en la misma transacción, y otro proceso lo lee de PostgreSQL, lo reserva por un tiempo antes de enviarlo y lo reintenta con espera. La entrega es "al menos una vez". Falta decidir:

- **Cómo registra el cliente su URL.**
- **Cómo sabe el cliente que un aviso viene de la plataforma.** Su URL es pública: quien la conozca puede enviarle un aviso falso, por ejemplo uno que dé por firmado un contrato.
- **Qué lleva el aviso, en qué orden llega y cuánto se reintenta** si la URL del cliente falla.
- **Si se avisan también los cambios del firmante**, que [estados](../estados.md) deja pendiente. En un flujo en orden, el cliente emite el token de cada firmante cuando le toca ([ADR 0016](0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)), pero entre una firma y la siguiente el documento sigue en `IN_PROGRESS`: sin un aviso, el cliente solo se entera de que le toca al siguiente consultando el documento.

Qué proceso envía los avisos se decide en la [ADR 0021](0021-enviar-los-avisos-desde-un-proceso-propio.md), y a qué destinos puede conectarse, en la [ADR 0022](0022-rechazar-los-destinos-en-redes-internas.md).

## Opciones consideradas

**Autenticación del aviso**

1. **Sin firma**: el cliente confía en que su URL no se conoce.
   - A favor: nada que implementar.
   - En contra: la URL queda en logs y configuraciones, y quien la conoce falsifica avisos.
2. **Una firma HMAC con un formato propio.**
   - A favor: simple de implementar.
   - En contra: cada cliente programa la verificación a mano, y es fácil olvidar el rechazo de un aviso capturado y repetido.
3. **[Standard Webhooks](https://github.com/standard-webhooks/standard-webhooks/blob/main/spec/standard-webhooks.md)**: HMAC-SHA256 sobre el id del aviso, la hora del envío y el cuerpo, con un secreto por cliente.
   - A favor: especificación publicada, con bibliotecas de verificación en C#, Python, JavaScript, Java, Go y otros lenguajes. La hora va firmada, así que el cliente rechaza un aviso repetido más tarde, y el header admite varias firmas para cambiar el secreto sin cortes. La usan, entre otros, GitLab, Twilio y Svix.
   - En contra: la plataforma guarda el secreto en claro, porque lo necesita para firmar.

**Contenido y orden**

1. **El documento completo en cada aviso.**
   - A favor: el cliente no necesita consultar.
   - En contra: los RUT y correos de los firmantes viajan a una URL externa, y un aviso que llega tarde por los reintentos trae datos viejos.
2. **Un aviso breve**: el documento, su estado anterior y el nuevo, y su versión. El cliente consulta el detalle si lo necesita.
   - A favor: sin datos personales. La versión del documento ([ADR 0010](0010-aplicar-las-transiciones-en-el-agregado-documento.md)) ordena los avisos sin que la plataforma tenga que entregarlos en orden.
   - En contra: una consulta más cuando el cliente quiere el detalle.

## Decisión

Usar Standard Webhooks (opción 3) con un aviso breve (opción 2), porque así el cliente verifica cada aviso con una biblioteca existente y ningún dato personal sale de la plataforma.

- **Registro:** `PUT /webhook` con `{"url": "…"}` registra o cambia la URL del cliente, una por cliente. `GET /webhook` la muestra y `DELETE /webhook` deja de avisar. La URL debe ser absoluta, `http` o `https`, sin usuario ni contraseña y sin fragmento, de hasta 2.000 caracteres; si no, 400. El cliente sale de la clave, como en todas las rutas ([ADR 0008](0008-aislar-clientes-con-filtro-global-de-ef-core.md)).
- **Secreto:** al registrar la primera URL se genera `whsec_` más 32 bytes aleatorios en base64, y se mantiene si la URL cambia. `PUT` y `GET` lo devuelven. `DELETE` lo borra junto con la URL, así que una URL registrada después recibe uno nuevo. Se guarda en claro, porque firmar lo necesita, y nunca aparece en los logs.
- **Qué se avisa:** `document.status_changed` en cada cambio de estado con aviso en [estados](../estados.md#transiciones), es decir, todos menos recibir, y `signature.applied` cuando se aplica una firma. Emitir un token, actualizar, eliminar y reemplazar un firmante no avisan: no cambian el estado y los pide el mismo cliente.
- **Formato:** headers `webhook-id` (el id del aviso, igual en cada reintento), `webhook-timestamp` (segundos Unix del intento) y `webhook-signature` (`v1,` y la firma en base64). El cuerpo es `{"type", "timestamp", "data"}`. En `document.status_changed`, `data` lleva `documentId`, `version`, `previousStatus`, `status` y `failureReason`; en `signature.applied`, `documentId`, `version` y `signerId`.
- **Orden:** no se garantiza. Cada aviso lleva la versión en que deja al documento, y `GET /documents/{id}` también la muestra: el cliente descarta un aviso con una versión menor a la que ya conoce. Entregar en orden obligaría a retener los avisos siguientes de un documento mientras uno se reintenta, durante horas.
- **Entrega:** un aviso se entrega con una respuesta 2xx en 15 s, contados desde que se resuelve el nombre hasta que llegan los headers de la respuesta; el cuerpo no se lee. Cualquier otra respuesta, incluida una redirección, y un error de red son fallas. Se envía a la URL registrada al momento del envío; si el cliente no tiene una, el aviso se descarta.
- **Reintentos:** 8 intentos: inmediato y después de 5 s, 5 min, 30 min, 2 h, 5 h, 10 h y 10 h, cada espera con hasta un 20 % más al azar, como los reintentos del proveedor de firma, para que los avisos que una misma caída del cliente hizo fallar no se reintenten todos a la vez. Son unas 27 horas: la especificación recomienda varios días, pero un día alcanza para una caída del sistema del cliente y acota lo que retiene la outbox. Después, el aviso queda fallido y el cliente se pone al día con el listado ([ADR 0019](0019-paginar-los-listados-por-cursor.md)).

## Consecuencias

- El cliente verifica cada aviso con una biblioteca de Standard Webhooks y rechaza uno falso o repetido.
- La entrega es al menos una vez: el cliente puede recibir un aviso repetido, con el mismo `webhook-id`, y debe descartarlo.
- Los avisos pueden llegar fuera de orden; el cliente compara la versión.
- Ningún dato personal viaja en el aviso, así que una URL `http` expone solo identificadores y estados.
- El secreto está en claro en la base: quien la lea puede firmar avisos. Cifrarlo queda pendiente.
- Un aviso que agota sus reintentos no se vuelve a enviar; el cliente recupera el estado con el listado.

## Cómo se verifica

- Pruebas de integración: el aviso se guarda en la misma transacción que el cambio y solo en los cambios que avisan; llega con los tres headers y una firma que la prueba calcula por su cuenta; una respuesta 500, una redirección o un límite de tiempo se reintentan según el calendario, y tras el octavo intento el aviso queda fallido.
- El end-to-end registra la URL de un receptor de avisos, firma un documento y verifica la firma de cada aviso con una implementación independiente (CryptoJS, en Postman).

## Cuándo revisarla

- Si hay que cambiar el secreto sin cortes: firmar con el nuevo y con el anterior durante un tiempo, como permite el header.
- Si una URL responde 410 o falla durante días: desactivarla y avisar al cliente por otro canal, como recomienda la especificación.
