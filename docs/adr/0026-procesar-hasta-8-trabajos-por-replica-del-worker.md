# 0026. Procesar hasta 8 trabajos a la vez en cada réplica del worker

- Fecha: 2026-12-06
- Requisitos: "2. Firma" y "Restricciones y qué evaluamos" (escalabilidad)

## Contexto

La [ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md) fija que cada réplica del worker procesa hasta 4 trabajos a la vez, y que dos réplicas dan 8, sobre las 6 firmas en curso de la hora punta (1 firma por segundo, con 5,5 s de promedio). Ese cálculo no deja margen:

- Un intento fallido del proveedor tarda lo mismo que uno exitoso, y en el compose falla 1 de cada 10. En la punta hay unos 6,1 trabajos en curso: las dos réplicas trabajan al 76 %, y la [simulación](../simulacion.md) las muestra buena parte del tiempo en su límite.
- Si una réplica cae, o se reinicia en un despliegue, quedan 4 lugares para 6 trabajos y la cola crece mientras dure la punta.

Un trabajo de firma pasa casi todo su tiempo esperando al proveedor, sin conexión a PostgreSQL ni el PDF en memoria: con 16 por réplica, la CPU de los workers no pasó del 10 %. Preparar un documento, en cambio, carga el PDF (hasta 10 MB) y lo lee con PdfPig, sin esperas.

El límite por réplica es además lo único que acota cuántas llamadas simultáneas recibe el proveedor: réplicas × límite.

## Opciones consideradas

1. **Mantener 4 por réplica y levantar 4 réplicas**:
   - A favor: una réplica caída se lleva menos trabajos.
   - En contra: el doble de contenedores, con su memoria y sus conexiones, para trabajos que casi solo esperan.
2. **8 por réplica, con 2 réplicas**:
   - A favor: una réplica sola cubre la punta; sin contenedores nuevos.
   - En contra: una réplica caída deja hasta 8 trabajos pendientes, y un lote de PDFs grandes puede poner hasta 8 en la memoria de una réplica.
3. **16 o más por réplica**:
   - A favor: absorbe el triple de la punta sin escalar.
   - En contra: no mejora la punta supuesta; duplica las llamadas simultáneas a un proveedor que puede estar degradado; con un lote de fin de mes, una réplica lee 16 PDFs a la vez en pocos núcleos; y réplicas × límite se acerca a las 100 conexiones de PostgreSQL al escalar.

## Decisión

Procesar hasta 8 trabajos a la vez en cada réplica (opción 2), configurable con `Worker__MaxConcurrentJobs`, porque es el menor valor con el que una réplica sola cubre la punta: el sistema la sigue atendiendo con una réplica caída o reiniciándose, sin contenedores nuevos. Reemplaza en parte a la ADR 0005; el resto de su consumo no cambia.

Para una carga mayor que la supuesta, escalar réplicas (`--scale worker=N`) o subir el valor, mirando el panel de la [simulación](../simulacion.md).

## Consecuencias

- En la punta, las dos réplicas trabajan a menos de la mitad de su capacidad y casi ningún trabajo espera.
- Una réplica caída deja hasta 8 mensajes pendientes, que otra reclama tras 60 s sin actividad, como antes. Un límite mayor no hace que se reclame un trabajo que sigue en curso: el worker solo lee tantos mensajes como lugares libres tiene, y la llamada al proveedor se corta a los 20 s.
- El proveedor puede recibir hasta 16 llamadas a la vez con dos réplicas. Si un proveedor real impone un límite menor, réplicas × este valor debe quedar bajo él.
- Cada réplica usa hasta 8 conexiones a PostgreSQL, solo mientras guarda: réplicas × 8, más los demás procesos, debe caber en las 100 de PostgreSQL ([operación](../operacion.md#configuración)).

## Cómo se verifica

- Experimento 1 de la [simulación](../simulacion.md): con la carga de la punta, las réplicas casi nunca llegan a su límite.
- Experimento 4: con un worker detenido, la otra réplica atiende sola la punta y la cola no crece.

## Cuándo revisarla

- Si la punta real supera 1 firma por segundo: una réplica deja de cubrirla sola y hay que sumar réplicas.
- Si el proveedor real limita las llamadas simultáneas.
- Si un lote de PDFs grandes agota la memoria del worker: darle a la preparación su propio límite.
