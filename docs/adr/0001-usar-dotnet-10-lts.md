# 0001. Usar .NET 10 (LTS) como plataforma del backend

- Fecha: 2026-12-04
- Requisitos: "Contexto y objetivo" (Stack) y "Restricciones y qué evaluamos"

## Contexto

El enunciado prefiere C# con .NET 8 o superior y evalúa el repositorio como si fuera a entrar a producción mañana, así que la versión elegida debe seguir recibiendo parches de seguridad.

Estado al 2026-12-04 según la [política de soporte de .NET](https://dotnet.microsoft.com/en-us/platform/support/policy):

| Versión | Tipo | Lanzamiento | Último parche | Fin de soporte |
|---|---|---|---|---|
| .NET 8 | LTS | 2023-11-14 | 8.0.34 | 2026-11-10 (vencido) |
| .NET 9 | STS | 2024-11-12 | 9.0.23 | 2026-11-10 (vencido) |
| .NET 10 | LTS | 2025-11-11 | 10.0.15 | 2028-11-14 |
| .NET 11 | STS | 2026-11-10 | 11.0.0 | 2028-11-14 |

Las LTS tienen tres años de soporte y las STS dos, por lo que .NET 10 y .NET 11 terminan el mismo día. Además, el plazo de entrega es corto y las dependencias (acceso a datos, cliente de Redis) deben tener versión estable para la versión elegida.

## Opciones consideradas

1. **.NET 8 (LTS)**: la versión mínima que menciona el enunciado.
   - A favor: la más documentada.
   - En contra: sin soporte ni parches de seguridad desde el 2026-11-10.
2. **.NET 10 (LTS)**: la LTS vigente.
   - A favor: un año en producción, 15 parches y un ecosistema estable y bien documentado.
   - En contra: no incluye las novedades de .NET 11.
3. **.NET 11 (STS)**: la versión más reciente.
   - A favor: C# 15 y mejoras de rendimiento, con el mismo fin de soporte que .NET 10.
   - En contra: tiene semanas y ningún parche; parte del ecosistema publicó su versión estable días después (p. ej., el proveedor de PostgreSQL para EF Core, el 2026-11-20); ninguna novedad responde a un requisito.

.NET 9 se descarta de entrada: perdió el soporte junto con .NET 8.

## Decisión

Usar C# 14 sobre .NET 10 (LTS). Con el mismo fin de soporte que .NET 11, decide el riesgo: .NET 10 está probado en producción y las novedades de .NET 11 no resuelven ningún requisito. .NET 8 queda fuera porque ya no recibe parches de seguridad.

## Consecuencias

- Soporte hasta el 2028-11-14 con dependencias maduras.
- Se renuncia a C# 15 y ASP.NET Core 11 hasta la próxima migración.
- Antes de esa fecha hay que migrar, previsiblemente a .NET 12 (próxima LTS). La versión se fija solo en `global.json`, `Directory.Build.props` y los Dockerfile, para que el cambio sea acotado.
- Se compila dentro de Docker: para levantar el sistema no hace falta instalar el SDK de .NET.

## Cómo se verifica

- `global.json` fija el SDK 10 y `Directory.Build.props` define `net10.0` para todos los proyectos.
- Los Dockerfile compilan con `mcr.microsoft.com/dotnet/sdk:10.0` y ejecutan con `mcr.microsoft.com/dotnet/aspnet:10.0`.
- `docker compose up` levanta el sistema en una máquina sin el SDK de .NET.

## Cuándo revisarla

- Al publicarse .NET 12 (LTS), para planificar la migración antes del fin de soporte de .NET 10.
- Si una dependencia necesaria deja de soportar .NET 10.
- Si un requisito solo se resuelve con una característica de .NET 11 o posterior.
