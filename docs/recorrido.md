# Recorrido

Flujo principal de la API en Swagger UI, capturado el 6 de diciembre de 2026 con el sistema levantado con `docker compose up`. Un contrato con dos firmantes en orden recorre todo el flujo: llega, el worker lo prepara, firman los dos, el cliente se entera por webhook y descarga el PDF firmado. En el camino aparecen dos reglas: el `409` cuando un firmante se adelanta y el `404` cuando otro cliente pide el documento.

Swagger UI queda a la izquierda y, a la derecha, el receptor de avisos de la demo (`http://localhost:8081`), que muestra cada aviso que llega:

![Swagger UI a la izquierda y el receptor de avisos a la derecha, con los cuatro avisos del flujo](recorrido/00-pantalla.png)

Para levantar el sistema, ver el [README](../README.md#cómo-levantar). La [guía de uso](guia-de-uso.md) cubre las demás operaciones: plantillas, lotes, listados, rechazo, cancelación y soporte.

## 1. Los procesos

`docker compose ps` muestra la API, PostgreSQL, Redis, el dispatcher, el notifier, el receptor de avisos y dos réplicas del worker, todos `healthy`.

![docker compose ps con los ocho contenedores healthy](recorrido/01-procesos.png)

## 2. Registrar la URL de avisos

Como Empresa Demo A, `PUT /webhook` registra la URL del receptor. La respuesta trae el secreto `whsec_…` con que se firma cada aviso ([ADR 0020](adr/0020-avisar-al-cliente-con-webhooks-firmados.md)).

![PUT /webhook responde 200 con la URL y el secreto](recorrido/02-webhook.png)

## 3. Enviar el contrato

`POST /documents` envía el PDF con dos firmantes en orden: Ana Rojas en la posición 1 y Recursos Humanos en la 2. La API responde `202` de inmediato, con el documento en `RECEIVED`, y deja el trabajo de prepararlo en la outbox, en la misma transacción ([ADR 0004](adr/0004-usar-tabla-outbox-para-cola-y-avisos.md)).

![POST /documents responde 202 con el documento en RECEIVED y los dos firmantes en WAITING](recorrido/03-enviar.png)

## 4. El worker lo prepara

Segundos después, `GET /documents/{id}` muestra el documento en `IN_PROGRESS`: el dispatcher publicó el trabajo en Redis y un worker validó el PDF. Ana queda en `PENDING`, habilitada para firmar.

![GET /documents/{id} con el documento en IN_PROGRESS y Ana en PENDING](recorrido/04-preparado.png)

Al mismo tiempo llega el primer aviso, `document.status_changed`, firmado según Standard Webhooks con los headers `Webhook-Id`, `Webhook-Signature` y `Webhook-Timestamp`.

![Aviso document.status_changed de RECEIVED a IN_PROGRESS con sus headers de firma](recorrido/04-aviso-firmado.png)

## 5. El token del firmante

`POST /documents/{documentId}/signers/{signerId}/token` emite el token de Ana (`fds_…`), que vence en un día; lo mismo para Recursos Humanos. En la demo, el token también llega al buzón simulado (`GET /demo/mailbox`).

![POST …/token responde 200 con el token de Ana y su vencimiento](recorrido/05-token.png)

## 6. El orden se respeta

Con el token de Recursos Humanos, `POST /signer/sign` antes que Ana responde `409` con `code: INVALID_SIGNER_STATE` y el motivo en `detail`. La regla vive en el agregado `Document`, no en el endpoint ([ADR 0010](adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md)).

![POST /signer/sign responde 409 INVALID_SIGNER_STATE: el firmante está en WAITING](recorrido/06-orden.png)

## 7. Firman Ana y Recursos Humanos

Con el token de Ana, `POST /signer/sign` responde `202` con la firmante en `SIGNING`: la firma la aplica después un worker, con el proveedor simulado. Recursos Humanos firma igual cuando la firma de Ana queda aplicada.

![POST /signer/sign responde 202 con Ana en SIGNING](recorrido/07-firma.png)

El receptor recibe un `signature.applied` por cada firma y, con la segunda, el `document.status_changed` a `COMPLETED`. Son cuatro avisos en total, contando el de `IN_PROGRESS`.

![Receptor con los cuatro avisos; el último, document.status_changed a COMPLETED](recorrido/07-avisos.png)

## 8. Descargar el documento firmado

`GET /documents/{id}/signed` descarga el PDF firmado: las páginas del original y, al final, la hoja de firmas con cada firmante, cuándo firmó, el comprobante del proveedor y el SHA-256 del original. Antes de `COMPLETED`, la misma ruta responde `409` ([ADR 0013](adr/0013-guardar-los-pdfs-en-un-volumen-local.md)).

![Última página del PDF firmado: la hoja de firmas con los dos firmantes](recorrido/08-hoja-de-firmas.png)

## 9. Aislamiento entre clientes

Con la clave de Empresa Demo B, el mismo `GET /documents/{id}` responde `404`: el filtro por cliente oculta el documento sin revelar que existe ([ADR 0008](adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md)).

![GET /documents/{id} con la clave de Empresa Demo B responde 404 Document not found](recorrido/09-aislamiento.png)
