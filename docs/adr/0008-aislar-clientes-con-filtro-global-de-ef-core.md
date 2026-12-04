# 0008. Aislar los datos de cada cliente con un filtro global de EF Core

- Fecha: 2026-12-04
- Requisitos: "5. Gestión de documentos" y "6. Varios clientes"

## Contexto

El servicio atiende a varias empresas y un cliente nunca puede ver ni modificar documentos de otro. Según [OWASP](https://owasp.org/API-Security/editions/2023/en/0xa1-broken-object-level-authorization/), el acceso a objetos de otro usuario es el principal riesgo de las APIs: ocurre cuando un endpoint recibe un ID y no verifica que el objeto pertenezca a quien llama. Aquí hay muchos endpoints así: detalle, descarga, actualización, eliminación, cancelación, reemplazo de firmante, lotes y plantillas.

La API sabe qué cliente llama ([ADR 0007](0007-usar-api-keys-y-token-por-firmante.md)). El worker procesa mensajes que traen el cliente ([ADR 0005](0005-usar-redis-streams-para-la-cola-de-trabajos.md)) y el dispatcher recorre todos los clientes para detectar vencimientos. Soporte ve los documentos de todos los clientes, incluidos los eliminados. Los datos están en PostgreSQL con EF Core, que admite SQL escrito a mano para consultas complejas ([ADR 0003](0003-usar-postgresql-con-ef-core.md)).

## Opciones consideradas

1. **Filtrar a mano en cada consulta.**
   - A favor: explícito, sin mecanismos adicionales.
   - En contra: basta olvidar un filtro para exponer datos de otro cliente.
2. **Filtro global de EF Core** por cliente.
   - A favor: toda consulta LINQ sobre las entidades filtradas lo incluye sin escribirlo; desde EF Core 10 los filtros tienen nombre y se puede desactivar uno sin los demás ([documentación](https://learn.microsoft.com/en-us/ef/core/querying/filters)).
   - En contra: no aplica al SQL escrito a mano.
3. **Row-Level Security (RLS) de PostgreSQL.**
   - A favor: lo aplica la base, también al SQL escrito a mano.
   - En contra: el cliente se fija en cada transacción, porque las conexiones se reutilizan; el dueño de las tablas se salta las políticas salvo con `FORCE ROW LEVEL SECURITY` ([documentación](https://www.postgresql.org/docs/18/ddl-rowsecurity.html)), así que la aplicación necesita otro rol; las políticas se mantienen en las migraciones; el dispatcher necesita una vía para ver todos los clientes.

## Decisión

Usar un filtro global de EF Core (opción 2), porque aísla todas las consultas sin depender de que cada una recuerde filtrar, con un costo acorde al plazo. RLS queda como segunda barrera para más adelante.

- **`client_id` en cada tabla con datos de un cliente**: documentos, firmantes, historial, lotes y plantillas. Cada tabla se filtra sola, sin depender de un join, y queda lista para RLS.
- **El cliente sale siempre de la clave autenticada**, nunca del cuerpo ni de la ruta.
- **Filtro con nombre `Tenant`**: `ClientId == clienteActual`. El borrado lógico usa otro filtro con nombre, para desactivar uno sin el otro.
- **Cerrado por defecto**: si no hay cliente actual, el filtro no devuelve nada, en vez de devolver todo.
- **Omitirlo es explícito**, con `IgnoreQueryFilters(["Tenant"])`, solo en tres casos:
  - Soporte, en rutas propias (`/support/...`) con su política de autorización, en vez de las mismas rutas con una condición por rol.
  - El dispatcher, al buscar documentos vencidos.
  - La búsqueda del firmante por su token. Desde ahí, el firmante solo actúa sobre su documento.
- **El worker fija como cliente actual el del mensaje**, y el filtro aplica igual que en la API.
- **El SQL escrito a mano filtra por cliente explícitamente**, y cada consulta así tiene su prueba de aislamiento.
- **Un documento de otro cliente responde 404**, igual que uno inexistente. [RFC 9110](https://www.rfc-editor.org/rfc/rfc9110#section-15.5.4) permite responder 404 en vez de 403 para ocultar que un recurso existe, y [GitHub](https://docs.github.com/en/rest/using-the-rest-api/troubleshooting-the-rest-api) lo hace con los repositorios privados. Con el filtro sale de forma natural; un 403 confirmaría que el ID existe.

## Consecuencias

- Un endpoint nuevo queda aislado sin hacer nada. El error posible pasa a ser omitir el filtro, que es explícito y se puede buscar en el código.
- Un error que deje la solicitud sin cliente no expone datos: no devuelve nada.
- El aislamiento depende de la aplicación: un error en SQL escrito a mano o en un `IgnoreQueryFilters` no lo detiene la base. Se acepta hasta agregar RLS.
- Un cliente no distingue un documento inexistente de uno ajeno; soporte sí, desde sus rutas.
- Cada tabla con datos de un cliente lleva una columna más, y los índices de los listados empiezan por `client_id`.
- EF Core advierte resultados inesperados al llegar a una entidad filtrada por una navegación obligatoria; tener el mismo filtro en ambas entidades lo evita.

## Cómo se verifica

- Pruebas de integración con los dos clientes de la carga inicial: cada endpoint que recibe un ID responde 404 con la clave del otro cliente, y los listados no muestran documentos del otro.
- Sin cliente actual, las consultas sobre entidades filtradas no devuelven filas.
- Las rutas de soporte muestran documentos de ambos clientes, incluidos los eliminados.
- `IgnoreQueryFilters` aparece solo en las rutas de soporte, el dispatcher y la búsqueda del firmante.

## Cuándo revisarla

- Si crece el SQL escrito a mano o se exige aislamiento en la base: agregar RLS de PostgreSQL como segunda barrera, con el cliente fijado en cada transacción.
- Si un cliente exige aislamiento físico por contrato o regulación: una base o un esquema por cliente.
