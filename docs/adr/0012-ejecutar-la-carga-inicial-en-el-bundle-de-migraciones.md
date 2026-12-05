# 0012. Ejecutar la carga inicial con UseSeeding en el bundle de migraciones

- Fecha: 2026-12-04
- Requisitos: "6. Varios clientes" y "Restricciones y qué evaluamos"

## Contexto

No hay endpoints para crear clientes ni claves: una carga inicial idempotente, activable con una variable de entorno, crea dos clientes y dos personas de soporte con claves de demo tomadas de variables de entorno, y guarda solo su hash ([ADR 0007](0007-usar-api-keys-y-token-por-firmante.md)).

Las migraciones las aplica un proceso de un solo uso con el ejecutable que genera `dotnet ef migrations bundle` ([ADR 0003](0003-usar-postgresql-con-ef-core.md)), y los demás procesos arrancan cuando termina ([ADR 0002](0002-separar-api-worker-y-dispatcher.md)). La API puede correr con varias réplicas.

## Opciones consideradas

1. **Datos en las migraciones** (`HasData`).
   - En contra: los valores quedan fijos en el repositorio y no se pueden activar ni tomar de variables de entorno; Microsoft lo indica para [datos estáticos](https://learn.microsoft.com/en-us/ef/core/modeling/data-seeding), como códigos postales.
2. **Sembrar al arrancar la API.**
   - En contra: las réplicas compiten; Microsoft advierte que el código de siembra [no debe correr en la ejecución normal](https://learn.microsoft.com/en-us/ef/core/modeling/data-seeding) de la aplicación.
3. **Un proceso de consola que migra y siembra.**
   - A favor: el código queda explícito.
   - En contra: reemplaza el bundle de la ADR 0003 y suma código de arranque.
4. **`UseSeeding` en el bundle.**
   - A favor: es la forma [recomendada por Microsoft](https://learn.microsoft.com/en-us/ef/core/modeling/data-seeding); el bundle la ejecuta bajo el [mismo bloqueo que las migraciones](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying); la ADR 0003 no cambia.
   - En contra: queda menos visible; el bundle invoca la versión síncrona; corre en cada arranque.

## Decisión

Ejecutar la carga inicial con `UseSeeding` en el bundle de migraciones (opción 4), porque corre una sola vez por despliegue, antes que los demás procesos, protegida por el bloqueo de las migraciones y sin agregar un proceso.

- **Se configura en la fábrica de diseño del `DbContext`** (`IDesignTimeDbContextFactory`), la que usan las herramientas de EF Core para crear las migraciones y el bundle. La API, el worker y el dispatcher no la usan.
- **Se activa con una variable de entorno** y toma las claves de demo de otras.
- **Es idempotente**: crea los clientes y las personas de soporte que faltan, identificados por un ID fijo. Una clave se identifica por su hash: si la clave de demo cambia en el entorno, se agrega la nueva y se revoca la anterior.
- **El hash se calcula con el mismo código que usa la API** para validar las claves.
- **Un solo usuario de base de datos** por ahora: todos los procesos usan el dueño del esquema.

## Consecuencias

- La carga inicial y las migraciones ocurren juntas, una sola vez por arranque del sistema.
- Los procesos de la aplicación nunca ejecutan código de siembra.
- Las claves de demo solo existen en variables de entorno; la base guarda sus hashes.
- La siembra corre en cada arranque, aunque no haya migraciones nuevas; por eso debe ser idempotente.
- Como todos los procesos usan el dueño del esquema, un error en la aplicación podría modificarlo. Se acepta para la prueba.

## Cómo se verifica

- Ejecutar `docker compose up` dos veces deja dos clientes y dos personas de soporte.
- Con la variable de entorno desactivada, no se crea ninguno.
- `UseSeeding` aparece solo en la fábrica de diseño.

## Cuándo revisarla

- Antes de agregar Row-Level Security ([ADR 0008](0008-aislar-clientes-con-filtro-global-de-ef-core.md)) o de ir a producción: un usuario de aplicación solo con permisos sobre los datos, distinto del dueño del esquema.
- Si los datos de demo crecen o dependen de otros servicios: un proceso de siembra propio.
