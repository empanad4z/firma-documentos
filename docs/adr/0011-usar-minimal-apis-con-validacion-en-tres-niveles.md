# 0011. Usar Minimal APIs, con validación en tres niveles

- Fecha: 2026-12-04
- Requisitos: "1. Recepción de documentos" y "5. Gestión de documentos"

## Contexto

La API atiende a tres actores con rutas y políticas distintas: clientes, soporte en `/support/...` y firmantes con su token ([ADR 0007](0007-usar-api-keys-y-token-por-firmante.md), [ADR 0008](0008-aislar-clientes-con-filtro-global-de-ef-core.md)). Una solicitud mal formada debe rechazarse antes de guardar o encolar nada.

No todo se puede validar al recibir: si una operación está permitida depende del estado del documento ([estados](../estados.md)), y si el PDF es legible lo revisa el worker al prepararlo ([ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md)). El cliente necesita distinguir esos casos.

## Opciones consideradas

**Estilo de la API**

1. **Controllers.**
   - A favor: el estilo más conocido; con `[ApiController]` responden 400 solos ante un modelo inválido.
   - En contra: más código por endpoint; lo que solo ellos traen (binders propios, OData, application parts) no se necesita aquí.
2. **Minimal APIs.**
   - A favor: Microsoft las [recomienda para proyectos nuevos](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/apis?view=aspnetcore-10.0); menos código; `MapGroup` agrupa rutas con un prefijo y una política comunes.
   - En contra: la validación no es automática y la organización de los endpoints queda a cargo del proyecto.

**Validación de la solicitud**

1. **Validación integrada de .NET 10** (`AddValidation`).
   - A favor: sin dependencias; responde 400 sola.
   - En contra: [solo valida query, headers y cuerpo](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-10.0?view=aspnetcore-10.0), no formularios; las reglas entre campos van en `IValidatableObject`.
2. **FluentValidation.**
   - A favor: reglas en clases aparte, también entre campos y por elemento de una lista; se invoca donde haga falta.
   - En contra: una dependencia más (licencia Apache 2.0).
3. **Validación a mano** en cada endpoint.
   - En contra: sin estructura común; fácil de olvidar.

## Decisión

Usar Minimal APIs (opción 2) y FluentValidation (opción 2), porque es el estilo recomendado para proyectos nuevos y las reglas de forma se pueden aplicar igual a un cuerpo JSON, a un formulario o a cada documento de un lote.

- **Un grupo por actor** con su política: rutas del cliente, `/support/...` y las del firmante. Los endpoints son delgados: enlazan la solicitud, validan, llaman al caso de uso y traducen el resultado.
- **Tres niveles de validación**:

| Nivel | Dónde | Resultado |
|---|---|---|
| Forma de la solicitud: campos obligatorios, RUT, correo, URL, posiciones sin repetir | API, con FluentValidation | 400 |
| Operación permitida en el estado actual | Dominio ([ADR 0010](0010-aplicar-las-transiciones-en-el-agregado-documento.md)) | 409 |
| PDF legible | Worker, al preparar el documento | `FAILED`, con aviso al cliente |

- **Los cuerpos JSON se validan con un filtro de endpoint** puesto en el grupo, para que ninguna ruta lo omita. Un formulario o cada documento de un lote se validan invocando el validador directamente.
- **El RUT es un objeto de valor de Domain**: el validador de la API usa su dígito verificador, así la regla existe una sola vez.

## Consecuencias

- El cliente distingue una solicitud mal formada (400), una operación que el estado no permite (409) y una falla posterior, que conoce por el aviso.
- Una dependencia más.
- Las rutas de cada funcionalidad se definen en su propia clase, porque las Minimal APIs no imponen una estructura.

## Cómo se verifica

- Un RUT con dígito verificador inválido, o firmantes en orden con posiciones repetidas, responden 400 con el error de cada campo.
- Cancelar un documento en `COMPLETED` responde 409.
- Un PDF corrupto se recibe, pasa a `FAILED` y se avisa al cliente.

## Cuándo revisarla

- Si hace falta algo que solo traen los controllers, como OData.
- Si la validación integrada de .NET cubre formularios y reglas entre campos: quitar la dependencia.
