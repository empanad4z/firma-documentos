# 0013. Guardar los PDFs en un volumen local y generar la copia firmada al completar el documento

- Fecha: 2026-12-05
- Requisitos: "Contexto y objetivo" (Stack), "1. Recepción de documentos" y "2. Firma"

## Contexto

El enunciado pide elegir y justificar el almacenamiento. Cada documento trae un PDF, y en hora punta llegan cientos en pocos minutos. Todo se levanta con un solo comando, sin servicios pagados ni nube.

Sobre la firma, el enunciado dice que "el documento firmado debe poder descargarse", pero también que no hace falta una firma criptográfica real: el proveedor es simulado y tarda entre 1 y 10 segundos por operación. No dice si se puede descargar un documento firmado a medias.

La [ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md) supone que cada firma guarda una nueva versión del PDF y que, si dos firmas en paralelo chocan, la segunda se repite sobre la versión nueva. Eso obliga a versionar los archivos, a repetir llamadas al proveedor y a resolver carreras por el mismo archivo.

El archivo y la base de datos no comparten transacción. Si se escribe el PDF y luego falla el guardado en la base, el archivo queda sin ninguna fila que lo referencie: un huérfano.

## Opciones consideradas

**Dónde guardar los PDFs**

1. **Volumen local de Docker**, detrás de una interfaz de almacenamiento.
   - A favor: sin contenedores nuevos; simple de operar y de probar.
   - En contra: sirve para una sola máquina; sin respaldos propios.
2. **MinIO** en el compose, compatible con S3.
   - A favor: la misma API que S3; sirve para varias máquinas.
   - En contra: un contenedor, credenciales y un cliente más, para un sistema que corre en una sola máquina.
3. **PostgreSQL** (`bytea`).
   - A favor: el archivo y su fila se guardan en la misma transacción, así que no hay huérfanos.
   - En contra: la base crece con archivos de hasta 10 MB, lo que encarece respaldos y réplicas, y cada lectura pasa por ella.

**Qué se escribe al firmar**

1. **Una versión del PDF por firma**, cada una sobre la anterior, como en una firma real.
   - A favor: se puede descargar el documento firmado a medias, y cada firmante ve las firmas anteriores.
   - En contra: si dos firmas en paralelo chocan, una vuelve a llamar al proveedor; hay carreras por el archivo; hasta 11 archivos de hasta 10 MB por documento.
2. **Firmar siempre el original y generar una sola copia firmada al completar el documento.**
   - A favor: si dos firmas chocan, una repite solo el guardado en la base; después de recibir, se escribe un solo archivo.
   - En contra: no hay documento firmado a medias.
3. **Generar el PDF firmado al descargarlo**, a partir del original y de las firmas guardadas.
   - A favor: no se escribe nada después de recibir, y sirve también a mitad del flujo.
   - En contra: la API tendría que leer y escribir un PDF en cada descarga, y el mismo documento podría salir distinto si cambia el código que lo genera.

## Decisión

**Guardar los PDFs en un volumen local** (opción 1), detrás de la interfaz `IDocumentStorage`. Cumple con un solo comando y sin servicios adicionales, y la interfaz permite pasar más adelante a un volumen compartido o a un almacenamiento tipo S3 cambiando solo su implementación.

- **Archivos inmutables.** Cada archivo se escribe una vez y nunca se sobrescribe. Primero se escribe en un archivo temporal y después se renombra, para que nunca quede un archivo a medio escribir con su nombre definitivo.
- **Ruta armada con identificadores:** `{clientId}/{documentId}/{fileId}.pdf`, con un `fileId` nuevo para cada archivo. Nunca se usa el nombre que envía el cliente. La base guarda cuál es el original y cuál la copia firmada. Si un guardado falla y se reintenta, el archivo nuevo no choca con el que quedó huérfano.
- **Tamaño máximo de 10 MB** por PDF. La base guarda el SHA-256 y el tamaño de cada archivo.
- **Primero el archivo, después la base.** En el orden inverso, una caída entre los dos pasos dejaría un documento que apunta a un archivo inexistente, y el cliente lo vería. En este orden, una caída deja como mucho un huérfano, que nadie ve.

**Firmar siempre el PDF original y generar una sola copia firmada al completar el documento** (opción 2). Esto reemplaza lo que la [ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md) dice sobre las versiones del PDF:

- El proveedor simulado firma el SHA-256 del original y devuelve un comprobante, que se guarda en el firmante.
- Si dos firmas en paralelo chocan, la que guarda después repite solo el guardado en la base, sin volver a llamar al proveedor, porque el original no cambió.
- La firma que completa el documento genera la copia firmada antes de guardarse: el original con una hoja final que lista, por firmante, su nombre, su RUT, la fecha y el comprobante, junto con el SHA-256 del original. Así, todo documento en `COMPLETED` tiene su copia firmada. La columna `Version` ([ADR 0010](0010-aplicar-las-transiciones-en-el-agregado-documento.md)) asegura que la genere una sola firma.

En la práctica, cada firma se agrega sobre la anterior, pero el enunciado dice que no hace falta una firma real, y no pide descargar un documento firmado a medias. Con el plazo de la entrega, versionar por firma suma carreras, llamadas repetidas al proveedor y espacio, sin cambiar lo que el enunciado pide. Si hiciera falta el documento firmado a medias, se podría generar al descargarlo (opción 3); no se implementa.

## Consecuencias

- Después de recibir, cada documento escribe a lo más un archivo más, y ninguna firma vuelve a llamar al proveedor por un choque.
- No hay documento firmado a medias. Mientras tanto, el detalle del documento muestra quién firmó y quién falta.
- Los huérfanos se aceptan: nadie los ve desde la API y solo ocupan espacio. Borrarlos queda en "Qué haría con más tiempo" del README, junto con las versiones por firma.
- Un volumen local sirve para una sola máquina y no tiene respaldos: si se pierde, se pierden los PDFs. Pasar a un almacenamiento tipo S3 con respaldos también queda en "Qué haría con más tiempo".

## Cómo se verifica

- Al recibir un documento, su PDF queda en `{clientId}/{documentId}/`, y el SHA-256 y el tamaño guardados en la base coinciden con el archivo.
- Un PDF de más de 10 MB responde 400.
- End-to-end: al completarse un documento, su copia firmada se puede descargar y tiene una página más que el original.

## Cuándo revisarla

- Si el sistema corre en más de una máquina: un volumen compartido o un almacenamiento tipo S3.
- Si un cliente necesita el documento firmado a medias: generarlo al descargarlo, o versionar por firma.
- Si la firma pasa a ser criptográfica real (PAdES): cada firma se agrega sobre la anterior, así que hacen falta versiones por firma.
- Si los huérfanos ocupan un espacio relevante: una limpieza periódica en el dispatcher.
