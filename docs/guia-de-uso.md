# Guía de uso

Recorrido completo de la API, con un ejemplo de cada operación. Para levantar el sistema, ver el [README](../README.md#cómo-levantar).

Los ejemplos usan la clave de Empresa Demo A, y los de soporte, la de Soporte Demo 1 (las [claves de demo](../README.md#claves-de-demo) están en el README). `GET /me` responde a quién pertenece una clave o un token. La colección [`postman/`](../postman) tiene las mismas solicitudes, listas para importar en Postman.

## Con Swagger UI

En [`http://localhost:8080/swagger`](http://localhost:8080/swagger) está cada operación, agrupada por recurso, con sus parámetros, sus respuestas y un ejemplo de cada cuerpo. Con **Authorize** se ingresa una clave de demo en `ApiKey` (cliente o soporte) y, para las rutas `/signer`, el token del firmante en `SignerToken`, que devuelve `POST /documents/{documentId}/signers/{signerId}/token` y la demo también muestra en `GET /demo/mailbox`; cada operación envía solo el header que le corresponde. `POST /documents` y `POST /batches` traen los datos de ejemplo y piden el PDF, por ejemplo [`postman/fixtures/valid.pdf`](../postman/fixtures/valid.pdf). El documento OpenAPI está en `http://localhost:8080/openapi/v1.json`, para generar un cliente o importarlo en otra herramienta.

## 1. Registrar la URL de avisos

Sirve para enterarse de los cambios sin consultar. Una por cliente: absoluta, `http` o `https`, sin usuario ni fragmento y de hasta 2.000 caracteres. La respuesta trae el secreto con que se firman los avisos, que se mantiene si la URL cambia; `GET /webhook` muestra los dos y `DELETE /webhook` deja de avisar y borra el secreto ([ADR 0020](adr/0020-avisar-al-cliente-con-webhooks-firmados.md)). En la demo, cualquier ruta `http://webhook-receiver:8080/<uuid>` del receptor responde `200` y muestra lo que recibe en `http://localhost:8081/s/<uuid>`.

```sh
SESSION=$(uuidgen)
curl -X PUT http://localhost:8080/webhook -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -H "Content-Type: application/json" -d "{\"url\": \"http://webhook-receiver:8080/$SESSION\"}"
# {"url":"http://webhook-receiver:8080/…","secret":"whsec_…","updatedAt":"…"}
echo "http://localhost:8081/s/$SESSION"
```

Se avisa cada cambio de estado de un documento, salvo recibirlo, con `document.status_changed`, cada firma aplicada, con `signature.applied` ([estados](estados.md#transiciones-1)), y el fin de cada lote, con `batch.finished` ([estados](estados.md#lote)). Cada aviso es un `POST` breve, sin datos personales; el resto se consulta en el documento o en el lote.

```json
{
  "type": "document.status_changed",
  "timestamp": "2026-12-05T18:30:12.345678Z",
  "data": {
    "documentId": "0193a5c4-…",
    "version": 7,
    "previousStatus": "IN_PROGRESS",
    "status": "COMPLETED",
    "failureReason": null
  }
}
```

En `signature.applied`, `data` lleva `documentId`, `version` y `signerId`; en `batch.finished`, `batchId`, `documentCount`, `statusCounts`, cuántos documentos del lote hay en cada estado al terminar, y `deletedCount`, cuántos eliminó el cliente, como en `GET /batches/{id}`. Los headers siguen [Standard Webhooks](https://github.com/standard-webhooks/standard-webhooks/blob/main/spec/standard-webhooks.md): `webhook-id` identifica el aviso y se repite en cada reintento, `webhook-timestamp` es la hora del intento en segundos Unix y `webhook-signature` es `v1,` más el HMAC-SHA256 en base64 de `{webhook-id}.{webhook-timestamp}.{cuerpo}`, con el secreto sin `whsec_` y decodificado de base64. Conviene verificarlo con una biblioteca de Standard Webhooks, sobre el cuerpo tal como llegó, y responder `2xx` antes de 15 s. La entrega es al menos una vez y sin orden garantizado: se descarta un aviso con un `webhook-id` ya recibido o con una `version` menor a la conocida, que `GET /documents/{id}` también muestra.

Otra respuesta, una redirección, un error de red o más de 15 s cuentan como falla, y el aviso se reintenta después de 5 s, 5 min, 30 min, 2 h, 5 h, 10 h y 10 h, unas 27 horas en total; luego queda fallido, y el estado se recupera con el listado. Una URL que resuelve a una red interna (loopback, redes privadas o link-local, como `169.254.169.254`) no recibe avisos ([ADR 0022](adr/0022-rechazar-los-destinos-en-redes-internas.md)); la demo lo permite, porque el receptor está en la red del compose.

## 2. Recibir un documento

Un multipart con el PDF en `file` y sus datos en `document`, como JSON. La API responde `202` de inmediato, con el documento en `RECEIVED` y su dirección en `Location`; el worker lo prepara después.

```sh
curl -i http://localhost:8080/documents \
  -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -H "Idempotency-Key: $(uuidgen)" \
  -F "file=@contrato.pdf;type=application/pdf" \
  -F 'document={
        "title": "Contrato laboral",
        "description": "Contrato a plazo fijo",
        "documentType": "Contrato",
        "metadata": { "employeeId": "E-42" },
        "signingOrder": "SEQUENTIAL",
        "expiresAt": "2027-12-31T23:59:00-03:00",
        "signers": [
          { "rut": "11.111.111-1", "name": "Ana Pérez", "email": "ana@example.com", "position": 1 },
          { "rut": "12.345.678-5", "name": "Recursos Humanos", "email": "rrhh@example.com", "position": 2 }
        ]
      }'
```

| Campo | Regla |
|---|---|
| `title` | Obligatorio, hasta 200 caracteres. |
| `description`, `documentType` | Opcionales, texto libre de hasta 2.000 y 100 caracteres. |
| `metadata` | Opcional, un objeto JSON de hasta 4 KB con los datos propios del cliente. |
| `signingOrder` | `SEQUENTIAL` (en orden) o `PARALLEL`. No se envía con `templateId`. |
| `expiresAt` | Opcional, fecha futura en ISO 8601 con zona horaria (`Z` o `-03:00`). |
| `signers` | De 1 a 10, con RUT válido y sin repetir (con o sin puntos), nombre y correo, que se guarda en minúsculas. En `SEQUENTIAL`, `position` es obligatoria y va de 1 a n; en `PARALLEL`, se indica en todos o en ninguno. `role` es opcional: una etiqueta de hasta 100 caracteres, como `Arrendatario`. |
| `templateId` | Opcional, una plantilla del cliente, que da el orden y los roles: no se envían `signingOrder` ni `position`, y `signers` lleva solo los roles que se completan, cada uno con su `role` ([paso 3](#3-guardar-una-plantilla-de-flujo-y-enviar-documentos-con-ella)). |

El PDF no puede estar vacío, pesa hasta 10 MB y debe empezar con `%PDF-`. Que se pueda leer lo revisa el worker: si no, el documento pasa a `FAILED` con `failureReason` `PDF_UNREADABLE` ([ADR 0014](adr/0014-usar-pdfpig-para-validar-pdfs-y-generar-la-copia-firmada.md)).

El header `Idempotency-Key` es opcional pero recomendado: un UUID por documento. Si la respuesta se pierde, repetir la solicitud con la misma clave devuelve el mismo documento en vez de crear otro ([ADR 0015](adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md)).

## 3. Guardar una plantilla de flujo y enviar documentos con ella

Una plantilla guarda el orden y los roles, en orden, y cada rol puede traer un firmante fijo. Al enviar un documento con `templateId`, el orden y las posiciones salen de la plantilla, y cada firmante enviado indica el `role` que ocupa, sin distinguir mayúsculas: un rol con firmante fijo se puede omitir o reemplazar, y uno sin firmante fijo hay que enviarlo ([ADR 0023](adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).

```sh
curl -X POST http://localhost:8080/templates -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -H "Idempotency-Key: $(uuidgen)" -H "Content-Type: application/json" -d '{
    "name": "Contrato laboral",
    "signingOrder": "SEQUENTIAL",
    "roles": [
      { "name": "Trabajador" },
      { "name": "RR. HH.", "signer": { "rut": "12.345.678-5", "name": "Ana Soto", "email": "rrhh@example.com" } },
      { "name": "Gerente", "signer": { "rut": "10.000.013-K", "name": "Luis Pérez", "email": "gerente@example.com" } }
    ]
  }'
# 201 {"id":"…","name":"Contrato laboral","signingOrder":"SEQUENTIAL","roles":[…],"createdAt":"…","updatedAt":"…"}

curl -i http://localhost:8080/documents -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -F "file=@contrato.pdf;type=application/pdf" \
  -F 'document={
        "title": "Contrato Juan Rojas",
        "templateId": "<templateId>",
        "expiresAt": "2027-12-31T23:59:00-03:00",
        "signers": [ { "role": "Trabajador", "rut": "11.111.111-1", "name": "Juan Rojas", "email": "juan@example.com" } ]
      }'
```

El documento queda con los tres firmantes en el orden de la plantilla, cada uno con su `role`, y con el `templateId` que usó. Con plantilla no se envían `signingOrder` ni `position`; un rol desconocido, repetido o que falta, o un RUT repetido, responden `400` con el campo, y una plantilla que no existe o es de otro cliente, `400` en `templateId`. Una plantilla tiene un nombre de hasta 200 caracteres y de 1 a 10 roles, cuyos nombres, de hasta 100 caracteres, no se repiten; un RUT no es el firmante fijo de dos roles. `GET /templates` las lista por cursor, como los documentos ([paso 10](#10-listar-los-documentos)), y `GET`, `PUT` (la reemplaza completa) y `DELETE /templates/{id}` leen, cambian y borran una. Cambiarla o borrarla no toca los documentos ya enviados, que guardan su propia copia.

## 4. Enviar un lote de documentos

Un multipart con los documentos en `batch`, como JSON `{"documents": […]}`, y una parte por PDF. Cada documento lleva los mismos campos que en el [paso 2](#2-recibir-un-documento), más `file`, el nombre de la parte con su PDF; dos documentos pueden nombrar la misma parte, y cada uno puede usar una plantilla. Hasta 100 documentos y 50 MB por solicitud ([ADR 0024](adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)).

```sh
curl -i http://localhost:8080/batches -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -H "Idempotency-Key: $(uuidgen)" \
  -F "rojas=@finiquito-rojas.pdf;type=application/pdf" \
  -F "soto=@finiquito-soto.pdf;type=application/pdf" \
  -F 'batch={
        "documents": [
          { "file": "rojas", "title": "Finiquito Juan Rojas", "signingOrder": "PARALLEL",
            "signers": [ { "rut": "11.111.111-1", "name": "Juan Rojas", "email": "juan@example.com" } ] },
          { "file": "soto", "title": "Finiquito Ana Soto", "signingOrder": "PARALLEL",
            "signers": [ { "rut": "12.345.678-0", "name": "Ana Soto", "email": "ana@example.com" } ] }
        ]
      };type=application/json'
# 202, Location: /batches/<id>
# {"id":"…","createdAt":"…","documents":[{"index":0,"id":"…","status":"RECEIVED","signers":[…]}],
#  "errors":{"documents[1].signers[0].rut":["'rut' must be a valid RUT, with its check digit, e.g. 12.345.678-5."]}}
```

En el ejemplo, el RUT de Ana Soto tiene mal el dígito verificador. Se crean los documentos válidos, cada uno con su `index` en el lote, y `errors` nombra los campos de los demás por su posición, como en un `400`: hay que revisarlo aunque la respuesta sea `202`. Los inválidos se corrigen y se envían en otro lote. Si ninguno es válido, responde `400` y no crea el lote; también si falta `batch`, si `documents` está vacío o tiene más de 100 documentos, o si la solicitud pasa de 50 MB. Con la misma `Idempotency-Key`, el mismo lote recibe la misma respuesta, con sus errores.

Cada documento del lote se consulta, firma, cancela y elimina como cualquier otro. El lote no se cancela: sus documentos sí, uno por uno. Su avance se calcula a partir de sus documentos: está en `IN_PROGRESS` hasta que todos están en un estado final o en `FAILED` sin reintento posible, y entonces pasa a `FINISHED`; el dispatcher lo revisa cada minuto y avisa con `batch.finished` ([ADR 0025](adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)).

```sh
curl http://localhost:8080/batches/<id> -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
# {"id":"…","status":"IN_PROGRESS","documentCount":1,"invalidCount":1,
#  "statusCounts":{"RECEIVED":0,"IN_PROGRESS":1,"COMPLETED":0,"REJECTED":0,"CANCELLED":0,"EXPIRED":0,"FAILED":0},"deletedCount":0,"createdAt":"…"}
curl "http://localhost:8080/documents?batchId=<id>" -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
```

`GET /batches` lista los lotes del cliente por cursor, como los documentos ([paso 10](#10-listar-los-documentos)), y `GET /documents?batchId=` lista los documentos de un lote con los demás filtros. `deletedCount` cuenta los documentos del lote que el cliente eliminó, que ya no aparecen en los conteos por estado.

## 5. Consultar el documento

Devuelve el documento con sus firmantes y su historial. Pasa de `RECEIVED` a `IN_PROGRESS` cuando el worker lo prepara.

```sh
curl http://localhost:8080/documents/<id> -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
```

## 6. Emitir el token de un firmante

Se emite cuando se le va a hacer llegar. Vence en un día, y pedir uno nuevo anula el anterior ([ADR 0016](adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)).

```sh
curl -X POST http://localhost:8080/documents/<id>/signers/<signerId>/token \
  -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
# {"token":"fds_…","expiresAt":"…"}
```

## 7. Ver el buzón simulado del firmante

Muestra la invitación que el firmante recibiría por correo. No pide clave, porque representa la casilla del firmante.

```sh
curl "http://localhost:8080/demo/mailbox?email=ana@example.com"
```

## 8. Firmar o rechazar, como firmante

El firmante envía el token en el header `X-Signer-Token`. Las rutas no llevan IDs: el token dice qué firmante y qué documento son.

```sh
TOKEN=fds_…
curl http://localhost:8080/signer/document -H "X-Signer-Token: $TOKEN"                    # el documento y solo sus datos
curl -o contrato.pdf http://localhost:8080/signer/document/pdf -H "X-Signer-Token: $TOKEN"
curl -X POST http://localhost:8080/signer/sign -H "X-Signer-Token: $TOKEN"
curl -X POST http://localhost:8080/signer/reject -H "X-Signer-Token: $TOKEN" \
  -H "Content-Type: application/json" -d '{"reason": "El sueldo no coincide con lo acordado."}'
```

Firmar responde `202` con el firmante en `SIGNING`. El worker llama al proveedor simulado, que tarda de 1 a 10 s y falla una de cada diez veces; una falla se reintenta con espera ([ADR 0005](adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)). Cuando la firma queda aplicada, el firmante pasa a `SIGNED`; en `SEQUENTIAL`, el siguiente pasa a `PENDING`, y la última firma lleva el documento a `COMPLETED`. Rechazar exige un motivo de hasta 500 caracteres y deja el documento en `REJECTED` de inmediato. El PDF se descarga, y se firma o rechaza, solo con el firmante en `PENDING`, el documento en `IN_PROGRESS` y antes del vencimiento; si no, `409`.

## 9. Descargar, como cliente

El cliente descarga el original en cualquier estado y el documento firmado, con su hoja de firmas, cuando está `COMPLETED` (antes, `409`).

```sh
curl -o original.pdf http://localhost:8080/documents/<id>/original -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
curl -o firmado.pdf http://localhost:8080/documents/<id>/signed -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
```

## 10. Listar los documentos

Se listan del más nuevo al más antiguo, con filtros opcionales: `status` (uno o varios, repetido o separado por comas), `createdFrom` y `createdTo` (ISO 8601 con zona horaria; `createdFrom` incluye ese momento y `createdTo` no), `signerRut` y `signerEmail` (de un firmante activo; el correo, sin distinguir mayúsculas) y `batchId` (los documentos de un lote, [paso 4](#4-enviar-un-lote-de-documentos)). Cada página trae hasta `limit` documentos (de 1 a 100, 20 por omisión) con sus firmantes activos, para ver quién falta por firmar, y `nextCursor`, que se envía como `cursor` para pedir la siguiente; en la última es `null`. Con `includeTotal=true` agrega `total`, la cantidad que cumple los filtros ([ADR 0019](adr/0019-paginar-los-listados-por-cursor.md)).

```sh
curl "http://localhost:8080/documents?status=IN_PROGRESS&signerRut=11.111.111-1&limit=50&includeTotal=true" \
  -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
# {"items":[…],"nextCursor":"MjAyNi0xMi0wNVQx…","total":73}
curl "http://localhost:8080/documents?status=IN_PROGRESS&signerRut=11.111.111-1&limit=50&cursor=MjAyNi0xMi0wNVQx…" \
  -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
```

## 11. Actualizar los datos

Se actualizan los datos del documento mientras no haya terminado: `title`, `description`, `documentType` y `metadata`, como [JSON Merge Patch](https://www.rfc-editor.org/rfc/rfc7396). Un campo que no se envía no cambia, y uno en `null` se borra (salvo `title`, que es obligatorio). `metadata` es la excepción: se reemplaza completa, así que para cambiar una clave se envía el objeto entero. Responde el documento actualizado.

```sh
curl -X PATCH http://localhost:8080/documents/<id> -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -H "Content-Type: application/merge-patch+json" -d '{"title": "Contrato indefinido", "description": null}'
```

## 12. Reemplazar a un firmante

Se reemplaza a un firmante que aún no firma (`WAITING` o `PENDING`), con el documento en `RECEIVED` o `IN_PROGRESS` y antes de su vencimiento. El nuevo toma su posición, su estado y su rol, y necesita su propio token; el reemplazado queda en `REPLACED`, con `replacedBy`, y su token ya no le permite actuar.

```sh
curl -X POST http://localhost:8080/documents/<id>/signers/<signerId>/replace \
  -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -H "Content-Type: application/json" -d '{"rut": "15.555.555-6", "name": "Jefa de RR. HH.", "email": "jefa@example.com"}'
```

## 13. Cancelar y eliminar

Cancelar detiene el flujo mientras quede alguien por firmar; una firma en curso queda `INTERRUPTED`. Eliminar solo se puede con el documento terminado (`COMPLETED`, `REJECTED`, `CANCELLED` o `EXPIRED`) y lo oculta al cliente, que desde ahí recibe `404`; soporte lo sigue viendo, con `deletedAt`.

```sh
curl -X POST http://localhost:8080/documents/<id>/cancel -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
curl -X DELETE http://localhost:8080/documents/<id> -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"   # 204
```

## 14. Soporte

Soporte lista los clientes, con su `clientId`, y los documentos de todos, con los mismos filtros y el cursor más `clientId`; ve el detalle de cualquiera, incluidos los eliminados, y reintenta un documento en `FAILED` cuya causa es de la plataforma (`PROCESSING_ERROR` o `SIGNING_PROVIDER_UNAVAILABLE`) y no venció. El reintento responde `202` y vuelve a preparar el documento o a aplicar las firmas que fallaron, con trabajos nuevos.

```sh
curl http://localhost:8080/support/clients -H "X-Api-Key: fdk_NZPPewgOVeY2zz3p8bjp7zagQtyeim9ny5zOjeWtlfQ"
# [{"id":"11111111-1111-1111-1111-111111111111","name":"Empresa Demo A","createdAt":"…"}, …]
curl "http://localhost:8080/support/documents?status=FAILED&clientId=11111111-1111-1111-1111-111111111111" \
  -H "X-Api-Key: fdk_NZPPewgOVeY2zz3p8bjp7zagQtyeim9ny5zOjeWtlfQ"
curl -X POST http://localhost:8080/support/documents/<id>/retry -H "X-Api-Key: fdk_NZPPewgOVeY2zz3p8bjp7zagQtyeim9ny5zOjeWtlfQ"
```

Un documento con `expiresAt` pasa solo a `EXPIRED` cuando vence, si nadie tiene una firma en curso: el dispatcher lo revisa cada minuto.

## Errores

Los errores responden con [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) e incluyen el `traceId`:

| Código | Cuándo |
|---|---|
| `400` | La solicitud no tiene la forma esperada; `errors` nombra cada campo (por ejemplo, `signers[0].rut`), o `body` si el cuerpo no es JSON, falta o trae un campo de otro tipo. Un texto con el carácter nulo (U+0000), que PostgreSQL no guarda, también responde `400` con su campo. |
| `401` / `403` | Sin clave ni token, con una clave inválida o revocada, con un token anulado por uno más nuevo o vencido (`detail` dice si venció), o sin el rol: por ejemplo, un token de firmante en `/documents`. |
| `404` | El documento, el firmante, la plantilla o el lote no existe, es de otro cliente ([ADR 0008](adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md)) o el cliente lo eliminó; en `GET /webhook`, el cliente no tiene una URL de avisos. |
| `409` | El estado actual no permite la operación; `code` dice por qué: `INVALID_DOCUMENT_STATE`, `INVALID_SIGNER_STATE`, `DOCUMENT_EXPIRED`, `DUPLICATE_SIGNER` (el reemplazo repite el RUT de otro firmante) o `NOT_RETRYABLE` (el documento falló por su PDF, que no cambia al reintentar). Con `CONCURRENCY_CONFLICT`, otra operación cambió el documento al mismo tiempo: se puede consultar y reintentar ([ADR 0010](adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md)). |
| `422` | La `Idempotency-Key` ya se usó con otra solicitud. |
