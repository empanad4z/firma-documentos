# 0021. Enviar los avisos desde un proceso propio

- Fecha: 2026-12-05
- Requisitos: "4. Avisos al cliente" y "Restricciones y qué evaluamos"

## Contexto

La [ADR 0020](0020-avisar-al-cliente-con-webhooks-firmados.md) decide qué se avisa al cliente y cómo. Falta decidir qué proceso envía los avisos y cómo reparte sus envíos entre los clientes.

La [ADR 0002](0002-separar-api-worker-y-dispatcher.md) los deja en el dispatcher, junto con la publicación de trabajos y el vencimiento, y anota moverlos a su propio proceso si necesitan escalar distinto. Su volumen es varias veces el de los documentos: uno con dos firmantes que se completa genera cuatro avisos (`IN_PROGRESS`, dos `signature.applied` y `COMPLETED`), y el enunciado anticipa cientos de documentos en pocos minutos a fin de mes. Además, son el único trabajo que se conecta a servidores que la plataforma no controla, que pueden tardar, no responder o responder cualquier cosa; y la URL lenta de un cliente no debería atrasar los avisos de los demás.

La [ADR 0004](0004-usar-tabla-outbox-para-cola-y-avisos.md) pide reservar cada aviso por un tiempo antes de enviarlo, para no mantener filas bloqueadas mientras se espera la respuesta, pero no dice cuántos se reservan ni cuántos se envían a la vez.

## Opciones consideradas

1. **En el dispatcher**, como un ciclo más, según la ADR 0002.
   - A favor: ningún proceso nuevo.
   - En contra: en .NET, una excepción no capturada en un servicio en segundo plano detiene por omisión todo el proceso, así que un error o una falta de memoria al enviar detiene también la publicación de trabajos y el vencimiento. Escalar los envíos escala también esos trabajos, y un proceso con acceso a Redis queda conectándose a URLs que eligen los clientes.
2. **En el worker.**
   - A favor: ya corre con varias réplicas.
   - En contra: sus réplicas se dimensionan por las firmas, y una falla al enviar detiene también la firma.
3. **Un proceso propio, `notifier`.**
   - A favor: una falla al enviar no detiene ningún otro trabajo, los envíos escalan solos y el proceso solo necesita PostgreSQL.
   - En contra: un proyecto, una imagen y un contenedor más.

## Decisión

Enviar los avisos desde un proceso `notifier` propio (opción 3), porque lo que falle al conectarse a las URLs de los clientes no detiene la firma ni el vencimiento, y los envíos escalan sin multiplicar los otros trabajos.

- **Proceso:** los avisos los envía `notifier` (`FirmaDocs.Notifier`), un ejecutable aparte de los de la ADR 0002. Esto reemplaza en parte a esa ADR y a la ADR 0004, que dejaban los avisos en el dispatcher, y a la tabla de ejecutables de la [ADR 0009](0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md). Solo usa PostgreSQL: lee los avisos de la outbox y registra cada resultado, sin la conexión ni la contraseña de Redis. Corre con una réplica y escala con `--scale notifier=N`, porque cada réplica reserva avisos distintos. Como el worker y el dispatcher, no expone HTTP y su salud es el archivo de latido. En el compose está en una red propia, solo con PostgreSQL y el receptor de avisos de la demo: no llega a Redis ni a la API.
- **Envíos simultáneos:** cada réplica de notifier envía hasta `Webhooks__MaxConcurrency` avisos a la vez (8 por omisión). Ningún envío mantiene una transacción abierta ni una fila bloqueada mientras espera la respuesta.
- **Por cliente:** de esos envíos, cada réplica dedica a un mismo cliente hasta `Webhooks__MaxConcurrencyPerClient` (2 por omisión), así que un cliente cuya URL tarda deja libres los otros 6 para los demás. Como cada envío espera su respuesta antes de liberar el cupo, si el servidor del cliente se pone lento, los envíos a él se espacian solos. El límite es de cada réplica, no global: con N réplicas, un cliente recibe hasta 2N avisos a la vez. Uno global obligaría a distinguir en la outbox los avisos que se están enviando de los que esperan un reintento, y a que las réplicas reserven de a una.
- **Reserva** (concreta la de la ADR 0004): notifier toma con `FOR UPDATE SKIP LOCKED` solo tantos avisos pendientes como envíos libres tenga, sin pasar el límite de cada cliente: si los primeros de la fila son de un cliente que ya lo alcanzó, toma los siguientes de otros clientes. Corre su próximo intento un minuto, cuenta el intento y confirma. Recién después los envía, fuera de la transacción, y registra el resultado. Como cada aviso reservado empieza a enviarse de inmediato, el minuto supera el límite de 15 s de la ADR 0020 y la reserva no vence con el envío en curso. Si notifier cae mientras envía, el aviso vuelve a estar disponible cuando vence la reserva.

## Consecuencias

- Una falla al enviar avisos, aunque bote el proceso, detiene solo a notifier: los trabajos se siguen publicando, los documentos se siguen firmando y venciendo, y los avisos esperan en la outbox hasta que vuelve.
- Los avisos escalan aparte, sin multiplicar la publicación de trabajos ni el vencimiento.
- Hay un proyecto, una imagen y un contenedor más que construir y operar.
- Un cliente cuya URL tarda atrasa sobre todo sus propios avisos. Si vencen 400 documentos suyos a la vez y su URL no responde, cada ronda de intentos le toma unos 50 minutos (400 ÷ 2 × 15 s), mientras los demás clientes siguen usando 6 de los 8 envíos; sin el límite por cliente, esa ráfaga ocuparía los 8 unos 12 minutos por ronda. Que notifier sea un proceso propio evita, además, que atrase la firma o el vencimiento.
- Varios clientes lentos a la vez sí pueden ocupar todos los envíos de una réplica: cuatro, con 2 envíos cada uno.
- El límite por cliente también frena a uno rápido: si su URL responde en 200 ms, recibe hasta unos 600 avisos por minuto por réplica.

## Cómo se verifica

- Pruebas de integración: una reserva vencida se vuelve a enviar con el mismo `webhook-id`; dos notifiers no envían el mismo aviso a la vez; con todos los envíos simultáneos ocupados, notifier no reserva más avisos; con 2 envíos en curso a un cliente cuya URL no responde, notifier reserva y envía el aviso de otro cliente, y el tercero del primero espera a que termine uno de sus envíos.
- `docker-compose.yml` define el servicio `notifier`, que arranca después de `migrations`, recibe solo la conexión a PostgreSQL y está en una red sin Redis. El end-to-end levanta el sistema con `--wait`, así que falla si notifier no queda sano.
- Con `docker compose stop notifier`, los documentos se siguen preparando y firmando; al levantarlo, se envían los avisos pendientes.

## Cuándo revisarla

- Si varios clientes lentos a la vez ocupan los envíos: más réplicas o, si no alcanza, pausar unos minutos a un cliente cuyos últimos envíos fallaron, sin gastar sus intentos (*circuit breaker*).
- Si con varias réplicas el servidor de un cliente recibe más avisos a la vez de los que soporta: un límite por cliente global, con un estado para los avisos que se están enviando.
