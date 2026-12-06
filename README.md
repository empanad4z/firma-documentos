# API de firma de documentos

Servicio backend que recibe documentos PDF para firma, los procesa de forma asíncrona mediante una cola en Redis y permite administrarlos.

**Estado:** en desarrollo. El sistema se levanta completo, autentica a clientes y soporte, recibe documentos, los prepara de forma asíncrona a través de la cola en Redis y emite el token de cada firmante. Los firmantes firman o rechazan con su token, en orden o en paralelo; el worker aplica cada firma con un proveedor simulado lento y con fallas, que se reintentan, y el cliente descarga el original y el documento firmado. El cliente lista sus documentos con filtros, los actualiza, cancela y elimina, y reemplaza firmantes; el dispatcher vence los documentos pasada su fecha, y soporte ve los documentos de todos los clientes y reintenta los que fallaron. Cada cliente registra una URL y recibe ahí un aviso firmado con cada cambio de estado de sus documentos y con cada firma aplicada, y guarda plantillas de flujo con las que envía documentos indicando solo los firmantes que cambian. También envía lotes de hasta 100 documentos en una solicitud, que crean los documentos válidos e informan los errores de los demás, y consulta cuántos documentos de cada lote hay en cada estado; el dispatcher avisa cuando un lote termina. La API completa se recorre y se prueba desde el navegador con Swagger UI.

## Cómo levantar

Requisito: Docker con Docker Compose v2. No hace falta el SDK de .NET, porque todo se compila dentro de Docker.

```sh
docker compose up --build --wait
```

Levanta PostgreSQL, Redis, las migraciones con la carga inicial, la API, dos réplicas del worker, el dispatcher, el notifier y un receptor de avisos para la demo. Con `--wait`, el comando termina cuando todos los servicios están sanos; sin `--wait`, queda mostrando los logs. La API queda en `http://localhost:8080`, con Swagger UI en [`http://localhost:8080/swagger`](http://localhost:8080/swagger), y el receptor de avisos, en `http://localhost:8081`.

Para comprobar que funciona:

```sh
curl http://localhost:8080/health/ready
curl -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" http://localhost:8080/me
```

### Claves de demo

La carga inicial crea dos clientes y dos personas de soporte con estas claves, que viajan en el header `X-Api-Key` ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)). Son solo para la demo y la base guarda únicamente su hash.

| Actor | ID | Clave |
|---|---|---|
| Empresa Demo A (cliente) | `11111111-1111-1111-1111-111111111111` | `fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4` |
| Empresa Demo B (cliente) | `22222222-2222-2222-2222-222222222222` | `fdk_cWAXvtrGc08G-vvdfIFTJPs3tmmBj7b9dMfRaz1_Dc0` |
| Soporte Demo 1 | `33333333-3333-3333-3333-333333333333` | `fdk_NZPPewgOVeY2zz3p8bjp7zagQtyeim9ny5zOjeWtlfQ` |
| Soporte Demo 2 | `44444444-4444-4444-4444-444444444444` | `fdk_KpDhNRU9ENRMJlNaiAaVdDzF5k5fKdXjVtsnQtFHNtA` |

### Configuración

Cada variable tiene un valor de demo en `docker-compose.yml`. Para cambiar alguno, copiar [`.env.example`](.env.example) a `.env` y editarlo: ahí están los puertos de la API y del receptor de avisos, las credenciales de PostgreSQL y Redis, la demora y la tasa de fallas del proveedor de firma simulado ([ADR 0017](docs/adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)), cada cuánto se revisan los vencimientos y los lotes terminados, la activación de la carga inicial, del buzón simulado y de Swagger UI, el permiso del notifier para enviar avisos a redes internas, que el receptor de la demo necesita ([ADR 0022](docs/adr/0022-rechazar-los-destinos-en-redes-internas.md)), y las claves de demo. Si una clave de demo cambia, la carga inicial agrega la nueva y revoca la anterior ([ADR 0012](docs/adr/0012-ejecutar-la-carga-inicial-en-el-bundle-de-migraciones.md)).

Los procesos leen además estas variables, con un valor por omisión en el código:

