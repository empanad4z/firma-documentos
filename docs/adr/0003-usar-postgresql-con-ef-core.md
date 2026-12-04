# 0003. Usar PostgreSQL 18 con EF Core como base de datos

- Fecha: 2026-12-04
- Requisitos: "3. Flujos y firmantes" y "5. Gestión de documentos"

## Contexto

El sistema guarda entidades relacionadas: clientes, documentos, firmantes, plantillas de flujo e historial. Varias operaciones cambian más de una a la vez (por ejemplo, un rechazo actualiza al firmante y detiene el flujo del documento) y deben aplicarse completas o no aplicarse. Soporte necesita listar documentos con filtros por estado, fechas y firmante.

La API, el worker y el dispatcher usan la misma base de datos y las migraciones las aplica un proceso de un solo uso ([ADR 0002](0002-separar-api-worker-y-dispatcher.md)). Todo corre en Docker, sin servicios pagados.

## Opciones consideradas

**Motor**

1. **Base documental (MongoDB)**: cada documento se guarda con sus firmantes en un solo registro.
   - A favor: esquema flexible; un documento y sus firmantes se leen juntos.
   - En contra: no impone relaciones entre colecciones (clientes, plantillas, documentos); la integridad queda a cargo del código.
2. **PostgreSQL**: relacional, de código abierto.
   - A favor: transacciones, claves foráneas e índices para los filtros; admite JSON y extensiones si hace falta otro modelo de datos; sin licencia en producción; experiencia previa con el motor.
   - En contra: los cambios de esquema requieren migraciones.
3. **SQL Server**: relacional, de Microsoft.
   - A favor: muy integrado con .NET.
   - En contra: la edición Developer no se puede usar en producción y la Express tiene límites de tamaño y recursos; la imagen no corre nativa en ARM.
4. **MySQL**: relacional, de código abierto.
   - En contra: el proveedor más usado para EF Core (Pomelo) no tiene versión estable para EF Core 10.

**Acceso a datos**

1. **EF Core**: el ORM oficial de .NET.
   - A favor: consultas en C# traducidas a SQL, relaciones mapeadas y migraciones generadas desde el modelo.
   - En contra: en consultas complejas el SQL generado puede ser ineficiente y hay que revisarlo.
2. **Dapper**: SQL escrito a mano con mapeo de resultados.
   - A favor: control total del SQL.
   - En contra: relaciones, filtros dinámicos y migraciones quedan a mano o a cargo de otra herramienta.

## Decisión

Usar PostgreSQL 18 con EF Core 10 y el proveedor Npgsql. Un modelo relacional impone la integridad entre clientes, documentos, firmantes y plantillas, y sus transacciones garantizan que un cambio en varias tablas se aplique completo o no se aplique. PostgreSQL se elige por la experiencia previa, por no requerir licencia y porque admite JSON y extensiones sin sumar otro motor. EF Core reduce el código de acceso a datos y genera las migraciones que aplica el proceso `migrations`.

La versión 18 se prefiere a la 19 (publicada el 2026-11-19) por el mismo criterio de madurez de la [ADR 0001](0001-usar-dotnet-10-lts.md); tiene soporte hasta el 2030-11-14.

## Consecuencias

- La integridad (claves foráneas, restricciones únicas) y las transacciones quedan en la base, no solo en el código.
- Los datos libres que el cliente envía con el documento pueden guardarse como JSON sin cambiar de motor.
- El esquema cambia solo mediante migraciones versionadas en el repositorio.
- Las consultas de listado deben revisarse con su SQL generado y sus índices; si EF Core no alcanza en alguna, se escribe en SQL.
- Una sola instancia de PostgreSQL concentra lecturas y escrituras de la API, el worker y el dispatcher.

## Cómo se verifica

- `docker-compose.yml` define el servicio `db` con la imagen `postgres:18` y un volumen para los datos.
- El servicio `migrations` aplica las migraciones del repositorio con el ejecutable que genera `dotnet ef migrations bundle`.
- Las pruebas de integración corren contra PostgreSQL real, no contra una base en memoria, para validar restricciones y transacciones.

## Cuándo revisarla

- Si las lecturas de soporte (listados y filtros) compiten con las escrituras de la API, el worker y el dispatcher: agregar réplicas de lectura.
