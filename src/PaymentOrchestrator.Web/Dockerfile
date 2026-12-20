# The panel's image (D-039). Build from the repository root:
#   docker build -f src/PaymentOrchestrator.Web/Dockerfile .

# Build stage: the full SDK, discarded after publishing.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Restore in its own layer: it reruns only when the project file or a package version changes.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/PaymentOrchestrator.Web/PaymentOrchestrator.Web.csproj src/PaymentOrchestrator.Web/
RUN dotnet restore src/PaymentOrchestrator.Web/PaymentOrchestrator.Web.csproj

COPY src/PaymentOrchestrator.Web/ src/PaymentOrchestrator.Web/
RUN dotnet publish src/PaymentOrchestrator.Web/PaymentOrchestrator.Web.csproj \
    --no-restore --configuration Release --output /app -p:UseAppHost=false

# Runtime stage: only the ASP.NET Core runtime and the published app.
FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .

# Where the Data Protection keys go when a volume is mounted (D-044), owned by the user that runs the panel,
# so a new named volume starts with that owner.
RUN mkdir /keys && chown "$APP_UID" /keys

# The non-root user that the .NET images provide.
USER $APP_UID
# The .NET images listen on 8080 by default (ASPNETCORE_HTTP_PORTS).
EXPOSE 8080
ENTRYPOINT ["dotnet", "PaymentOrchestrator.Web.dll"]