| Variable | Proceso | Por omisión | Qué define |
|---|---|---|---|
| `Storage__Root` | API y worker | `/data/documents` | Carpeta de los PDFs, en el volumen `documents` ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)) |
| `SignerTokens__Lifetime` | API | `1.00:00:00` (un día) | Cuánto dura un token de firmante ([ADR 0016](docs/adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)) |
| `DemoMailbox__Enabled` | API | `false` (el compose lo activa) | Si se guardan las invitaciones, con el token en claro, y existe `GET /demo/mailbox`, que las muestra |
| `OpenApi__Enabled` | API | `false` (el compose y Development lo activan) | Si existen el documento OpenAPI en `/openapi/v1.json` y Swagger UI en `/swagger`, ambos sin clave |
| `Expiration__Interval` | Dispatcher | `00:01:00` (un minuto) | Cada cuánto se pasan a `EXPIRED` los documentos vencidos ([estados](docs/estados.md#vencimiento)) |
| `BatchFinish__Interval` | Dispatcher | `00:01:00` (un minuto) | Cada cuánto se buscan los lotes terminados para avisar con `batch.finished` ([ADR 0025](docs/adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)) |
| `Webhooks__AllowPrivateNetworks` | Notifier | `false` (el compose lo activa) | Si se envían avisos a direcciones de redes internas, como la del receptor de la demo ([ADR 0022](docs/adr/0022-rechazar-los-destinos-en-redes-internas.md)) |
| `Webhooks__MaxConcurrency` | Notifier | `8` | Cuántos avisos envía cada réplica a la vez ([ADR 0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)) |
| `Webhooks__MaxConcurrencyPerClient` | Notifier | `2` | De esos, cuántos a un mismo cliente, entre 1 y `Webhooks__MaxConcurrency` |

### Salud y logs

- **Health checks.** `GET /health/live` responde si el proceso está vivo y `GET /health/ready`, si además llega a PostgreSQL. No piden clave. La API no usa Redis, así que sigue recibiendo documentos aunque Redis esté caído: los trabajos esperan en la outbox ([ADR 0004](docs/adr/0004-usar-tabla-outbox-para-cola-y-avisos.md)). El worker, el dispatcher y el notifier no exponen endpoints ([ADR 0002](docs/adr/0002-separar-api-worker-y-dispatcher.md), [ADR 0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)): mientras llegan a PostgreSQL y, el worker y el dispatcher, también a Redis, renuevan un archivo de latido que Docker revisa.
- **Logs.** En JSON por la salida estándar (`docker compose logs`). Las líneas que se escriben durante una solicitud llevan su `TraceId` y, si está autenticada, el actor. Las respuestas de error ([RFC 9457](https://www.rfc-editor.org/rfc/rfc9457)) incluyen el mismo `traceId`, para buscarlo en los logs. Ninguna clave, token ni secreto de avisos aparece en ellos.
- **Primer arranque.** En una base nueva, `migrations` registra un error al consultar `__EFMigrationsHistory`, porque el proveedor de PostgreSQL consulta esa tabla antes de crearla. Es esperado: el proceso aplica las migraciones y termina con código 0.

### Detener

```sh
docker compose down      # conserva los datos
docker compose down -v   # borra también los volúmenes: base de datos, cola y PDFs
```

## Cómo usar

Los ejemplos usan la clave de Empresa Demo A, y los de soporte, la de Soporte Demo 1. La colección [`postman/`](postman) tiene las mismas solicitudes, listas para importar en Postman.

**Con Swagger UI.** En [`http://localhost:8080/swagger`](http://localhost:8080/swagger) está cada operación, agrupada por recurso, con sus parámetros, sus respuestas y un ejemplo de cada cuerpo. Con **Authorize** se ingresa una clave de demo en `ApiKey` (cliente o soporte) y, para las rutas `/signer`, el token del firmante en `SignerToken`, que devuelve `POST /documents/{documentId}/signers/{signerId}/token` y la demo también muestra en `GET /demo/mailbox`; cada operación envía solo el header que le corresponde. `POST /documents` y `POST /batches` traen los datos de ejemplo y piden el PDF, por ejemplo [`postman/fixtures/valid.pdf`](postman/fixtures/valid.pdf). El documento OpenAPI está en `http://localhost:8080/openapi/v1.json`, para generar un cliente o importarlo en otra herramienta.

**1. Registrar la URL de avisos**, para enterarse de los cambios sin consultar. Una por cliente: absoluta, `http` o `https`, sin usuario ni fragmento y de hasta 2.000 caracteres. La respuesta trae el secreto con que se firman los avisos, que se mantiene si la URL cambia; `GET /webhook` muestra los dos y `DELETE /webhook` deja de avisar y borra el secreto ([ADR 0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md)). En la demo, cualquier ruta `http://webhook-receiver:8080/<uuid>` del receptor responde `200` y muestra lo que recibe en `http://localhost:8081/s/<uuid>`.

```sh
SESSION=$(uuidgen)
curl -X PUT http://localhost:8080/webhook -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -H "Content-Type: application/json" -d "{\"url\": \"http://webhook-receiver:8080/$SESSION\"}"
# {"url":"http://webhook-receiver:8080/…","secret":"whsec_…","updatedAt":"…"}
echo "http://localhost:8081/s/$SESSION"
```

Se avisa cada cambio de estado de un documento, salvo recibirlo, con `document.status_changed`, cada firma aplicada, con `signature.applied` ([estados](docs/estados.md#transiciones-1)), y el fin de cada lote, con `batch.finished` ([estados](docs/estados.md#lote)). Cada aviso es un `POST` breve, sin datos personales; el resto se consulta en el documento o en el lote.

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

Otra respuesta, una redirección, un error de red o más de 15 s cuentan como falla, y el aviso se reintenta después de 5 s, 5 min, 30 min, 2 h, 5 h, 10 h y 10 h, unas 27 horas en total; luego queda fallido, y el estado se recupera con el listado. Una URL que resuelve a una red interna (loopback, redes privadas o link-local, como `169.254.169.254`) no recibe avisos ([ADR 0022](docs/adr/0022-rechazar-los-destinos-en-redes-internas.md)); la demo lo permite, porque el receptor está en la red del compose.

**2. Recibir un documento.** Un multipart con el PDF en `file` y sus datos en `document`, como JSON. La API responde `202` de inmediato, con el documento en `RECEIVED` y su dirección en `Location`; el worker lo prepara después.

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
| `templateId` | Opcional, una plantilla del cliente, que da el orden y los roles: no se envían `signingOrder` ni `position`, y `signers` lleva solo los roles que se completan, cada uno con su `role` (paso 3). |

El PDF no puede estar vacío, pesa hasta 10 MB y debe empezar con `%PDF-`. Que se pueda leer lo revisa el worker: si no, el documento pasa a `FAILED` con `failureReason` `PDF_UNREADABLE` ([ADR 0014](docs/adr/0014-usar-pdfpig-para-validar-pdfs-y-generar-la-copia-firmada.md)).

El header `Idempotency-Key` es opcional pero recomendado: un UUID por documento. Si la respuesta se pierde, repetir la solicitud con la misma clave devuelve el mismo documento en vez de crear otro ([ADR 0015](docs/adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md)).

**3. Guardar una plantilla de flujo y enviar documentos con ella.** Una plantilla guarda el orden y los roles, en orden, y cada rol puede traer un firmante fijo. Al enviar un documento con `templateId`, el orden y las posiciones salen de la plantilla, y cada firmante enviado indica el `role` que ocupa, sin distinguir mayúsculas: un rol con firmante fijo se puede omitir o reemplazar, y uno sin firmante fijo hay que enviarlo ([ADR 0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).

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

El documento queda con los tres firmantes en el orden de la plantilla, cada uno con su `role`, y con el `templateId` que usó. Con plantilla no se envían `signingOrder` ni `position`; un rol desconocido, repetido o que falta, o un RUT repetido, responden `400` con el campo, y una plantilla que no existe o es de otro cliente, `400` en `templateId`. Una plantilla tiene un nombre de hasta 200 caracteres y de 1 a 10 roles, cuyos nombres, de hasta 100 caracteres, no se repiten; dos roles no tienen el mismo firmante fijo. `GET /templates` las lista por cursor, como los documentos (paso 10), y `GET`, `PUT` (la reemplaza completa) y `DELETE /templates/{id}` leen, cambian y borran una. Cambiarla o borrarla no toca los documentos ya enviados, que guardan su propia copia.

**4. Enviar un lote de documentos.** Un multipart con los documentos en `batch`, como JSON `{"documents": […]}`, y una parte por PDF. Cada documento lleva los mismos campos que en el paso 2, más `file`, el nombre de la parte con su PDF; dos documentos pueden nombrar la misma parte, y cada uno puede usar una plantilla. Hasta 100 documentos y 50 MB por solicitud ([ADR 0024](docs/adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)).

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

Cada documento del lote se consulta, firma, cancela y elimina como cualquier otro. El lote no se cancela: sus documentos sí, uno por uno. Su avance se calcula a partir de sus documentos: está en `IN_PROGRESS` hasta que todos están en un estado final o en `FAILED` sin reintento posible, y entonces pasa a `FINISHED`; el dispatcher lo revisa cada minuto y avisa con `batch.finished` ([ADR 0025](docs/adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)).

```sh
curl http://localhost:8080/batches/<id> -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
# {"id":"…","status":"IN_PROGRESS","documentCount":1,"invalidCount":1,
#  "statusCounts":{"RECEIVED":0,"IN_PROGRESS":1,"COMPLETED":0,"REJECTED":0,"CANCELLED":0,"EXPIRED":0,"FAILED":0},"deletedCount":0,"createdAt":"…"}
curl "http://localhost:8080/documents?batchId=<id>" -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
```

`GET /batches` lista los lotes del cliente por cursor, como los documentos (paso 10), y `GET /documents?batchId=` lista los documentos de un lote con los demás filtros. `deletedCount` cuenta los documentos del lote que el cliente eliminó, que ya no aparecen en los conteos por estado.

**5. Consultar el documento**, con sus firmantes y su historial. Pasa de `RECEIVED` a `IN_PROGRESS` cuando el worker lo prepara.

```sh
curl http://localhost:8080/documents/<id> -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
```

**6. Emitir el token de un firmante** cuando se le va a hacer llegar. Vence en un día, y pedir uno nuevo anula el anterior ([ADR 0016](docs/adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)).

```sh
curl -X POST http://localhost:8080/documents/<id>/signers/<signerId>/token \
  -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
# {"token":"fds_…","expiresAt":"…"}
```

**7. Ver el buzón simulado del firmante**, con la invitación que recibiría por correo. No pide clave, porque representa la casilla del firmante.

```sh
curl "http://localhost:8080/demo/mailbox?email=ana@example.com"
```

**8. Firmar o rechazar, como firmante**, con el token en el header `X-Signer-Token`. Las rutas no llevan IDs: el token dice qué firmante y qué documento son.

```sh
TOKEN=fds_…
curl http://localhost:8080/signer/document -H "X-Signer-Token: $TOKEN"                    # el documento y solo sus datos
curl -o contrato.pdf http://localhost:8080/signer/document/pdf -H "X-Signer-Token: $TOKEN"
curl -X POST http://localhost:8080/signer/sign -H "X-Signer-Token: $TOKEN"
curl -X POST http://localhost:8080/signer/reject -H "X-Signer-Token: $TOKEN" \
  -H "Content-Type: application/json" -d '{"reason": "El sueldo no coincide con lo acordado."}'
```

Firmar responde `202` con el firmante en `SIGNING`. El worker llama al proveedor simulado, que tarda de 1 a 10 s y falla una de cada diez veces; una falla se reintenta con espera ([ADR 0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)). Cuando la firma queda aplicada, el firmante pasa a `SIGNED`; en `SEQUENTIAL`, el siguiente pasa a `PENDING`, y la última firma lleva el documento a `COMPLETED`. Rechazar exige un motivo de hasta 500 caracteres y deja el documento en `REJECTED` de inmediato. El PDF se descarga, y se firma o rechaza, solo con el firmante en `PENDING`, el documento en `IN_PROGRESS` y antes del vencimiento; si no, `409`.

**9. Descargar, como cliente**, el original en cualquier estado y el documento firmado, con su hoja de firmas, cuando está `COMPLETED` (antes, `409`).

```sh
curl -o original.pdf http://localhost:8080/documents/<id>/original -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
curl -o firmado.pdf http://localhost:8080/documents/<id>/signed -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
```

**10. Listar los documentos**, del más nuevo al más antiguo, con filtros opcionales: `status` (uno o varios, repetido o separado por comas), `createdFrom` y `createdTo` (ISO 8601 con zona horaria; `createdFrom` incluye ese momento y `createdTo` no), `signerRut` y `signerEmail` (de un firmante activo; el correo, sin distinguir mayúsculas) y `batchId` (los documentos de un lote, paso 4). Cada página trae hasta `limit` documentos (de 1 a 100, 20 por omisión) con sus firmantes activos, para ver quién falta por firmar, y `nextCursor`, que se envía como `cursor` para pedir la siguiente; en la última es `null`. Con `includeTotal=true` agrega `total`, la cantidad que cumple los filtros ([ADR 0019](docs/adr/0019-paginar-los-listados-por-cursor.md)).

```sh
curl "http://localhost:8080/documents?status=IN_PROGRESS&signerRut=11.111.111-1&limit=50&includeTotal=true" \
  -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
# {"items":[…],"nextCursor":"MjAyNi0xMi0wNVQx…","total":73}
curl "http://localhost:8080/documents?status=IN_PROGRESS&signerRut=11.111.111-1&limit=50&cursor=MjAyNi0xMi0wNVQx…" \
  -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
```

**11. Actualizar los datos** del documento mientras no haya terminado: `title`, `description`, `documentType` y `metadata`, como [JSON Merge Patch](https://www.rfc-editor.org/rfc/rfc7396). Un campo que no se envía no cambia, y uno en `null` se borra (salvo `title`, que es obligatorio). `metadata` es la excepción: se reemplaza completa, así que para cambiar una clave se envía el objeto entero. Responde el documento actualizado.

```sh
curl -X PATCH http://localhost:8080/documents/<id> -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -H "Content-Type: application/merge-patch+json" -d '{"title": "Contrato indefinido", "description": null}'
```

**12. Reemplazar a un firmante** que aún no firma (`WAITING` o `PENDING`), con el documento en `RECEIVED` o `IN_PROGRESS` y antes de su vencimiento. El nuevo toma su posición, su estado y su rol, y necesita su propio token; el reemplazado queda en `REPLACED`, con `replacedBy`, y su token ya no le permite actuar.

```sh
curl -X POST http://localhost:8080/documents/<id>/signers/<signerId>/replace \
  -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4" \
  -H "Content-Type: application/json" -d '{"rut": "15.555.555-6", "name": "Jefa de RR. HH.", "email": "jefa@example.com"}'
```

**13. Cancelar y eliminar.** Cancelar detiene el flujo mientras quede alguien por firmar; una firma en curso queda `INTERRUPTED`. Eliminar solo se puede con el documento terminado (`COMPLETED`, `REJECTED`, `CANCELLED` o `EXPIRED`) y lo oculta al cliente, que desde ahí recibe `404`; soporte lo sigue viendo, con `deletedAt`.

```sh
curl -X POST http://localhost:8080/documents/<id>/cancel -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"
curl -X DELETE http://localhost:8080/documents/<id> -H "X-Api-Key: fdk_viys1rFPstk7mfSK0G2UrFvFrH3Ns5hVboEfp8FajG4"   # 204
```

**14. Soporte** lista los documentos de todos los clientes, con los mismos filtros y el cursor más `clientId`, ve el detalle de cualquiera, incluidos los eliminados, y reintenta un documento en `FAILED` cuya causa es de la plataforma (`PROCESSING_ERROR` o `SIGNING_PROVIDER_UNAVAILABLE`) y no venció. El reintento responde `202` y vuelve a preparar el documento o a aplicar las firmas que fallaron, con trabajos nuevos.

```sh
curl "http://localhost:8080/support/documents?status=FAILED&clientId=11111111-1111-1111-1111-111111111111" \
  -H "X-Api-Key: fdk_NZPPewgOVeY2zz3p8bjp7zagQtyeim9ny5zOjeWtlfQ"
curl -X POST http://localhost:8080/support/documents/<id>/retry -H "X-Api-Key: fdk_NZPPewgOVeY2zz3p8bjp7zagQtyeim9ny5zOjeWtlfQ"
```

Un documento con `expiresAt` pasa solo a `EXPIRED` cuando vence, si nadie tiene una firma en curso: el dispatcher lo revisa cada minuto.

Los errores responden con [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) e incluyen el `traceId`:

| Código | Cuándo |
|---|---|
| `400` | La solicitud no tiene la forma esperada; `errors` nombra cada campo (por ejemplo, `signers[0].rut`), o `body` si el cuerpo no es JSON, falta o trae un campo de otro tipo. Un texto con el carácter nulo (U+0000), que PostgreSQL no guarda, también responde `400` con su campo. |
| `401` / `403` | Sin clave ni token, con una clave inválida o revocada, con un token anulado por uno más nuevo o vencido (`detail` dice si venció), o sin el rol: por ejemplo, un token de firmante en `/documents`. |
| `404` | El documento, el firmante, la plantilla o el lote no existe, es de otro cliente ([ADR 0008](docs/adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md)) o el cliente lo eliminó; en `/webhook`, el cliente no tiene una URL de avisos. |
| `409` | El estado actual no permite la operación; `code` dice por qué: `INVALID_DOCUMENT_STATE`, `INVALID_SIGNER_STATE`, `DOCUMENT_EXPIRED`, `DUPLICATE_SIGNER` (el reemplazo repite el RUT de otro firmante) o `NOT_RETRYABLE` (el documento falló por su PDF, que no cambia al reintentar). Con `CONCURRENCY_CONFLICT`, otra operación cambió el documento al mismo tiempo: se puede consultar y reintentar ([ADR 0010](docs/adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md)). |
| `422` | La `Idempotency-Key` ya se usó con otra solicitud. |

## Arquitectura

### Vista de despliegue

Contenedores y volúmenes que levanta `docker compose`, y quién inicia cada comunicación.

![Vista de despliegue](docs/arquitectura/vista-despliegue.svg)

### Vista lógica

Componentes de código, sus interfaces y el ejecutable que los contiene.

![Vista lógica](docs/arquitectura/vista-logica.svg)

### Estructura del código

```text
src/
  FirmaDocs.Domain/          agregados Documento, Plantilla de flujo y Lote, reglas de estado y eventos
  FirmaDocs.Application/     casos de uso y puertos
  FirmaDocs.Infrastructure/  PostgreSQL, Redis, almacenamiento, proveedor simulado y avisos
  FirmaDocs.Api/             ejecutable: endpoints HTTP y su documento OpenAPI
  FirmaDocs.Worker/          ejecutable: consume la cola y firma
  FirmaDocs.Dispatcher/      ejecutable: publica trabajos, detecta vencimientos y lotes terminados, y limpia la outbox
  FirmaDocs.Notifier/        ejecutable: envía los avisos al cliente
tests/
  FirmaDocs.Domain.Tests/        pruebas del dominio, sin Docker
  FirmaDocs.IntegrationTests/    pruebas contra PostgreSQL y Redis reales, con Testcontainers
postman/                         colección de Postman y PDFs para las pruebas end-to-end
scripts/
  e2e.sh                         levanta el sistema, ejecuta la colección con Newman y lo baja
```

Las dependencias apuntan hacia el dominio: Domain no depende de nada, Application depende de Domain e Infrastructure implementa los puertos de Application ([ADR 0009](docs/adr/0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md)).

## Decisiones

Las decisiones de arquitectura se registran como ADRs en [`docs/adr/`](docs/adr/README.md).

## Supuestos

Puntos que el enunciado no especifica, con el valor que se asumió:

- **Hora punta de firmas: 1 firma por segundo.** El enunciado da el pico de documentos recibidos (cientos en pocos minutos), pero no el de firmas. Con ese ritmo y 5,5 s de promedio por operación hacen falta unas 6 firmas simultáneas; dos réplicas del worker cubren 8 ([ADR 0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)).
- **Tolerancia a una caída del proveedor de firma: 7,5 minutos.** Una falla transitoria se intenta hasta 5 veces, con esperas de 30 s, 1, 2 y 4 min, más hasta un 20 % al azar. Si el proveedor sigue caído, el documento pasa a `FAILED` y soporte puede reintentarlo ([ADR 0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)).
- **Soporte es el equipo de la plataforma.** El enunciado no dice de quién es el equipo de soporte. Se asume que es el de la plataforma: ve los documentos de todos los clientes y puede reintentar los que fallaron por una causa de la plataforma, pero no los que tienen un PDF ilegible. La restricción de que un cliente no vea documentos de otro aplica a los clientes, no a soporte ([estados](docs/estados.md#actores)).
- **La fecha de vencimiento la define el cliente y es opcional.** El enunciado dice que un flujo "puede tener" fecha de vencimiento, pero no quién la define. Se asume que el cliente la envía junto con el documento ([estados](docs/estados.md#vencimiento)).
- **Para el vencimiento cuenta el momento en que el firmante firma.** El enunciado dice que, pasada la fecha, los firmantes pendientes ya no pueden firmar, pero no qué pasa con una firma hecha a tiempo que el proveedor todavía está aplicando. Se asume que después de la fecha no empieza nada nuevo (firmar, rechazar ni reintentar), pero lo que estaba en curso termina ([estados](docs/estados.md#vencimiento)).
- **En un flujo en orden, el siguiente firmante se habilita cuando la firma del anterior queda aplicada** ([estados](docs/estados.md#cuándo-puede-actuar)).
- **Las firmas se aplican sobre el PDF original, y la copia firmada se genera al completar el documento.** El enunciado pide que el documento firmado se pueda descargar, pero no dice si también a medio firmar, y aclara que no hace falta una firma criptográfica real. En una firma real, cada firma se agrega sobre la anterior. Aquí, el proveedor simulado firma el SHA-256 del original, y la firma que completa el documento genera una copia con una hoja de firmas. Antes de eso no hay un documento firmado a medias que descargar ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).
- **El proveedor de firma se simula dentro del worker y falla una de cada diez veces.** El enunciado pide un proveedor simulado que tarde entre 1 y 10 s y dice que la firma no siempre está disponible, pero no cuánto falla. Se asume un adaptador del worker detrás de un puerto, que se puede cambiar por un proveedor real, y una tasa de fallas del 10 % en el compose, para que la demo muestre reintentos. Las pruebas end-to-end usan 0 % ([ADR 0017](docs/adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)).
- **El cliente descarga el original siempre y el documento firmado al completarse; el firmante, el original mientras puede firmar.** El enunciado pide que el documento firmado se pueda descargar, pero no quién descarga qué. Se asume que el cliente baja el original en cualquier estado y el firmado solo en `COMPLETED`, y que el firmante baja el original solo cuando puede firmarlo ([estados](docs/estados.md#operaciones-permitidas-por-estado), nota 6).
- **El firmante ve el documento y solo sus propios datos.** El enunciado no dice qué ve el firmante. Se asume que ve el título, la descripción, el tipo, el estado, el orden y el vencimiento del documento, y su propio estado, pero no el RUT ni el correo de los otros firmantes.
- **Los datos del documento son un título, una descripción, un tipo y metadatos libres.** El enunciado dice que el PDF llega "junto con sus datos", pero no dice cuáles. Se asume un título obligatorio, una descripción y un tipo de documento en texto libre, y un objeto JSON de hasta 4 KB para los datos propios del cliente, como el identificador del trabajador. Las reglas de cada campo están en [Cómo usar](#cómo-usar).
- **Una plantilla de flujo guarda el orden y los roles, cada uno con un firmante fijo opcional.** El enunciado pide plantillas de flujo reutilizables, como "Contrato laboral: trabajador → RR. HH. → gerente", sin decir qué guardan. Se asume que guardan el orden y los roles, y que cada rol puede traer una persona fija, como RR. HH. o el gerente, mientras que el trabajador, que cambia en cada contrato, se indica al enviar, por el nombre de su rol. El título, los datos y el vencimiento se envían con cada documento ([ADR 0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).
- **Un documento copia la plantilla al enviarse.** El enunciado no dice qué pasa con los documentos ya enviados cuando una plantilla cambia. Se asume que cada documento guarda su propia copia del flujo y el id de la plantilla que usó, así que cambiarla o borrarla no toca documentos en curso, cuyos firmantes ya pueden tener un token o haber firmado ([ADR 0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).
- **Un lote crea sus documentos válidos e informa los errores de los demás.** El enunciado pide enviar un lote en una sola solicitud, sin decir qué pasa si un documento trae un error. Se asume que un error en un documento, como un RUT mal escrito, no debe atrasar a los demás: se crean los válidos y la respuesta nombra los campos de los otros por su posición en el lote. Si ninguno es válido, no se crea el lote ([ADR 0024](docs/adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)).
- **Un lote tiene hasta 100 documentos y 50 MB.** El enunciado habla de cientos de documentos en pocos minutos, sin un tamaño de lote. Se asume que 100 documentos, una página del listado, y 50 MB por solicitud alcanzan: los cientos de fin de mes caben en pocas solicitudes ([ADR 0024](docs/adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)).
- **Un lote termina cuando ninguno de sus documentos va a cambiar sin que alguien lo decida.** El enunciado pide consultar cómo va un lote, sin decir cuándo termina. Se asume que termina cuando cada documento está en un estado final, o en `FAILED` sin reintento posible: con un PDF ilegible o pasada su fecha. Un documento que soporte todavía puede reintentar deja el lote abierto. El estado del lote se calcula a partir de sus documentos y el dispatcher avisa con `batch.finished`, hasta un minuto después ([ADR 0025](docs/adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)).
- **Un lote no se cancela, no se actualiza ni se elimina.** El enunciado pide cancelar, actualizar y eliminar documentos, y no lo pide para los lotes. Se asume que un lote solo agrupa documentos: cada uno se cancela, actualiza o elimina por separado ([estados](docs/estados.md#lote)).
- **Un documento tiene hasta 10 firmantes.** El enunciado dice "uno o más", sin máximo. Se asume que 10 cubre los contratos y anexos habituales, y acota el trabajo de cada documento.
- **El correo del firmante no distingue mayúsculas.** El enunciado identifica al firmante por su correo, entre otros datos, pero no dice si `Ana@Empresa.cl` y `ana@empresa.cl` son el mismo. La norma de correo (RFC 5321) permite que la parte antes de la `@` distinga mayúsculas, pero en la práctica ningún proveedor lo hace. Se asume que son el mismo: el correo se guarda en minúsculas, así que se encuentra igual en el listado y en el buzón simulado, y dos solicitudes que solo difieren en eso tienen la misma huella de idempotencia ([ADR 0015](docs/adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md)).
- **Un PDF pesa hasta 10 MB.** El enunciado no fija un tamaño máximo. Se asume que 10 MB alcanza para contratos, anexos y finiquitos; un archivo más grande responde 400 ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).
- **Se puede cancelar un documento recién recibido.** El enunciado permite cancelar "un flujo en curso", sin decir si eso incluye un documento que todavía no se prepara. Se asume que sí: un documento en `RECEIVED` se puede cancelar, porque ningún firmante ha actuado ([estados](docs/estados.md#operaciones-permitidas-por-estado)).
- **La cola en Redis es para procesar documentos, no para los avisos.** El enunciado exige que el procesamiento ocurra a través de una cola en Redis, pero no dice si eso incluye los avisos al cliente. Se asume que se refiere a preparar y firmar documentos; los avisos los envía el notifier, un proceso aparte, leyéndolos directamente de la tabla outbox en PostgreSQL ([ADR 0004](docs/adr/0004-usar-tabla-outbox-para-cola-y-avisos.md), [ADR 0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)).
- **Recibir un documento no genera aviso.** El enunciado pide avisar al cliente cuando uno de sus documentos cambia de estado. Se asume que recibirlo no cuenta como un cambio, porque la respuesta a la solicitud ya informa que se recibió. Los avisos empiezan con el siguiente cambio de estado ([estados](docs/estados.md#transiciones)).
- **Cada cliente registra una sola URL de avisos.** El enunciado pide que cada cliente registre "una URL propia", sin decir si puede tener varias ni elegir qué avisos recibe. Se asume una por cliente, que recibe todos sus avisos; registrar otra la reemplaza ([ADR 0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).
- **También se avisa cuando se aplica una firma.** El enunciado pide avisar cuando un documento cambia de estado, y una firma aplicada no lo cambia: el documento sigue en `IN_PROGRESS` hasta la última. Pero en un flujo en orden el cliente emite el token de cada firmante cuando le toca ([ADR 0016](docs/adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)), y sin un aviso solo se enteraría consultando el documento. Se asume que también se avisa, con `signature.applied` ([ADR 0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md), [estados](docs/estados.md#transiciones-1)).
- **Eliminar es un borrado lógico, y solo de documentos terminados.** El enunciado pide eliminar documentos y también ver su historial. Se asume que eliminar oculta el documento al cliente sin borrar su estado, su historial ni sus PDFs, y que soporte lo sigue viendo. Solo se elimina un documento en un estado final (`COMPLETED`, `REJECTED`, `CANCELLED` o `EXPIRED`): uno en curso se cancela antes, para que ningún flujo siga corriendo sin que el cliente lo vea ([estados](docs/estados.md#estados)).
- **Actualizar cambia solo los datos del documento, mientras no haya terminado.** El enunciado pide actualizar documentos, pero no dice qué. Se asume que el cliente cambia el título, la descripción, el tipo y los metadatos en `RECEIVED`, `IN_PROGRESS` o `FAILED`. Los campos siguen JSON Merge Patch, salvo `metadata`, que se reemplaza completa en vez de combinarse clave por clave: la API no interpreta los metadatos del cliente, y así el límite de 4 KB se revisa sobre lo que llega, sin leer antes el documento. El PDF, los firmantes y el orden definen lo que se firma, así que no se actualizan: los firmantes se reemplazan de a uno, y para otro PDF se cancela y se envía un documento nuevo ([estados](docs/estados.md#operaciones-permitidas-por-estado)).
- **Un firmante se reemplaza con las mismas reglas con que se le emite un token.** El enunciado permite reemplazar "a un firmante que aún no ha firmado". Se asume que el firmante debe estar en `WAITING` o `PENDING`, el documento en `RECEIVED` o `IN_PROGRESS` y antes de su fecha de vencimiento. El nuevo firmante toma la posición y el estado del reemplazado, y puede tener su mismo RUT, para corregir el nombre o el correo, pero no el de otro firmante activo ([estados](docs/estados.md#operaciones-permitidas-por-estado)).
- **Los listados se recorren por cursor.** El enunciado pide listar con filtros, sin decir cómo se pagina. Se asume que quienes más listan son los sistemas de los clientes, que recorren el listado completo mientras llegan documentos, así que se pagina por cursor, sin repetir ni omitir documentos, y el total se entrega solo si se pide ([ADR 0019](docs/adr/0019-paginar-los-listados-por-cursor.md)).
- **El vencimiento se detecta cada minuto.** El enunciado dice que, pasada la fecha, los firmantes pendientes ya no pueden firmar. Las operaciones comparan con la fecha en el momento, y el dispatcher pasa a `EXPIRED` los documentos vencidos en una revisión periódica, cada minuto por omisión, así que el estado puede cambiar hasta un minuto después de la fecha ([estados](docs/estados.md#vencimiento)).
- **El firmante se identifica con un token que el cliente pide y le hace llegar.** El enunciado permite que la acción del firmante sea un endpoint, sin correos reales, pero no dice cómo se identifica al firmante. Se asume que el cliente pide el token de cada firmante con un endpoint cuando se lo va a entregar, que el token vence en un día y que pedir uno nuevo anula el anterior. Además, un buzón simulado muestra la invitación que el firmante recibiría por correo. Quien tiene el token puede firmar, así que identificar al firmante queda a cargo del cliente ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md) y [ADR 0016](docs/adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)).
- **"Un solo comando" significa sin pasos previos.** El enunciado pide levantar todo el sistema con un solo comando. Se asume que ese comando no puede exigir que antes se cree un `.env`: `docker-compose.yml` trae un valor de demo para cada variable, incluidas las claves, y `.env.example` documenta cómo cambiarlos. En producción, los secretos vendrían de un gestor de secretos.
- **Los clientes se crean con una carga inicial.** El enunciado pide atender a varias empresas, pero no dice cómo se dan de alta. Se asume que no hace falta un alta por API: una carga inicial crea dos clientes y dos personas de soporte con claves de demo ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)).

## Pruebas

| Nivel | Qué cubre | Cómo se ejecuta |
|---|---|---|
| Dominio (`FirmaDocs.Domain.Tests`) | Las reglas de [estados](docs/estados.md) completas: cada transición y cada caso límite, a medida que llegan al agregado `Document`. Hoy cubre recibir, preparar y fallar un documento, emitir el token del firmante, firmar, aplicar y fallar una firma, rechazar, cancelar, eliminar, actualizar, reemplazar firmantes, vencer, reintentar, el RUT y el correo, las plantillas de flujo y cómo las completan los firmantes enviados, cuándo un documento de un lote está asentado, y que el dominio no dependa de otras capas. Una prueba lee la tabla de operaciones por estado de [estados](docs/estados.md#operaciones-permitidas-por-estado) y recorre cada operación en cada estado. Sin base de datos. | `dotnet test` |
| Integración (`FirmaDocs.IntegrationTests`) | Solo lo que las ADRs prometen verificar, contra PostgreSQL y Redis reales con Testcontainers: 401 y 403 ([0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)), el carácter nulo (U+0000) en cada texto, que responde 400 sin guardar nada (en un lote, rechaza solo ese documento) ([0011](docs/adr/0011-usar-minimal-apis-con-validacion-en-tres-niveles.md)), carga inicial idempotente ([0012](docs/adr/0012-ejecutar-la-carga-inicial-en-el-bundle-de-migraciones.md)), aislamiento entre clientes, documentos eliminados y lo que soporte ve de todos los clientes ([0008](docs/adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md)), 409 por estado y por concurrencia, también al cancelar y firmar a la vez, y el historial en el orden de los cambios aunque ocurran en el mismo instante ([0010](docs/adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md)), listados por cursor que no repiten ni omiten documentos mientras llegan otros, con sus filtros y el total ([0019](docs/adr/0019-paginar-los-listados-por-cursor.md)), el vencimiento de los documentos de todos los clientes, que espera a una firma en curso, el reintento desde soporte con trabajos nuevos, atomicidad de la outbox, dos dispatchers a la vez y limpieza de los trabajos completados y de los avisos fallidos ([0004](docs/adr/0004-usar-tabla-outbox-para-cola-y-avisos.md)), publicación sin duplicados, reclamo de mensajes, el mensaje leído antes del commit del dispatcher ([0018](docs/adr/0018-procesar-un-mensaje-mientras-su-trabajo-no-este-completado.md)), dos workers con el mismo mensaje y el worker que al arrancar reclama lo que dejó uno caído y lo abandona tras 3 entregas ([0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)), almacenamiento de PDFs ([0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)), PDFs ilegibles ([0014](docs/adr/0014-usar-pdfpig-para-validar-pdfs-y-generar-la-copia-firmada.md)), `Idempotency-Key`, también con envíos simultáneos y claves vencidas ([0015](docs/adr/0015-usar-idempotency-key-en-las-operaciones-que-crean.md)), tokens de firmante, también emitidos a la vez o mientras el worker prepara el documento, y tokens desconocidos, anulados por uno más nuevo o vencidos ([0016](docs/adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)), reintentos del proveedor con espera, intentos agotados y límite de tiempo ([0017](docs/adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)), y la copia firmada con su hoja de firmas, también cuando dos firmas en paralelo se guardan a la vez o un rechazo llega mientras se aplica una firma ([0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)), y los avisos: la URL de cada cliente y su secreto, un aviso por cada cambio que avisa, en la misma transacción y en orden de versión, uno solo con dos cancelaciones a la vez, los tres headers con una firma que la prueba calcula por su cuenta, los reintentos por un 500, una redirección o el límite de tiempo hasta quedar fallido, el cliente sin URL y el cambio de URL entre intentos ([0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md)), la reserva vencida con el mismo `webhook-id`, dos notifiers sin duplicados y los envíos simultáneos en total y por cliente ([0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)), y los destinos en redes internas, rechazados sin reintentos ([0022](docs/adr/0022-rechazar-los-destinos-en-redes-internas.md)), y las plantillas: aisladas por cliente, con `Idempotency-Key` y listadas por cursor, dos reemplazos a la vez sin mezclarlos, el documento enviado con una que sigue su orden con sus roles, sin cambiar si después se reemplaza o borra, el reintento con la misma clave después de cambiarla y los 400 cuando los firmantes no la completan ([0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)), y los lotes: los documentos válidos creados y los errores de los demás por su posición, un PDF compartido, el 400 sin documentos válidos o fuera de los límites, `Idempotency-Key` ([0024](docs/adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)), los conteos por estado, aislados por cliente, el filtro `batchId` y el listado por cursor, un solo `batch.finished`, también con dos revisiones a la vez, y un `FAILED` reintentable que termina el lote al pasar su fecha ([0025](docs/adr/0025-calcular-el-avance-del-lote-desde-sus-documentos.md)). Además, que el documento OpenAPI y Swagger UI existan solo con su ajuste y sin clave, que cada endpoint esté descrito, incluidos los cuerpos que la API lee a mano, y que cada operación pida la credencial de su política. Las carreras se fuerzan en el mismo orden en cada ejecución, sin esperas fijas. | `dotnet test` (necesita Docker) |
| End-to-end ([`postman`](postman)) | Colección de Postman ejecutada con Newman contra el sistema levantado con `docker compose`: health checks, el documento OpenAPI, 401 y 403; recibir un documento y consultarlo hasta verlo en `IN_PROGRESS`, un PDF ilegible hasta verlo en `FAILED`, la misma `Idempotency-Key`, 400, 404 entre clientes, el token y el buzón; firmar en orden hasta ver `COMPLETED` y descargar el documento firmado, rechazar en paralelo, y 401, 403 y 409 del firmante; actualizar, reemplazar un firmante, listar por cursor y con filtros, cancelar, eliminar, lo que ve soporte, un reintento no permitido y un documento que vence hasta verlo en `EXPIRED`; registrar la URL de avisos en el receptor de la demo, firmar un documento, verificar en el receptor la firma de cada aviso con CryptoJS y su orden por versión, y borrar la URL; guardar la plantilla del ejemplo, enviar un documento indicando solo al trabajador hasta verlo en `IN_PROGRESS` con los roles en orden, los 400 de un rol desconocido y de la plantilla de otro cliente, y reemplazarla y borrarla sin que el documento cambie; enviar un lote con un documento inválido, repetirlo con la misma clave, el 400 sin documentos válidos, listar sus documentos, el 404 de otro cliente, cancelar sus documentos hasta ver el lote en `FINISHED` y verificar en el receptor la firma de `batch.finished`. Lo asíncrono se comprueba consultando el estado hasta verlo, nunca con una espera fija. | `scripts/e2e.sh` (solo Docker) |

`scripts/e2e.sh` levanta el sistema desde cero en un proyecto de Compose aparte (`firmadocs-e2e`, con la API en el puerto 18080 y el receptor de avisos en el 18081) con los valores de `.env.example`, salvo el proveedor de firma, que ahí responde en menos de un segundo y sin fallas, y las revisiones de vencimientos y de lotes, que corren cada segundo, ejecuta la colección y lo baja con sus volúmenes, así que no toca el entorno de desarrollo. Para usar la colección en Postman, importar también `postman/local.postman_environment.json`.

El CI ejecuta los tres niveles en cada pull request: `dotnet test` en el job `build-and-test` y `scripts/e2e.sh` en el job `e2e`. Las pruebas de carga, las de caos y un umbral de cobertura quedan en "Qué haría con más tiempo".

## Cómo contribuir

Ramas cortas sobre `main`, commits convencionales y CI en cada pull request: ver [CONTRIBUTING.md](CONTRIBUTING.md).

## Uso de IA

Se usó un asistente de IA (Claude Code) en la implementación del código, para avanzar más rápido en .NET. El foco del trabajo está en el diseño del sistema, en las decisiones y su justificación (ver [`docs/adr/`](docs/adr/README.md)) y en verificar que el sistema funcione como se espera. Las reglas que el asistente sigue en este repositorio están en [CLAUDE.md](CLAUDE.md).

## Qué haría con más tiempo

- **Respaldos y réplica de PostgreSQL.** Hoy hay una sola instancia sin respaldos: si se pierde su volumen, se pierden los datos. Agregar respaldos periódicos con recuperación a un punto en el tiempo y una réplica para alta disponibilidad.
- **Réplica de Redis con Sentinel.** Redis corre en una sola instancia: si se cae el nodo, la cola se detiene hasta que vuelve. Una réplica con Sentinel permite seguir operando; como la replicación es asíncrona, un cambio de nodo puede perder las últimas escrituras.
- **Reconciliador de trabajos.** Si se pierden los datos de Redis sin perder los de PostgreSQL (por ejemplo, al borrar su volumen o al restaurar PostgreSQL desde un respaldo), los documentos cuyos trabajos ya se publicaron quedan detenidos. Una tarea periódica que vuelva a publicar los trabajos sin avance por más de cierto tiempo los recuperaría; la idempotencia del worker hace seguro publicarlos de nuevo.
- **Almacenamiento de PDFs tipo S3, con respaldos.** Los PDFs están en un volumen local: se pierden si se pierde el volumen y no sirven si los procesos corren en varias máquinas ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).
- **Una versión del PDF por firma.** Hoy todas las firmas se aplican sobre el original y la copia firmada se genera al completar el documento, así que no se puede descargar un documento firmado a medias. Guardar una versión por firma, cada una sobre la anterior como en una firma real, o generar el documento firmado a medias al descargarlo ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).
- **Limpieza de PDFs huérfanos.** Si el guardado en la base falla después de escribir el PDF, el archivo queda en el volumen sin ningún documento que lo referencie: nadie lo ve, pero ocupa espacio. Una tarea periódica del dispatcher que borre los archivos sin documento y con cierta antigüedad recuperaría ese espacio ([ADR 0013](docs/adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).
- **Un proveedor de firma real.** Un adaptador nuevo detrás del mismo puerto, registrado en el worker en lugar del simulado; la solicitud ya lleva un identificador estable entre reintentos para que el proveedor descarte las repetidas. Una firma PAdES real, en cambio, agrega cada firma sobre la anterior, así que exige una versión del PDF por firma ([ADR 0017](docs/adr/0017-simular-el-proveedor-de-firma-como-adaptador-del-worker.md)).
- **Circuit breaker para el proveedor de firma.** Si el proveedor está caído por mucho tiempo, cada documento agota sus reintentos y termina en error. Un circuit breaker pausaría el consumo mientras el proveedor no responde, sin gastar intentos.
- **Límite de solicitudes en un balanceador.** Hoy no hay límite: un cliente puede saturar la API. Poner nginx delante de las réplicas de la API, con `limit_req` por clave y por IP y respuesta 429. El limitador integrado de ASP.NET Core cuenta en la memoria de cada réplica, así que con varias réplicas el límite real se multiplica.
- **Un usuario de base de datos para la aplicación.** Hoy todos los procesos usan el dueño del esquema, así que un error en la aplicación podría modificarlo. Separar un usuario solo con permisos sobre los datos, y dejar el dueño para las migraciones. Es también el rol aparte que necesita Row-Level Security ([ADR 0012](docs/adr/0012-ejecutar-la-carga-inicial-en-el-bundle-de-migraciones.md)).
- **Row-Level Security en PostgreSQL.** El aislamiento entre clientes lo aplica la aplicación con un filtro de EF Core: un error en una consulta escrita a mano podría saltárselo. Con RLS, la base lo aplicaría como segunda barrera ([ADR 0008](docs/adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md)).
- **OAuth 2.0 client credentials para los clientes.** Las API keys no vencen solas: una clave filtrada sirve hasta que se revoca. Tokens de corta duración, emitidos por un proveedor de identidad, acotarían ese daño ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)).
- **SSO con MFA para soporte.** Hoy cada persona de soporte usa una API key. En producción, las personas deberían entrar con su cuenta y un segundo factor.
- **Invitación por correo a cada firmante en su turno.** Hoy el cliente pide el token de cada firmante y se lo hace llegar, y un buzón simulado muestra la invitación. Enviar el correo cuando le toca firmar, a través de la outbox, y que el cliente elija por firmante entre firma integrada y correo, para que sea la plataforma y no el cliente quien identifique al firmante.
- **Trazas distribuidas con OpenTelemetry.** Hoy cada proceso escribe logs en JSON con su `TraceId`, pero no hay una vista que siga una solicitud desde la API al dispatcher y al worker. Exportar trazas y logs por OTLP a un Jaeger en el compose, o al colector de la plataforma.
- **Pruebas de carga y de caos, y umbral de cobertura.** Carga: reproducir el pico de fin de mes (cientos de documentos en pocos minutos) contra el compose, con k6 o NBomber, y medir el atraso de la cola. Caos: detener workers, Redis y PostgreSQL a mitad de un lote, como describen las secciones "Cómo se verifica" de las ADRs 0004 a 0006. Cobertura: medirla en el CI y fijar un umbral mínimo.
- **Imágenes sin shell.** Las imágenes de ejecución parten de `aspnet:10.0` (Ubuntu), con shell, y la de la API suma curl para su health check. Las variantes *chiseled* de Microsoft no traen shell ni gestor de paquetes; con un orquestador que haga las sondas HTTP desde fuera (por ejemplo, Kubernetes), no hacen falta.
- **Cifrar y rotar el secreto de avisos.** El secreto está en claro en la base, porque firmar lo necesita: quien la lea puede firmar avisos. Cifrarlo con una clave que guarde un gestor de secretos, y permitir cambiarlo sin cortes firmando con el nuevo y con el anterior durante un tiempo, como permite `webhook-signature` ([ADR 0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).
- **Ver y reenviar los avisos fallidos.** Un aviso que agota sus intentos queda fallido una semana y luego se borra; el cliente se pone al día con el listado. Rutas para que el cliente y soporte vean los avisos fallidos y los reenvíen, y desactivar una URL que responde 410 o falla durante días, avisando al cliente por otro canal ([ADR 0020](docs/adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).
- **Respetar 429 y `Retry-After`.** Hoy un 429 es una falla más y sigue el calendario de reintentos. Esperar lo que pide el cliente, sin gastar intentos, y pausar mientras tanto sus otros envíos.
- **Un límite global de envíos por cliente.** El límite de 2 envíos simultáneos es de cada réplica del notifier: con N réplicas, un cliente recibe hasta 2N avisos a la vez ([ADR 0021](docs/adr/0021-enviar-los-avisos-desde-un-proceso-propio.md)).
- **Exigir https y un proxy de salida para los avisos.** Hoy se acepta una URL `http`, que expone solo identificadores y estados. En producción, exigir `https`, y si el notifier comparte red con más servicios internos o hay que limitar los destinos por dominio, enviar a través de un proxy de salida ([ADR 0022](docs/adr/0022-rechazar-los-destinos-en-redes-internas.md)).
- **Plantillas versionadas.** Hoy un documento copia el flujo de la plantilla y guarda su id, pero no con qué contenido de la plantilla se creó. Guardar una versión inmutable por cada cambio y que el documento apunte a la que usó, para saber qué plantilla generó cada documento aunque después cambie ([ADR 0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).
- **Firmantes adicionales con plantilla en paralelo.** Hoy un documento enviado con plantilla tiene exactamente sus roles: un firmante puntual de más obliga a enviarlo sin plantilla, repitiendo los firmantes fijos. Una lista aparte de firmantes adicionales, solo para `PARALLEL`, permitiría agregarlo sin que un `role` olvidado en `signers` deje de responder `400` ([ADR 0023](docs/adr/0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).
- **Lotes más grandes y operaciones sobre el lote completo.** Hoy un lote tiene hasta 100 documentos y 50 MB, cada documento repite sus datos y el lote no se cancela. Subir los PDFs aparte y enviar el lote con sus referencias, campos comunes como la plantilla o el vencimiento, y cancelar un lote cancelando cada documento que todavía se pueda ([ADR 0024](docs/adr/0024-recibir-un-lote-y-aceptar-sus-documentos-validos.md)).
- **Administración de clientes y claves.** Hoy los clientes y las personas de soporte se crean con una carga inicial. Agregar endpoints de soporte para crear clientes y emitir, rotar y revocar claves.
