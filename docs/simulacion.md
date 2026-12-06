# Simulación de carga

Un generador que envía documentos sin parar, personas simuladas que los firman y un panel de Grafana con la carga de cada proceso, para ver cómo se comporta el sistema con distintos parámetros. Es una herramienta de demo: no es parte del sistema ni la ejecuta el CI.

## Levantar y detener

Con el sistema arriba ([README](../README.md#cómo-levantar)):

```sh
docker compose -f docker-compose.simulation.yml up -d     # simulador, Prometheus, cAdvisor, redis_exporter y Grafana
docker compose -f docker-compose.simulation.yml logs simulator   # las URLs del receptor con los avisos de cada cliente
docker compose -f docker-compose.simulation.yml down      # quita solo la simulación; el sistema sigue
```

El panel está en [`http://localhost:3000`](http://localhost:3000), sin usuario, y se actualiza cada 5 s. La simulación es un proyecto de Compose aparte (`firmadocs-simulation`) en la red del sistema: se enciende, cambia y apaga sin reiniciar el sistema, y no toca `docker-compose.yml` ni las pruebas end-to-end. Los documentos que crea quedan en la base; `docker compose down -v` los borra junto con el resto.

| Servicio | Qué hace |
|---|---|
| `simulator` | [k6](https://grafana.com/docs/k6/) con [`simulation/simulation.js`](../simulation/simulation.js): los clientes envían documentos y las personas los firman |
| `prometheus` | Guarda las métricas de los demás: las de k6 llegan por OTLP; las de cAdvisor y redis_exporter, cada 5 s |
| `cadvisor` | CPU y memoria de cada contenedor, una serie por réplica |
| `redis-exporter` | Largo del stream `signing:jobs`, mensajes pendientes del grupo y de cada consumidor, es decir, de cada réplica del worker |
| `grafana` | El panel; lee Prometheus y, con consultas SQL, PostgreSQL |

## Qué simula

- **Clientes.** Empresa Demo A y B, alternadas, envían `DOCS_PER_MINUTE` documentos por minuto con `POST /documents`: el PDF de [`postman/fixtures/valid.pdf`](../postman/fixtures/valid.pdf), de 1 a `MAX_SIGNERS` firmantes con RUT válidos y distintos, y en orden con probabilidad `SEQUENTIAL_RATE`.
- **Personas que firman.** `SIGNERS` personas, cada una en un ciclo: lista los documentos en `IN_PROGRESS` de cada cliente y, por cada firmante en `PENDING`, pide el token como el cliente y firma o, con probabilidad `REJECT_RATE`, rechaza; después espera `SIGNER_PAUSE` segundos. Los documentos se reparten entre las personas por su id, así que dos nunca piden el token del mismo firmante, que anularía el del otro ([ADR 0016](adr/0016-emitir-el-token-del-firmante-a-pedido-del-cliente.md)). Un `409` con `CONCURRENCY_CONFLICT`, porque el worker cambió el documento en ese momento, se repite hasta 3 veces, como lo haría un cliente ([ADR 0010](adr/0010-aplicar-las-transiciones-en-el-agregado-documento.md)).
- **Avisos.** Al empezar, registra para cada cliente una URL del receptor de la demo, así que el notifier también trabaja; el log del simulador muestra dónde verlos.

Con los valores por omisión llegan unas 60 firmas por minuto, la hora punta de 1 firma por segundo que asume el [README](../README.md#supuestos).

## Parámetros

Los de la simulación se cambian al levantarla; `up -d` recrea solo los servicios cuyo valor cambió, y el simulador empieza de nuevo con los valores nuevos:

```sh
DOCS_PER_MINUTE=90 SIGNERS=8 docker compose -f docker-compose.simulation.yml up -d
```

| Variable | Por omisión | Qué define |
|---|---|---|
| `DOCS_PER_MINUTE` | `30` | Documentos que llegan por minuto, entre los dos clientes; `0` no envía |
| `MAX_SIGNERS` | `3` | Cada documento lleva de 1 a este número de firmantes (hasta 10) |
| `SEQUENTIAL_RATE` | `0.5` | Fracción de documentos en orden; el resto, en paralelo |
| `SIGNERS` | `4` | Personas firmando a la vez |
| `SIGNER_PAUSE` | `2` | Segundos que cada persona espera después de cada firma: entre todas firman a lo más `SIGNERS / SIGNER_PAUSE` por segundo |
| `REJECT_RATE` | `0.05` | Fracción de firmantes que rechazan, lo que deja el documento en `REJECTED` |
| `DURATION` | `24h` | Cuánto corre el simulador |
| `GRAFANA_PORT` | `3000` | Puerto del panel en esta máquina |

Los del sistema se cambian en el compose principal ([Operación](operacion.md#configuración)). `up -d` sin `--scale` vuelve a dos workers, así que conviene repetirlo:

```sh
docker compose up -d --scale worker=4                                        # más réplicas del worker
WORKER_MAX_CONCURRENT_JOBS=16 docker compose up -d --scale worker=2          # más trabajos a la vez en cada réplica
SIGNING_PROVIDER_FAILURE_RATE=0.5 docker compose up -d --scale worker=2      # un proveedor de firma más inestable
```

## El panel

| Fila | Panel | Fuente | Qué muestra |
|---|---|---|---|
| Ahora | Documentos y firmantes por estado | PostgreSQL | Cuántos hay en cada estado de [estados](estados.md); `SIGNING` son firmas pedidas que el worker aún no aplica |
| Ahora | Outbox | PostgreSQL | Trabajos por publicar, reprogramados tras una falla del proveedor y en Redis; avisos por enviar y fallidos ([ADR 0004](adr/0004-usar-tabla-outbox-para-cola-y-avisos.md)) |
| Ahora | Errores (k6) | k6 | Respuestas de la API distintas de la esperada, después de repetir los conflictos de concurrencia; deberían ser 0, y el log del simulador muestra cada una |
| Flujo | Eventos por minuto | PostgreSQL | Documentos recibidos, firmas pedidas y aplicadas, completados y rechazados, desde el historial |
| Flujo | Tiempo de firma | PostgreSQL | p50 y p95 desde que el firmante pide firmar hasta que se aplica: espera en la cola, la firma del proveedor y los reintentos |
| Cola de trabajos | Trabajos en `signing:jobs` | Redis | Los que esperan un worker y los que están en curso ([ADR 0005](adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)) |
| Cola de trabajos | Trabajos en curso por réplica | Redis y cAdvisor | Cuántos tiene cada réplica del worker, que toma hasta `WORKER_MAX_CONCURRENT_JOBS` a la vez (línea roja): una réplica pegada a la línea está saturada |
| Procesos | CPU y memoria por contenedor | cAdvisor | Cada proceso del sistema y cada réplica: API, workers, dispatcher, notifier, PostgreSQL y Redis |
| Simulador | Solicitudes por segundo y latencia p95 | k6 | Lo que el simulador pide a la API, por ruta, y cuánto tarda en responder |

Cada panel tiene una descripción en su ícono ⓘ. La línea roja de los trabajos en curso es el valor de «Trabajos por réplica del worker», arriba del panel (8): si se cambia `WORKER_MAX_CONCURRENT_JOBS`, escribir ahí el mismo valor. El consumidor de cada worker en Redis es el hostname de su contenedor, su ID corto; el panel lo cruza con el nombre que da cAdvisor.

## Experimentos

1. **Hora punta del README** (valores por omisión). Entre las dos réplicas hay unos 6 trabajos en curso; casi nunca llegan a su límite de 8 y la cola casi no acumula, así que una réplica podría atender sola la punta ([ADR 0026](adr/0026-procesar-hasta-8-trabajos-por-replica-del-worker.md)). Con `WORKER_MAX_CONCURRENT_JOBS=4`, el valor anterior, pasan entre un tercio y la mitad del tiempo en su límite. El p50 del tiempo de firma queda cerca de los 5,5 s promedio del proveedor, y el p95 sube a decenas de segundos por los reintentos de las fallas (1 de cada 10, con 30 s de espera la primera vez).
2. **Saturar y escalar.** `DOCS_PER_MINUTE=90 SIGNERS=8` pide unas 3 firmas por segundo, que necesitan unos 17 trabajos en curso: cada réplica se queda en 8, esperan decenas de trabajos, el p50 del tiempo de firma sube de unos 6 a 10 s y se acumulan documentos en `RECEIVED`, porque prepararlos usa la misma cola. Con `docker compose up -d --scale worker=3`, la réplica nueva aparece en los paneles y la cola baja a cero en un minuto. También alcanza con más trabajos por réplica en vez de más réplicas: con `WORKER_MAX_CONCURRENT_JOBS=16 docker compose up -d --scale worker=2` (y 16 en «Trabajos por réplica del worker»), cada réplica promedia unos 8 trabajos con picos en 16, casi ninguno espera un worker y la CPU de los workers no pasa del 10 %, porque cada trabajo pasa casi todo su tiempo esperando al proveedor.
3. **Proveedor inestable.** Con `SIGNING_PROVIDER_FAILURE_RATE=0.5` crecen los trabajos reprogramados y el p95 del tiempo de firma llega a unos 4 minutos. Los trabajos en curso suben de 6 a unos 9, porque cada intento fallido ocupa al worker lo mismo que uno exitoso, pero caben en los 16 lugares de las dos réplicas y la cola no crece. En unos minutos aparecen documentos en `FAILED` con `SIGNING_PROVIDER_UNAVAILABLE`, al agotar los 5 intentos.
4. **Un worker que se cae.** `docker kill firmadocs-worker-1` lo detiene a mitad de sus firmas, y Docker no lo reinicia porque se detuvo a mano. Sus mensajes quedan pendientes y el panel los muestra con el ID del contenedor y «sin contenedor»; la otra réplica los reclama después de 60 s sin actividad, en cerca de un minuto y medio ([ADR 0005](adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)), y atiende sola la punta: la cola no crece y la réplica llega a su límite de 8 solo de vez en cuando ([ADR 0026](adr/0026-procesar-hasta-8-trabajos-por-replica-del-worker.md)). `docker start firmadocs-worker-1` lo devuelve.
5. **Redis caído.** Con `docker compose stop redis`, la API sigue recibiendo, los trabajos se acumulan en la outbox como «por publicar» y las firmas se detienen; `docker compose start redis` los publica y el sistema se pone al día ([ADR 0004](adr/0004-usar-tabla-outbox-para-cola-y-avisos.md)).

## Límites

- **Solo para la demo.** Grafana no pide usuario y lee PostgreSQL con el usuario de la aplicación; cAdvisor corre con privilegios para leer los contenedores.
- **Las cifras son relativas.** El simulador, el monitoreo y el sistema comparten la máquina, así que esto no mide la capacidad de un servidor: muestra cómo responde el sistema cuando cambian la carga o los parámetros.
- **Las métricas se miden desde fuera.** Salen de Redis, PostgreSQL y Docker; los procesos no exponen métricas propias, que llegarían con OpenTelemetry ([Qué haría con más tiempo](../README.md#qué-haría-con-más-tiempo)).
