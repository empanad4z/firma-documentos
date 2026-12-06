# 0023. Guardar plantillas de flujo con roles y copiarlas a cada documento

- Fecha: 2026-12-06
- Requisitos: "3. Flujos y firmantes"

## Contexto

El enunciado pide que el cliente pueda guardar plantillas de flujo reutilizables, por ejemplo "Contrato laboral: trabajador → RR. HH. → gerente", y usarlas al enviar documentos. El ejemplo mezcla dos tipos de firmante: el trabajador cambia en cada contrato, mientras que RR. HH. y el gerente suelen ser las mismas personas. Hoy un flujo es el orden (`SEQUENTIAL` o `PARALLEL`) y la lista de firmantes, cada uno con RUT, nombre, correo y posición; el vencimiento es una fecha que el cliente envía con cada documento.

Un documento en curso no puede cambiar de flujo: sus firmantes ya pueden tener un token, y algunos ya pueden haber firmado ([ADR 0016](0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)). Una plantilla, en cambio, el cliente la corrige cuando cambia el gerente o el proceso. Lo transversal ya está decidido: `client_id` y el filtro `Tenant` en cada tabla con datos de un cliente ([ADR 0008](0008-aislar-clientes-con-filtro-global-de-ef-core.md)), `Idempotency-Key` en las operaciones que crean ([ADR 0015](0015-usar-idempotency-key-en-las-operaciones-que-crean.md)) y listados por cursor ([ADR 0019](0019-paginar-los-listados-por-cursor.md)).

## Opciones consideradas

Qué guarda la plantilla:

1. **Solo roles en orden**: los nombres de los roles; al enviar, el cliente indica la persona de cada uno.
   - A favor: lo más simple; ninguna persona queda guardada fuera de un documento.
   - En contra: el cliente repite a RR. HH. y al gerente en cada envío; la plantilla ahorra solo el orden.
2. **Roles en orden, cada uno con un firmante fijo opcional**: al enviar, el cliente indica solo los roles sin firmante fijo.
   - A favor: calza con el ejemplo, porque el cliente envía solo al trabajador; un rol fijo se puede cambiar en un envío puntual.
   - En contra: más reglas al combinar (un rol que falta, desconocido o repetido, un RUT repetido) y datos de personas guardados en la plantilla.
3. **Firmantes fijos completos**: la plantilla es una lista de personas.
   - A favor: el envío no lleva firmantes.
   - En contra: no sirve para el ejemplo, en que el trabajador cambia en cada contrato.

Qué pasa con los documentos enviados cuando la plantilla cambia:

- **Referencia**: el documento lee la plantilla vigente. En contra: editarla cambiaría documentos en curso, con tokens emitidos y firmas aplicadas.
- **Copia al enviar**: el documento copia el orden, los firmantes y los roles al recibirse. En contra: se sabe qué plantilla se usó, pero no con qué contenido.
- **Versiones**: cada cambio crea una versión inmutable y el documento apunta a la que usó. En contra: más tablas, reglas y pruebas, para una auditoría que hoy nadie pide.

## Decisión

Guardar roles en orden con un firmante fijo opcional (opción 2) y copiarlos al documento al enviarlo, porque así la plantilla ahorra lo que el ejemplo repite y un documento en curso nunca cambia por una edición de la plantilla.

