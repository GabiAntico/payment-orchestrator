# The API image (D-015). Build from the repository root:
#   docker build -f src/PaymentOrchestrator.Api/Dockerfile .

# Build stage: the full SDK, discarded after publishing.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Restore in its own layer: it reruns only when a project file or a package version changes.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/PaymentOrchestrator.Domain/PaymentOrchestrator.Domain.csproj src/PaymentOrchestrator.Domain/
COPY src/PaymentOrchestrator.Application/PaymentOrchestrator.Application.csproj src/PaymentOrchestrator.Application/
COPY src/PaymentOrchestrator.Infrastructure/PaymentOrchestrator.Infrastructure.csproj src/PaymentOrchestrator.Infrastructure/
COPY src/PaymentOrchestrator.Api/PaymentOrchestrator.Api.csproj src/PaymentOrchestrator.Api/
RUN dotnet restore src/PaymentOrchestrator.Api/PaymentOrchestrator.Api.csproj

COPY src/ src/
RUN dotnet publish src/PaymentOrchestrator.Api/PaymentOrchestrator.Api.csproj \
    --no-restore --configuration Release --output /app -p:UseAppHost=false

# Runtime stage: only the ASP.NET Core runtime and the published app.
FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .

# The non-root user that the .NET images provide.
USER $APP_UID
# The .NET images listen on 8080 by default (ASPNETCORE_HTTP_PORTS).
EXPOSE 8080
ENTRYPOINT ["dotnet", "PaymentOrchestrator.Api.dll"]
