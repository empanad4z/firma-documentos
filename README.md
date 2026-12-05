# API de firma de documentos

Servicio backend que recibe documentos PDF para firma, los procesa de forma asíncrona mediante una cola en Redis y permite administrarlos.

**Estado:** en diseño.

## Cómo levantar

_Pendiente._

## Cómo usar

_Pendiente._

## Arquitectura

### Vista de despliegue

Contenedores y volúmenes que levanta `docker compose`, y quién inicia cada comunicación.

![Vista de despliegue](docs/arquitectura/vista-despliegue.svg)

### Vista lógica

Componentes de código, sus interfaces y el ejecutable que los contiene.

![Vista lógica](docs/arquitectura/vista-logica.svg)

### Estructura del código

```text
src/
  FirmaDocs.Domain/          agregado Documento, reglas de estado y eventos
  FirmaDocs.Application/     casos de uso y puertos
  FirmaDocs.Infrastructure/  PostgreSQL, Redis, almacenamiento, proveedor simulado y avisos
  FirmaDocs.Api/             ejecutable: endpoints HTTP
  FirmaDocs.Worker/          ejecutable: consume la cola y firma
  FirmaDocs.Dispatcher/      ejecutable: publica trabajos, envía avisos y detecta vencimientos
tests/
  FirmaDocs.Domain.Tests/    pruebas del dominio, sin Docker
```

Las dependencias apuntan hacia el dominio: Domain no depende de nada, Application depende de Domain e Infrastructure implementa los puertos de Application ([ADR 0009](docs/adr/0009-organizar-el-codigo-en-dominio-aplicacion-e-infraestructura.md)).

## Decisiones

Las decisiones de arquitectura se registran como ADRs en [`docs/adr/`](docs/adr/README.md).

## Supuestos

Puntos que el enunciado no especifica, con el valor que se asumió:

