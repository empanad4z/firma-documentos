# 0024. Recibir un lote en una solicitud y aceptar sus documentos válidos

- Fecha: 2026-12-06
- Requisitos: "1. Recepción de documentos"

## Contexto

El enunciado pide que un cliente pueda enviar un lote de documentos en una sola solicitud y consultar cómo va ese lote. Los clientes envían a veces cientos de documentos en pocos minutos, por ejemplo los finiquitos de fin de mes, desde sus propios sistemas. Un documento solo ya se recibe con `POST /documents`: un multipart con el PDF y sus datos en JSON, validado en la API ([ADR 0011](0011-usar-minimal-apis-con-validacion-en-tres-niveles.md)), guardado en una transacción con su trabajo `document.prepare` ([ADR 0004](0004-usar-tabla-outbox-para-cola-y-avisos.md)) y protegido por `Idempotency-Key` ([ADR 0015](0015-usar-idempotency-key-en-las-operaciones-que-crean.md)). Con una plantilla, la combinación se revisa después de leerla ([ADR 0023](0023-guardar-plantillas-de-flujo-y-copiarlas-a-cada-documento.md)).

En un lote de cien documentos, lo probable es que alguno traiga un error: un RUT mal escrito, un archivo que no es PDF, un rol que no está en la plantilla. Hay que decidir qué pasa entonces con los demás.

## Opciones consideradas

1. **Todo o nada**: un documento inválido rechaza el lote completo con 400.
   - A favor: lo más simple; la respuesta es la de un documento, con los campos de cada error.
   - En contra: un RUT mal escrito detiene los otros 99 documentos hasta que el cliente lo corrija.
2. **Aceptación parcial**: se crean los documentos válidos y la respuesta informa los errores de los demás.
   - A favor: lo válido avanza; el cliente corrige y reenvía solo lo que falló.
   - En contra: el cliente debe revisar los errores aunque la respuesta sea exitosa, y la respuesta que guarda la idempotencia mezcla documentos creados y errores.
3. **Aceptar todo y fallar después**: cada documento inválido queda en `FAILED`.
   - En contra: un documento sin título o sin firmantes no se puede crear, así que igual hacen falta errores en la respuesta.

## Decisión

Aceptar los documentos válidos (opción 2), porque a fin de mes un error en un documento no debe atrasar a los demás, y el cliente puede corregir ese documento y reenviarlo solo.

- **Formato:** `POST /batches`, un multipart con una parte `batch`, un JSON `{"documents": […]}`, y una parte por PDF. Cada documento lleva los mismos campos que `POST /documents`, más `file`, el nombre de la parte con su PDF. Dos documentos pueden nombrar la misma parte, por ejemplo un mismo anexo para varios trabajadores; cada uno guarda su propia copia ([ADR 0013](0013-guardar-los-pdfs-en-un-volumen-local.md)). Cada documento puede usar una plantilla con su `templateId`.
- **Límites:** hasta 100 documentos y 50 MB por solicitud, con cada PDF de hasta 10 MB. Cien documentos son una página del listado ([ADR 0019](0019-paginar-los-listados-por-cursor.md)), así que los cientos de fin de mes caben en pocas solicitudes. 50 MB alcanzan para cien contratos de medio megabyte; con PDFs más grandes, el cliente arma lotes más chicos.
- **Errores de la solicitud:** si no es un multipart, si falta la parte `batch` o no es JSON, si `documents` está vacío o tiene más de 100 elementos, o si la solicitud pasa de 50 MB, responde 400 y no se crea nada.
- **Errores de un documento:** la forma de sus datos, su PDF (falta la parte, está vacío, pasa de 10 MB o no empieza con `%PDF-`) y su plantilla (no existe o los firmantes no calzan con sus roles) rechazan solo ese documento. Se nombran como en un 400, con su posición en el lote: `documents[1].signers[0].rut`, `documents[1].file`, `documents[1].templateId`. Un PDF ilegible lo detecta después el worker y deja ese documento en `FAILED` ([ADR 0014](0014-usar-pdfpig-para-validar-pdfs-y-generar-la-copia-firmada.md)), como en un envío individual.
- **Respuesta:** 202 con `Location: /batches/{id}` y el lote: `id`, `createdAt`, `documents` (los creados, cada uno con su `index` en el lote, su `id`, su estado y sus firmantes) y `errors` (los campos de los rechazados, vacío si no hay). Si ningún documento es válido, responde 400 con los mismos `errors` y no crea el lote.
- **Una transacción:** el lote, sus documentos con el id del lote, el historial, un trabajo `document.prepare` por documento y la clave de idempotencia. Los PDFs se guardan antes, como en un documento solo ([ADR 0013](0013-guardar-los-pdfs-en-un-volumen-local.md)).
- **Idempotencia:** `Idempotency-Key` con la operación `batches.create` ([ADR 0015](0015-usar-idempotency-key-en-las-operaciones-que-crean.md)). La huella combina, en orden, la de cada documento: el SHA-256 de su PDF y sus datos ya interpretados o, si no se pudieron interpretar, su JSON compacto con las claves ordenadas. Un reintento recibe el mismo 202, con los mismos errores. Para enviar los documentos corregidos se usa otro lote, con otra clave: la misma clave con otro contenido responde 422. Un 400 no consume la clave.

## Consecuencias

- Un error en un documento no atrasa a los demás.
- Un 202 no garantiza que se crearon todos los documentos: el cliente debe revisar `errors`.
- Los documentos de un lote son documentos como cualquier otro: se consultan, cancelan, firman y avisan uno por uno. El lote no se cancela entero.
- Un lote pone hasta 100 trabajos en la cola de una vez. Si eso atrasa a otros clientes, la [ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md) ya prevé un stream por cliente o prioridades.
- La API recibe hasta 50 MB por solicitud y los guarda en disco temporal mientras lee el multipart.

## Cómo se verifica

- Integración: un lote con un documento válido, uno con un RUT inválido, uno sin PDF y uno con un rol que no está en la plantilla responde 202 con un documento creado, su trabajo `document.prepare` y los errores de los otros tres por su posición.
- Integración: un lote sin documentos válidos responde 400 y no deja lote, documentos ni archivos; más de 100 documentos o más de 50 MB responden 400.
- Integración: la misma `Idempotency-Key` con el mismo lote responde lo mismo y deja un solo lote; con otro contenido, o usada antes en `POST /documents`, responde 422.
- La colección de Postman envía un lote con un documento inválido y comprueba la respuesta parcial.

## Cuándo revisarla

- Si los clientes necesitan lotes de más de 50 MB: subir los PDFs aparte, en partes o desde una URL de origen, y enviar el lote con sus referencias.
- Si los documentos de un lote repiten los mismos datos, como la plantilla o el vencimiento: campos comunes en el lote.
- Si los clientes necesitan detener un lote completo: cancelar el lote, cancelando cada documento que todavía se pueda.
