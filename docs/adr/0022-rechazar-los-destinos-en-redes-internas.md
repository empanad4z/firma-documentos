# 0022. Rechazar los destinos en redes internas al enviar un aviso

- Fecha: 2026-12-05
- Requisitos: "4. Avisos al cliente" y "Restricciones y qué evaluamos"

## Contexto

La URL de avisos la elige el cliente ([ADR 0020](0020-avisar-al-cliente-con-webhooks-firmados.md)) y notifier se conecta a ella ([ADR 0021](0021-enviar-los-avisos-desde-un-proceso-propio.md)). Un cliente podría registrar `http://db:5432` o la dirección de metadatos de una nube (`169.254.169.254`) y usar a ese proceso para llegar a servicios internos (SSRF). En el compose, notifier comparte red con PostgreSQL; en otro despliegue, podría llegar a más servicios internos.

## Opciones consideradas

1. **Validar solo el formato de la URL.**
   - En contra: no impide apuntar a servicios internos.
2. **Revisar la dirección IP al conectar** y rechazar las de redes internas.
   - A favor: no depende del despliegue. Como se revisa la IP ya resuelta, tampoco pasa un nombre que cambia de IP después de registrado (*DNS rebinding*).
   - En contra: la demo, cuyo receptor de avisos está en la red interna del compose, necesita desactivarlo.
3. **Un proxy de salida que filtre las conexiones**, como [smokescreen](https://github.com/stripe/smokescreen), que recomienda la especificación de Standard Webhooks.
   - A favor: saca al proceso que envía de la red interna.
   - En contra: otro servicio que configurar y operar.

## Decisión

Revisar la IP al conectar (opción 2), porque así el proceso que envía no sirve para llegar a servicios internos, sin un proxy que operar.

- **Destinos rechazados:** al conectar, notifier revisa la IP a la que resolvió el nombre y rechaza las de loopback, redes privadas, link-local (donde está `169.254.169.254`), la red compartida de los operadores (`100.64.0.0/10`), multicast y las no especificadas, en IPv4 y en IPv6.
- **Sin reintentos:** un destino rechazado no cambia al reintentar, así que el aviso queda fallido de inmediato, sin gastar los intentos de la ADR 0020.
- **Demo:** `Webhooks__AllowPrivateNetworks=true` desactiva la revisión; solo el compose de demo lo usa, porque su receptor de avisos está en la red interna. Ahí, la red propia de notifier (ADR 0021) sigue impidiendo que llegue a Redis y a la API.

## Consecuencias

- Un cliente no puede usar los avisos para llegar a la base, a otros servicios internos ni a los metadatos de la nube, aunque registre un nombre que después cambie de IP.
- Un cliente cuyo receptor está en una red privada no puede recibir avisos.
- En la demo, la revisión está desactivada y la única barrera es la red propia de notifier.

## Cómo se verifica

- Pruebas de integración: `127.0.0.1`, `10.0.0.1`, `169.254.169.254` y `::1` se rechazan sin reintentos.

## Cuándo revisarla

- Si notifier necesita compartir red con más servicios internos, o hay que limitar los destinos por dominio: un proxy de salida.
