# Build context is the repository root (see docker-compose.yml).
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
# Trust the TLS-inspecting proxy CA before any network access (NuGet).
COPY netfree-ca.pem /usr/local/share/ca-certificates/netfree-ca.crt
RUN update-ca-certificates
WORKDIR /repo

# Copy only the project files first, so restore is cached until a dependency changes.
COPY global.json ./
COPY src/Crawler.Core/Crawler.Core.csproj src/Crawler.Core/
COPY src/Crawler.Infrastructure/Crawler.Infrastructure.csproj src/Crawler.Infrastructure/
COPY src/Crawler.Worker/Crawler.Worker.csproj src/Crawler.Worker/
RUN dotnet restore src/Crawler.Worker/Crawler.Worker.csproj

COPY src/ src/
RUN dotnet publish src/Crawler.Worker/Crawler.Worker.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
COPY netfree-ca.pem /usr/local/share/ca-certificates/netfree-ca.crt
RUN update-ca-certificates
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Crawler.Worker.dll"]
