# syntax=docker/dockerfile:1

# One Dockerfile with a target per executable (ADR 0002, ADR 0021): migrations, worker, dispatcher, notifier and api.
# Builds with the .NET 10 SDK and runs on the ASP.NET Core 10 runtime image (ADR 0001).
# Usage: docker build --target api . (docker compose builds each target).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ENV DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
WORKDIR /src

# Restore from the project files alone, so this layer is reused until a dependency changes.
COPY global.json Directory.Build.props Directory.Packages.props dotnet-tools.json ./
COPY src/FirmaDocs.Domain/FirmaDocs.Domain.csproj src/FirmaDocs.Domain/
COPY src/FirmaDocs.Application/FirmaDocs.Application.csproj src/FirmaDocs.Application/
COPY src/FirmaDocs.Infrastructure/FirmaDocs.Infrastructure.csproj src/FirmaDocs.Infrastructure/
COPY src/FirmaDocs.Api/FirmaDocs.Api.csproj src/FirmaDocs.Api/
COPY src/FirmaDocs.Worker/FirmaDocs.Worker.csproj src/FirmaDocs.Worker/
COPY src/FirmaDocs.Dispatcher/FirmaDocs.Dispatcher.csproj src/FirmaDocs.Dispatcher/
COPY src/FirmaDocs.Notifier/FirmaDocs.Notifier.csproj src/FirmaDocs.Notifier/
RUN dotnet restore src/FirmaDocs.Api/FirmaDocs.Api.csproj \
    && dotnet restore src/FirmaDocs.Worker/FirmaDocs.Worker.csproj \
    && dotnet restore src/FirmaDocs.Dispatcher/FirmaDocs.Dispatcher.csproj \
    && dotnet restore src/FirmaDocs.Notifier/FirmaDocs.Notifier.csproj \
    && dotnet tool restore

COPY src/ src/

FROM build AS publish-api
RUN dotnet publish src/FirmaDocs.Api/FirmaDocs.Api.csproj --no-restore --configuration Release --output /out

FROM build AS publish-worker
RUN dotnet publish src/FirmaDocs.Worker/FirmaDocs.Worker.csproj --no-restore --configuration Release --output /out

FROM build AS publish-dispatcher
RUN dotnet publish src/FirmaDocs.Dispatcher/FirmaDocs.Dispatcher.csproj --no-restore --configuration Release --output /out

FROM build AS publish-notifier
RUN dotnet publish src/FirmaDocs.Notifier/FirmaDocs.Notifier.csproj --no-restore --configuration Release --output /out

# The migrations bundle: one executable that applies the migrations and runs the seed (ADR 0003, ADR 0012).
FROM build AS publish-migrations
RUN dotnet ef migrations bundle \
        --project src/FirmaDocs.Infrastructure \
        --startup-project src/FirmaDocs.Infrastructure \
        --configuration Release \
        --output /out/efbundle

# Runtime images run as the non-root "app" user that the .NET images define ($APP_UID).

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS migrations
WORKDIR /app
COPY --from=publish-migrations /out/efbundle .
USER $APP_UID
ENTRYPOINT ["./efbundle"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS worker
RUN mkdir -p /data/documents && chown "$APP_UID:$APP_UID" /data/documents
WORKDIR /app
COPY --from=publish-worker /out .
USER $APP_UID
ENTRYPOINT ["dotnet", "FirmaDocs.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS dispatcher
WORKDIR /app
COPY --from=publish-dispatcher /out .
USER $APP_UID
ENTRYPOINT ["dotnet", "FirmaDocs.Dispatcher.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS notifier
WORKDIR /app
COPY --from=publish-notifier /out .
USER $APP_UID
ENTRYPOINT ["dotnet", "FirmaDocs.Notifier.dll"]

# curl is only for the container health check against /health/ready.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS api
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /data/documents && chown "$APP_UID:$APP_UID" /data/documents
WORKDIR /app
COPY --from=publish-api /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FirmaDocs.Api.dll"]
