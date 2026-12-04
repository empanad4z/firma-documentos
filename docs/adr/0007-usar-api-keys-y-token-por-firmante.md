# 0007. Usar API keys para clientes y soporte, y un token por firmante

- Fecha: 2026-12-04
- Requisitos: "3. Flujos y firmantes", "5. Gestión de documentos" y "6. Varios clientes"

## Contexto

Tres actores llaman a la API ([estados](../estados.md#actores)): los clientes, que son sistemas (ERP o sistemas propios); soporte, que son personas del equipo de la plataforma; y los firmantes, personas identificadas por RUT, nombre y correo. Un cliente nunca puede ver ni modificar documentos de otro, y el historial debe decir quién hizo cada cosa. Para la prueba, la acción del firmante puede ser un endpoint, sin interfaz gráfica ni envío real de correos.

Todo se levanta con un solo comando, sin servicios pagados, y quien revisa debe poder usar la API solo con el README.

## Opciones consideradas

**Clientes y soporte**

1. **API key por cliente y por persona de soporte**, enviada en un header.
   - A favor: simple entre sistemas; sin componentes nuevos; quien prueba la usa directamente.
   - En contra: es un secreto que no vence solo; [OWASP](https://cheatsheetseries.owasp.org/cheatsheets/REST_Security_Cheat_Sheet.html) advierte no depender solo de API keys para recursos sensibles.
2. **OAuth 2.0 client credentials** con un proveedor de identidad en el compose (Keycloak).
   - A favor: tokens de corta duración; SSO y MFA para soporte.
   - En contra: un contenedor y una configuración más; quien prueba debe pedir un token antes de llamar a la API; no cambia cómo se aíslan los datos, porque el cliente saldría igual de un claim.
3. **OAuth emitido por la propia API** (OpenIddict).
   - A favor: sin contenedor nuevo.
   - En contra: la API pasa a ser también servidor de autorización, con más código y más superficie de seguridad propia.

**Firmantes**

1. **El cliente firma en nombre del firmante** con su API key.
   - En contra: el historial no puede mostrar que firmó el firmante.
2. **RUT en el cuerpo, sin autenticar.**
   - En contra: cualquiera puede firmar por cualquiera.
3. **Token aleatorio por firmante.**
   - A favor: identifica al firmante sin cuentas ni contraseñas y solo sirve para su firma.
   - En contra: hay que hacérselo llegar.

## Decisión

Usar API keys para clientes y soporte (opción 1) y un token por firmante (opción 3). Los clientes son sistemas, no personas: no hay inicio de sesión que justifique un proveedor de identidad, y uno no mejoraría el aislamiento.

**API keys**

- Prefijo `fdk_` más 32 bytes de `RandomNumberGenerator`. El prefijo permite que los escáneres de secretos detecten una clave filtrada, como hace [GitHub con sus tokens](https://github.blog/engineering/platform-security/behind-githubs-new-authentication-token-formats/).
- Se guarda solo su SHA-256, con índice único, y sus primeros caracteres para identificarla. Un hash rápido basta para una clave aleatoria de 256 bits; los lentos (bcrypt, Argon2) son para contraseñas y sumarían latencia a cada solicitud.
- Cada cliente o persona de soporte puede tener varias claves, cada una con fecha de revocación, para rotarlas sin cortar el servicio.
- Viaja en el header `X-Api-Key`, nunca en la URL, porque las URLs quedan en los logs ([OWASP](https://cheatsheetseries.owasp.org/cheatsheets/REST_Security_Cheat_Sheet.html)).
- Soporte tiene una clave por persona, con rol `support`, para que el historial diga quién actuó y se pueda revocar a una sola persona.
- Un `AuthenticationHandler` propio valida la clave y entrega el actor (tipo e ID) como `ClaimsPrincipal`. El resto del sistema solo lee ese actor, así que pasar a OAuth cambia el handler y no los endpoints.
- Sin clave, o con una inválida o revocada: 401. Con una clave válida sin el rol que pide la ruta: 403.

**Token del firmante**

- Se genera al recibir el documento y al reemplazar un firmante, con el mismo formato y prefijo `fds_`, y se guarda como SHA-256. Viaja en el header `X-Signer-Token`.
- Sirve para firmar, rechazar y descargar el PDF por firmar. No vence por sí mismo: solo sirve mientras el firmante está en `PENDING` y antes de la fecha de vencimiento ([estados](../estados.md#cuándo-puede-actuar)). Al reemplazarlo, el firmante pasa a `REPLACED` y su token deja de servir.
- Como solo se guarda el hash, se entrega al generarse, por dos vías:
  - **En la respuesta al cliente**, que lo hace llegar al firmante, como en la [firma integrada de DocuSign](https://www.docusign.com/blog/developers/deep-dive-the-embedded-signing-recipient-view).
  - **En un buzón simulado**: una tabla de correos enviados, escrita en la misma transacción, que se lee con un endpoint de demo desactivado por defecto. No lleva autenticación porque representa la casilla del firmante, que está fuera de la plataforma. Los tokens no se escriben en los logs ([OWASP](https://cheatsheetseries.owasp.org/cheatsheets/Logging_Cheat_Sheet.html)).

**Carga inicial.** No hay endpoints para crear clientes ni claves. Una carga inicial idempotente, activable con una variable de entorno, crea dos clientes y dos personas de soporte con claves de demo tomadas de variables de entorno.

## Consecuencias

- Quien revisa usa la API con las claves de demo del README, sin pasos previos.
- Una clave filtrada da acceso a los documentos de su cliente hasta que se revoca. Se mitiga guardando solo el hash, con el prefijo detectable y con revocación y rotación.
- Las claves viajan en cada solicitud, así que en producción exigen HTTPS, terminado en el balanceador. En el compose, la API se expone por HTTP en la máquina local.
- Identificar al firmante queda a cargo del cliente: quien recibe el token puede firmar. Mientras el cliente reciba el token, el buzón no agrega seguridad; muestra el flujo por correo.
- En un flujo en orden, la invitación llega al recibir el documento y no en el turno del firmante; el token recién sirve cuando pasa a `PENDING`.
- El endpoint del buzón expone los tokens de todos los firmantes: nunca se activa fuera de la demo.
- Cada solicitud autenticada identifica a un actor (cliente, persona de soporte o firmante), que el historial registra como "quién lo hizo".
- Validar una clave es una consulta por índice en cada solicitud; sin caché, una revocación aplica de inmediato.

## Cómo se verifica

- Sin header, con una clave inventada o con una revocada, la API responde 401.
- Una clave de cliente en una ruta de soporte responde 403.
- La base guarda solo hashes: ninguna clave ni token de demo aparece en ella en claro, salvo en el buzón simulado.
- Un firmante que no está en `PENDING`, o que intenta actuar después de la fecha de vencimiento, no puede firmar ni rechazar con su token.
- Ejecutar la carga inicial dos veces deja dos clientes y dos personas de soporte.
- Ninguna clave ni token aparece en los logs.

## Cuándo revisarla

- Si un cliente exige credenciales de corta duración o la plataforma adopta un proveedor de identidad: OAuth 2.0 client credentials, cambiando solo el handler.
- Si soporte crece o hay requisitos de auditoría sobre sus accesos: SSO con MFA para las personas.
- Si la plataforma, y no el cliente, debe identificar al firmante: enviar la invitación por correo en su turno, a través de la outbox, y que el cliente elija por firmante entre firma integrada y correo.
- Si validar la clave en cada solicitud pesa en la base: una caché corta, aceptando que una revocación tarde en aplicar.
