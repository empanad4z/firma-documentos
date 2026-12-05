# 0017. Simular el proveedor de firma como un adaptador del worker

- Fecha: 2026-12-05
- Requisitos: "El problema" y "2. Firma"

## Contexto

El enunciado pide un proveedor de firma simulado que tarde entre 1 y 10 segundos por operación, y dice que el proceso de firma "es lento y no siempre está disponible". No hace falta una firma criptográfica real.

La [ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md) define cómo se toleran sus fallas: un límite de 20 s por llamada y 5 intentos, con esperas que se programan en la outbox. La [ADR 0013](0013-guardar-los-pdfs-en-un-volumen-local.md) define qué firma: el SHA-256 del PDF original, a cambio de un comprobante que se guarda en el firmante. La [ADR 0009](0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md) pone el proveedor detrás de un puerto de Application, para que pasar a uno real toque solo Infrastructure. Falta decidir dónde corre el simulador, qué contrato tiene ese puerto y cómo falla.

Las pruebas end-to-end necesitan un proveedor rápido y sin fallas, y las de integración, fallas que la prueba controla.

## Opciones consideradas

1. **Un adaptador dentro del worker**: una clase de Infrastructure que implementa el puerto, espera y falla según su configuración.
   - A favor: sin contenedor ni proyecto nuevo; las pruebas lo reemplazan por uno controlado; el worker trata sus fallas igual que las de un proveedor real.
   - En contra: no produce fallas de red ni se puede detener por separado; cambiar su configuración obliga a reiniciar el worker.
2. **Un servicio HTTP propio en el compose**, que el worker llama.
   - A favor: fallas de red reales; `docker compose stop` simula una caída del proveedor.
   - En contra: un proyecto, una imagen, un servicio y un cliente HTTP más, para simular algo que el enunciado no pide integrar.
3. **WireMock en el compose**, con demoras y fallas declaradas en JSON.
   - A favor: sin código propio para el simulador.
   - En contra: un contenedor más; respuestas fijas, así que el comprobante sería el mismo en cada firma; la simulación queda fuera de .NET y de las pruebas de integración.

## Decisión

Simular el proveedor con un adaptador dentro del worker (opción 1), porque cumple lo que el enunciado pide del proveedor, la demora y las fallas, sin piezas nuevas, y el puerto deja el cambio a uno real en Infrastructure.

**Puerto `ISigningProvider`**, en Application.

- Recibe un identificador de la solicitud, el SHA-256 del PDF original y el RUT y el nombre del firmante; devuelve un comprobante con su fecha. Firmar un hash y recibir el resultado es también como funciona la firma remota real, por ejemplo `signatures/signHash` de la [API del Cloud Signature Consortium](https://cloudsignatureconsortium.org/wp-content/uploads/2023/04/csc-api-v2.0.0.2.pdf) (versión 2, sección 11.10).
- El identificador de la solicitud es el del firmante, que no cambia entre reintentos, para que un proveedor real pueda descartar una solicitud repetida.
- Un proveedor no disponible lanza una excepción propia del puerto: es una falla transitoria y se reintenta. Superar el límite de 20 s cuenta igual; el límite lo aplica quien llama, no el adaptador.

**Adaptador `SimulatedSigningProvider`**, en Infrastructure. Solo lo registra el worker.

- Espera un tiempo al azar entre `SigningProvider__MinDelay` y `SigningProvider__MaxDelay`: 1 y 10 s por omisión.
- Falla con la probabilidad `SigningProvider__FailureRate`. En el compose es 0,1, para que la demo muestre reintentos. Las pruebas end-to-end usan 0 y una demora corta.
- El comprobante es `sim_` más 16 bytes aleatorios en base64url.

**Intentos agotados.** Cuando fallan los 5 intentos de la ADR 0005, el firmante y el documento pasan a `FAILED` con el motivo `SIGNING_PROVIDER_UNAVAILABLE`, que soporte puede reintentar. `PROCESSING_ERROR` queda para las fallas del worker o de la plataforma ([estados](../estados.md)).

## Consecuencias

- No hay contenedores nuevos, y las pruebas reemplazan el adaptador por uno que falla o se demora cuando la prueba lo pide.
- Pasar a un proveedor real es un adaptador nuevo, registrado en el worker en lugar del simulado. La cola, los reintentos y las reglas de estado no cambian.
- No se simulan fallas de red ni una caída que se pueda provocar con `docker compose stop`, y cambiar la tasa de fallas obliga a reiniciar el worker.
- En la demo, alrededor de una de cada diez firmas se reintenta, así que tarda 30 s o más.
- El comprobante no prueba nada: cualquiera puede escribir uno con el mismo formato. Se acepta porque la firma es simulada.

## Cómo se verifica

- Con un reloj de prueba y un proveedor que siempre falla, el trabajo se reprograma con esperas de 30 s, 1, 2 y 4 min, y la quinta falla deja al firmante y al documento en `FAILED` con `SIGNING_PROVIDER_UNAVAILABLE`.
- Un proveedor que no responde dentro del límite se reprograma, igual que uno que falla.
- El end-to-end completa documentos con una tasa de fallas de 0 y una demora corta.
- Con `docker compose up`, `docker compose logs worker` muestra reintentos de vez en cuando.

## Cuándo revisarla

- Al integrar un proveedor real: un adaptador nuevo, por ejemplo por HTTP y con sus credenciales, que envíe el identificador de la solicitud como clave de idempotencia. Si la firma pasa a ser PAdES, hay que revisar también las ADRs [0013](0013-guardar-los-pdfs-en-un-volumen-local.md) y [0014](0014-usar-pdfpig-para-validar-pdfs-y-generar-la-copia-firmada.md), porque cada firma se agrega sobre la anterior.
- Si hace falta probar fallas de red o caídas del proveedor sin reiniciar el worker: un servicio HTTP en el compose (opción 2).
- Si las caídas largas del proveedor agotan los intentos con frecuencia: un circuit breaker que pause el consumo, como dice la ADR 0005.