- **Hora punta de firmas: 1 firma por segundo.** El enunciado da el pico de documentos recibidos (cientos en pocos minutos), pero no el de firmas. Con ese ritmo y 5,5 s de promedio por operación hacen falta unas 6 firmas simultáneas; dos réplicas del worker cubren 8 ([ADR 0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)).
- **Tolerancia a una caída del proveedor de firma: 7,5 minutos.** Una falla transitoria se reintenta 5 veces, con esperas de 30 s, 1, 2 y 4 min. Si el proveedor sigue caído, el documento pasa a Error y soporte puede reintentarlo ([ADR 0005](docs/adr/0005-usar-redis-streams-para-la-cola-de-trabajos.md)).
- **Soporte es el equipo de la plataforma.** El enunciado no dice de quién es el equipo de soporte. Se asume que es el de la plataforma: ve los documentos de todos los clientes y puede reintentar los que fallaron por una causa de la plataforma, pero no los que tienen un PDF ilegible. La restricción de que un cliente no vea documentos de otro aplica a los clientes, no a soporte ([estados](docs/estados.md#actores)).
- **La fecha de vencimiento la define el cliente y es opcional.** El enunciado dice que un flujo "puede tener" fecha de vencimiento, pero no quién la define. Se asume que el cliente la envía junto con el documento ([estados](docs/estados.md#vencimiento)).
- **Para el vencimiento cuenta el momento en que el firmante firma.** El enunciado dice que, pasada la fecha, los firmantes pendientes ya no pueden firmar, pero no qué pasa con una firma hecha a tiempo que el proveedor todavía está aplicando. Se asume que después de la fecha no empieza nada nuevo (firmar, rechazar ni reintentar), pero lo que estaba en curso termina ([estados](docs/estados.md#vencimiento)).
- **En un flujo en orden, el siguiente firmante se habilita cuando la firma del anterior queda aplicada.** Así cada firmante firma el PDF con las firmas anteriores ([estados](docs/estados.md#cuándo-puede-actuar)).
- **Se puede cancelar un documento recién recibido.** El enunciado permite cancelar "un flujo en curso", sin decir si eso incluye un documento que todavía no se prepara. Se asume que sí: un documento en `RECEIVED` se puede cancelar, porque ningún firmante ha actuado ([estados](docs/estados.md#operaciones-permitidas-por-estado)).
- **La cola en Redis es para procesar documentos, no para los avisos.** El enunciado exige que el procesamiento ocurra a través de una cola en Redis, pero no dice si eso incluye los avisos al cliente. Se asume que se refiere a preparar y firmar documentos; los avisos los envía el dispatcher leyéndolos directamente de la tabla outbox en PostgreSQL ([ADR 0004](docs/adr/0004-usar-tabla-outbox-para-cola-y-avisos.md)).
- **Recibir un documento no genera aviso.** El enunciado pide avisar al cliente cuando uno de sus documentos cambia de estado. Se asume que recibirlo no cuenta como un cambio, porque la respuesta a la solicitud ya informa que se recibió. Los avisos empiezan con el siguiente cambio de estado ([estados](docs/estados.md#transiciones)).
- **Eliminar es un borrado lógico.** El enunciado pide eliminar documentos y también ver su historial. Se asume que eliminar oculta el documento al cliente sin borrar su estado, su historial ni sus PDFs, y que soporte lo sigue viendo ([estados](docs/estados.md#estados)).
- **El firmante se identifica con un token que le entrega el cliente.** El enunciado permite que la acción del firmante sea un endpoint, sin correos reales, pero no dice cómo se identifica al firmante. Se asume que, al recibir el documento o reemplazar a un firmante, la API devuelve al cliente un token por firmante y el cliente se lo hace llegar; además, un buzón simulado muestra la invitación que recibiría por correo. Quien tiene el token puede firmar, así que identificar al firmante queda a cargo del cliente ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)).
- **Los clientes se crean con una carga inicial.** El enunciado pide atender a varias empresas, pero no dice cómo se dan de alta. Se asume que no hace falta un alta por API: una carga inicial crea dos clientes y dos personas de soporte con claves de demo ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)).

## Pruebas

_Pendiente._

## Cómo contribuir

Ramas cortas sobre `main`, commits convencionales y CI en cada pull request: ver [CONTRIBUTING.md](CONTRIBUTING.md).

## Uso de IA

Se usó un asistente de IA (Claude Code) en la implementación del código, para avanzar más rápido en .NET. El foco del trabajo está en el diseño del sistema, en las decisiones y su justificación (ver [`docs/adr/`](docs/adr/README.md)) y en verificar que el sistema funcione como se espera.

## Qué haría con más tiempo

- **Respaldos y réplica de PostgreSQL.** Hoy hay una sola instancia sin respaldos: si se pierde su volumen, se pierden los datos. Agregar respaldos periódicos con recuperación a un punto en el tiempo y una réplica para alta disponibilidad.
- **Réplica de Redis con Sentinel.** Redis corre en una sola instancia: si se cae el nodo, la cola se detiene hasta que vuelve. Una réplica con Sentinel permite seguir operando; como la replicación es asíncrona, un cambio de nodo puede perder las últimas escrituras.
- **Reconciliador de trabajos.** Si se pierden los datos de Redis sin perder los de PostgreSQL (por ejemplo, al borrar su volumen o al restaurar PostgreSQL desde un respaldo), los documentos cuyos trabajos ya se publicaron quedan detenidos. Una tarea periódica que vuelva a publicar los trabajos sin avance por más de cierto tiempo los recuperaría; la idempotencia del worker hace seguro publicarlos de nuevo.
- **Almacenamiento de PDFs tipo S3, con respaldos.** Los PDFs están en un volumen local: se pierden si se pierde el volumen y no sirven si los procesos corren en varias máquinas.
- **Circuit breaker para el proveedor de firma.** Si el proveedor está caído por mucho tiempo, cada documento agota sus reintentos y termina en error. Un circuit breaker pausaría el consumo mientras el proveedor no responde, sin gastar intentos.
- **Límite de solicitudes en un balanceador.** Hoy no hay límite: un cliente puede saturar la API. Poner nginx delante de las réplicas de la API, con `limit_req` por clave y por IP y respuesta 429. El limitador integrado de ASP.NET Core cuenta en la memoria de cada réplica, así que con varias réplicas el límite real se multiplica.
- **Un usuario de base de datos para la aplicación.** Hoy todos los procesos usan el dueño del esquema, así que un error en la aplicación podría modificarlo. Separar un usuario solo con permisos sobre los datos, y dejar el dueño para las migraciones. Es también el rol aparte que necesita Row-Level Security ([ADR 0012](docs/adr/0012-ejecutar-la-carga-inicial-en-el-bundle-de-migraciones.md)).
- **Row-Level Security en PostgreSQL.** El aislamiento entre clientes lo aplica la aplicación con un filtro de EF Core: un error en una consulta escrita a mano podría saltárselo. Con RLS, la base lo aplicaría como segunda barrera ([ADR 0008](docs/adr/0008-aislar-clientes-con-filtro-global-de-ef-core.md)).
- **OAuth 2.0 client credentials para los clientes.** Las API keys no vencen solas: una clave filtrada sirve hasta que se revoca. Tokens de corta duración, emitidos por un proveedor de identidad, acotarían ese daño ([ADR 0007](docs/adr/0007-usar-api-keys-y-token-por-firmante.md)).
- **SSO con MFA para soporte.** Hoy cada persona de soporte usa una API key. En producción, las personas deberían entrar con su cuenta y un segundo factor.
- **Invitación por correo a cada firmante en su turno.** Hoy el cliente recibe el token del firmante y un buzón simulado muestra la invitación, enviada al recibir el documento. Enviar el correo cuando le toca firmar, a través de la outbox, y que el cliente elija por firmante entre firma integrada y correo, para que sea la plataforma y no el cliente quien identifique al firmante.
- **Administración de clientes y claves.** Hoy los clientes y las personas de soporte se crean con una carga inicial. Agregar endpoints de soporte para crear clientes y emitir, rotar y revocar claves.