- **Plantilla:** un nombre de hasta 200 caracteres, que no es único (se identifica por su id), el orden y de 1 a 10 roles en orden, el mismo máximo que los firmantes de un documento. Cada rol tiene un nombre de hasta 100 caracteres, único en la plantilla sin distinguir mayúsculas, y opcionalmente un firmante fijo, que se valida como en un documento. Dos roles no tienen el mismo RUT fijo. En `SEQUENTIAL`, el orden de los roles es el de firma.
- **Solo el flujo:** el título, la descripción, el tipo, los metadatos y el vencimiento se envían con cada documento.
- **Rutas** bajo `/templates`, solo para clientes: crear (`POST`, 201), listar por cursor (`GET`), leer, reemplazarla completa (`PUT`) y borrarla (`DELETE`, definitivo). La plantilla de otro cliente responde 404. Crear acepta `Idempotency-Key` con la operación `templates.create`; la respuesta que se repite es el 201 con la plantilla creada. Sin historial ni avisos: no es un documento.
- **Usar una plantilla:** `templateId` en los datos de `POST /documents`. El orden y las posiciones salen de la plantilla, así que no se envían `signingOrder` ni `position`; cada firmante enviado lleva el `role` que ocupa, sin distinguir mayúsculas. Un rol enviado reemplaza al firmante fijo, y un rol sin firmante fijo hay que enviarlo. Un rol desconocido, repetido o que falta, o un RUT repetido tras combinar, responden 400 con el campo (`signers[0].role`). Una plantilla que no existe o que es de otro cliente responde 400 en `templateId`, igual en ambos casos.
- **La combinación se revisa en Application**, porque necesita leer la plantilla, y responde 400 como la revisión de forma ([ADR 0011](0011-usar-minimal-apis-con-validacion-en-tres-niveles.md)). Ocurre después de buscar la clave de idempotencia: la huella es la de la solicitud con su `templateId`, no la del resultado de combinarla, así que un reintento recibe la misma respuesta aunque la plantilla haya cambiado entre medio.
- **Copia:** el documento guarda el id de la plantilla que usó, sin clave foránea, y cada firmante, el nombre de su rol. Quien reemplaza a un firmante hereda su rol. Sin plantilla, el rol es una etiqueta opcional.
- **Almacenamiento:** una tabla `templates` con `client_id` y el filtro `Tenant`, y los roles en una columna `jsonb`, porque siempre se leen y escriben con su plantilla y nada los referencia.

## Consecuencias

- El cliente envía un contrato laboral indicando solo al trabajador, y cambiar al gerente es un `PUT` de la plantilla.
- Un documento enviado con plantilla tiene exactamente los roles de la plantilla: no se le agrega un firmante que no ocupe uno de ellos, tampoco en `PARALLEL`, donde el orden no lo impediría. Un firmante adicional puntual obliga a enviar el documento sin plantilla, repitiendo los firmantes fijos.
- Una edición o un borrado de la plantilla nunca cambia un documento enviado; para corregir uno en curso se reemplaza al firmante.
- Un documento puede mostrar el id de una plantilla ya borrada, y no guarda con qué contenido de la plantilla se creó, salvo en sus propios firmantes.
- Si dos `PUT` llegan al mismo tiempo, gana el último, completo y sin mezclar los dos.
- La plantilla guarda el RUT, el nombre y el correo de los firmantes fijos: son datos del cliente, aislados igual que sus documentos.
- La validación de un envío con plantilla queda en dos lugares: la forma en la API y la combinación en Application.
- Los lotes podrán usar una plantilla por documento con el mismo `templateId`.

## Cómo se verifica

- Pruebas de dominio de la combinación: el orden de la plantilla, un rol fijo reemplazado, un rol que falta, desconocido o repetido, las mayúsculas y un RUT repetido.
- Integración: un documento enviado con plantilla tiene los firmantes en el orden de la plantilla, con sus roles, y editar o borrar la plantilla después no lo cambia.
- Integración: otro cliente recibe 404 al leer, reemplazar o borrar la plantilla, y 400 al usarla.
- Integración: la misma `Idempotency-Key` en `POST /templates` responde lo mismo y, con otro cuerpo, 422; un reintento de `POST /documents` con la misma clave responde lo mismo aunque la plantilla haya cambiado.
- La colección de Postman crea la plantilla del ejemplo y envía un documento indicando solo al trabajador.

## Cuándo revisarla

- Si el cliente o una auditoría necesitan saber con qué contenido de la plantilla se creó cada documento: plantillas versionadas.
- Si los flujos de un cliente tienen un plazo fijo que hoy repite en cada documento: un plazo de vencimiento por omisión en la plantilla.
- Si un cliente acumula tantas plantillas que las busca por nombre: un filtro por nombre en el listado.
- Si los clientes necesitan agregar un firmante puntual a un documento en paralelo sin dejar de usar la plantilla: una lista aparte de firmantes adicionales, solo para `PARALLEL`, para que un `role` olvidado en `signers` siga respondiendo 400 en vez de agregar un firmante. Queda fuera de esta entrega por tiempo.
