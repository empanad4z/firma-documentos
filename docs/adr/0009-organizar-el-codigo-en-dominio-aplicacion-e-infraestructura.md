# 0009. Organizar el código en dominio, aplicación e infraestructura

- Fecha: 2026-12-04
- Requisitos: "1. Recepción de documentos", "2. Firma" y "Restricciones y qué evaluamos"

## Contexto

La [ADR 0002](0002-separar-api-worker-y-dispatcher.md) separa la API, el worker y el dispatcher en tres ejecutables que comparten código, y deja su organización interna para otra ADR. Los tres aplican las mismas reglas de estado ([estados](../estados.md)): la API cancela, firma y rechaza; el worker aplica firmas; el dispatcher vence documentos. Esas reglas deben vivir en un solo lugar.

Lo más probable de cambiar es la infraestructura: almacenamiento tipo S3 en vez del volumen, un proveedor de firma real, OAuth en vez de API keys. Ninguno de esos cambios debería tocar las reglas, y las reglas deben poder probarse sin base de datos.

## Opciones consideradas

1. **Una biblioteca con carpetas** por capa.
   - A favor: la menor cantidad de proyectos.
   - En contra: los límites entre capas quedan por convención; nada impide que una regla use EF Core directamente.
2. **Core (dominio y casos de uso) e Infrastructure.**
   - A favor: aísla las reglas de la infraestructura con un proyecto menos.
   - En contra: no separa el dominio de los casos de uso.
3. **Domain, Application e Infrastructure.**
   - A favor: el compilador impone la dirección de las dependencias; el dominio se prueba solo.
   - En contra: más proyectos.
4. **Vertical slices**: cada funcionalidad con su endpoint, su lógica y su acceso a datos.
   - A favor: un cambio queda en una sola carpeta.
   - En contra: encaja con una sola API; aquí tres procesos aplican las mismas reglas, así que igual hace falta un dominio común.

## Decisión

Organizar el código compartido en tres bibliotecas (opción 3), porque el compilador impide que las reglas dependan de la infraestructura y cada adaptador se reemplaza sin tocarlas.

| Proyecto | Contiene | Referencia a |
|---|---|---|
| `FirmaDocs.Domain` | Agregado `Document` con sus firmantes, lotes, plantillas, objetos de valor (`Rut`, `Email`) y eventos de dominio | Nada |
| `FirmaDocs.Application` | Casos de uso, puertos (repositorios, outbox, almacenamiento, proveedor de firma, cola, avisos, actor actual) y consultas de listado | Domain |
| `FirmaDocs.Infrastructure` | EF Core y migraciones, Redis Streams, almacenamiento local, proveedor simulado, envío HTTP de avisos | Application |
| `FirmaDocs.Api` | Endpoints, autenticación y manejo de errores | Application, Infrastructure |
| `FirmaDocs.Worker` | Consumo de la cola de firmas | Application, Infrastructure |
| `FirmaDocs.Dispatcher` | Publicación de trabajos, avisos y vencimientos | Application, Infrastructure |

- **Cada ejecutable registra solo sus adaptadores**, con un método de extensión por adaptador (`AddPersistence`, `AddJobQueue`…), para cumplir que cada proceso arranque exactamente sus componentes ([ADR 0002](0002-separar-api-worker-y-dispatcher.md)).
- **Un caso de uso por clase**, inyectado directamente, sin mediador. Un mediador agrega una indirección que aquí no resuelve nada, y MediatR, el más usado, [anunció en 2025](https://www.jimmybogard.com/automapper-and-mediatr-going-commercial/) que pasa a licencia comercial.
- **Las escrituras pasan por el agregado**; los listados y el detalle se leen con proyecciones de EF Core detrás de un puerto de consulta, sin cargar el agregado.
- **Carpetas por funcionalidad** dentro de cada proyecto (`Documents`, `Batches`, `Templates`, `Webhooks`), no por tipo técnico.
- **Pruebas**: `FirmaDocs.Domain.Tests` para el dominio, sin Docker, y `FirmaDocs.IntegrationTests` contra PostgreSQL y Redis reales ([ADR 0003](0003-usar-postgresql-con-ef-core.md)).

## Consecuencias

- Reemplazar el almacenamiento, el proveedor de firma o la autenticación toca solo Infrastructure o la API.
- Las reglas de estado se prueban sin base de datos ni contenedores.
- Son seis proyectos más los de pruebas.
- Precisa la "biblioteca con el código que comparten" de la ADR 0002: son tres.
- Las imágenes incluyen bibliotecas que un proceso no usa (por ejemplo, el cliente de Redis en la API), pero ese proceso no las registra ni las arranca.

## Cómo se verifica

- `FirmaDocs.Domain.csproj` no tiene referencias a proyectos ni a paquetes, y `FirmaDocs.Application.csproj` solo referencia a Domain.
- Una prueba comprueba que el ensamblado de Domain solo referencia ensamblados de .NET.
- Las pruebas de Domain pasan sin Docker.
- El `Program.cs` de cada ejecutable registra solo los adaptadores que usa: la API no registra el consumidor de la cola.

## Cuándo revisarla

- Si Infrastructure crece mucho o un proceso necesita una variante de un adaptador: dividirla por tecnología (`Infrastructure.Postgres`, `Infrastructure.Redis`).
- Si las consultas de soporte compiten con las escrituras: un modelo de lectura aparte.
