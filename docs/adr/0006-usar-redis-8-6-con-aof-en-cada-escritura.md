# 0006. Usar Redis 8.6 con AOF y escritura a disco en cada comando

- Fecha: 2026-12-04
- Requisitos: "1. Recepción de documentos" y "Restricciones y qué evaluamos"

## Contexto

Desde que el dispatcher marca un trabajo como enviado en la outbox ([ADR 0004](0004-usar-tabla-outbox-para-cola-y-avisos.md)), Redis guarda la única copia de que ese trabajo falta: el dispatcher no lo vuelve a publicar y, si ningún worker lo leyó, no hay nada que reclamar ([ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md)). Si Redis lo pierde, el documento queda detenido sin que nadie lo note.

Redis trabaja en memoria y lleva los datos a disco según su configuración; la imagen oficial, sin configurar, solo toma instantáneas periódicas. La cola usa `XACKDEL` (desde Redis 8.2) e `IDMP` (desde Redis 8.6). Todo corre en una sola máquina con Docker.

## Opciones consideradas

**Persistencia** (qué se pierde si se cae la máquina)

1. **Instantáneas (RDB)**: una copia completa cada cierto número de cambios.
   - A favor: archivos compactos y reinicio rápido.
   - En contra: se pierde todo lo posterior a la última instantánea, que pueden ser minutos.
2. **AOF con `appendfsync everysec`**: registra cada escritura y la lleva a disco una vez por segundo.
   - A favor: casi no cuesta rendimiento.
   - En contra: una caída de la máquina pierde hasta un segundo de escrituras que Redis ya confirmó.
3. **AOF con `appendfsync always`**: lleva cada escritura a disco antes de responder.
   - A favor: lo que Redis confirmó está en disco.
   - En contra: una escritura a disco por comando limita el rendimiento.

**Versión**

1. **Redis 8.6** (febrero 2026): 10 meses publicada y 9 parches; trae `XACKDEL` e `IDMP`.
2. **Redis 8.8** (mayo 2026): 6 meses y 5 parches; agrega `XNACK`, que devuelve un mensaje a la cola de inmediato. Su último parche corrige datos escritos por 8.8.0 a 8.8.4 que otras versiones no podían leer.
3. **Redis 8.12** (noviembre 2026): la más reciente, todavía sin parches.

## Decisión

Usar Redis 8.6 con AOF y `appendfsync always`. Con `always`, Redis responde al `XADD` después de escribir en disco, así que el dispatcher solo marca como enviado lo que ya está guardado y no queda ningún tramo en que un trabajo exista solo en memoria. Con unos pocos comandos por trabajo de varios segundos, el costo de escribir en cada comando no se nota.

- `maxmemory` de 256 MB con `noeviction`: con la memoria llena, Redis rechaza el `XADD` en vez de borrar claves, y el trabajo espera en la outbox.
- `aof-use-rdb-preamble` queda en `yes`: Redis 8.6 advierte no usar `IDMP` con AOF si está en `no`.
- Imagen `redis:8.6.8`, fijada con el número de parche, y datos en un volumen montado en `/data`.

La 8.6 se prefiere por el criterio de madurez de la [ADR 0001](0001-usar-dotnet-10-lts.md): tiene lo que la cola necesita, más tiempo publicada y más parches, y sigue recibiendo parches de seguridad. La 8.8 solo agrega `XNACK`, que este diseño no usa.

## Consecuencias

- Ningún trabajo que Redis confirmó se pierde por una caída de Redis o de la máquina.
- Que Redis guarde en disco pasa a ser parte de la corrección: si se pierde su volumen sin perder PostgreSQL (por ejemplo, con `docker compose down -v` o al restaurar PostgreSQL desde un respaldo), los trabajos publicados y no terminados quedan detenidos. Se acepta; un reconciliador queda en "Qué haría con más tiempo".
- Redis corre en una sola instancia: si se cae, la cola se detiene hasta que vuelve, aunque la API sigue recibiendo documentos.
- 256 MB alcanzan para cientos de miles de mensajes pendientes, muy por encima de cualquier atraso esperado.
- La 8.6 dejará de recibir parches antes que la 8.8. Pasar a la 8.8 es una actualización menor, porque lee los datos de la 8.6.

## Cómo se verifica

- `docker-compose.yml` levanta `redis:8.6.8` con `--appendonly yes --appendfsync always --maxmemory 256mb --maxmemory-policy noeviction` y un volumen en `/data`.
- `docker compose kill redis` a mitad de un lote y al levantarlo de nuevo: no se pierde ningún trabajo.
- Con la memoria de Redis llena, la API sigue recibiendo y los trabajos esperan en la outbox hasta que hay espacio.

## Cuándo revisarla

- Si escribir en disco en cada comando limita el rendimiento: `everysec` más un reconciliador.
- Si se necesita alta disponibilidad: una réplica con Sentinel, sabiendo que la replicación es asíncrona y un cambio de nodo puede perder las últimas escrituras.
- Cuando Redis 8.6 deje de recibir parches de seguridad, o si hace falta `XNACK`: pasar a la siguiente versión soportada.
