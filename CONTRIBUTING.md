# Cómo contribuir

Flujo de trabajo liviano: ramas cortas sobre `main`, commits convencionales y un CI que compila y prueba cada pull request, también de punta a punta.

## Ramas

- **Trunk-based.** `main` siempre compila y pasa las pruebas. Cada cambio sale de una rama corta desde `main` y vuelve por pull request.
- **Una rama por corte vertical**: una funcionalidad completa, de la API a la base de datos, con sus pruebas.
- **Nombre**: `<tipo>/<descripción-corta>` en inglés, con el tipo del cambio principal (por ejemplo, `feat/document-intake`).
- Sin Git Flow ni ramas de larga vida.

## Commits

[Conventional Commits](https://www.conventionalcommits.org/es/v1.0.0/), en inglés y en imperativo. Cada commit deja el repositorio compilando, porque el historial se conserva completo.

| Tipo | Uso |
|---|---|
| `feat` | Funcionalidad nueva |
| `fix` | Corrección de un error |
| `test` | Pruebas |
| `docs` | Documentación; las ADRs usan `docs(adr): NNNN <título>` |
| `refactor` | Cambio interno sin cambio de comportamiento |
| `build` | Proyectos, dependencias y Docker |
| `ci` | GitHub Actions |
| `chore` | Mantenimiento que no cabe en los anteriores |

## Pull requests

- **Título** en formato de commit convencional, en inglés: queda en el commit de merge.
- **Descripción** según la [plantilla](.github/pull_request_template.md): qué hace, decisiones y cómo probar.
- **El CI debe pasar** antes de fusionar: compilación, pruebas y end-to-end. No hay revisiones obligatorias.
- **Merge commit, sin squash**, para conservar el historial completo. La rama se borra al fusionar.

## Compilar y probar

Con el SDK de .NET 10 y Docker, que las pruebas de integración usan para levantar PostgreSQL y Redis con Testcontainers:

```sh
dotnet build
dotnet test
```

Sin el SDK, con Docker, se compila y se ejecutan las pruebas de dominio:

```sh
docker run --rm -u "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 sh -c "dotnet build && dotnet test --project tests/FirmaDocs.Domain.Tests"
```

Pruebas end-to-end, solo con Docker:

```sh
scripts/e2e.sh
```

## Migraciones

Las migraciones viven en `src/FirmaDocs.Infrastructure/Persistence/Migrations` y la herramienta `dotnet-ef` está fijada en `dotnet-tools.json`. Para crear una:

```sh
dotnet tool restore
dotnet ef migrations add <Nombre> --project src/FirmaDocs.Infrastructure --startup-project src/FirmaDocs.Infrastructure --output-dir Persistence/Migrations
```

El servicio `migrations` del compose las aplica al levantar el sistema.
