# Build context is the repository root (see docker-compose.yml).
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
# Trust extra CA certificates before any network access (NuGet), for example the CA of a TLS-inspecting
# proxy: every *.crt / *.pem file in certs/. With only certs/.gitkeep (no proxy) nothing changes.
COPY certs/ /tmp/extra-certs/
RUN for cert in /tmp/extra-certs/*.crt /tmp/extra-certs/*.pem; do \
      if [ -f "$cert" ]; then name=$(basename "$cert"); cp "$cert" "/usr/local/share/ca-certificates/extra-${name%.*}.crt"; fi; \
    done; \
    update-ca-certificates && rm -rf /tmp/extra-certs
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
# The same certificates, so the running service can call HTTPS sites through the proxy too.
COPY certs/ /tmp/extra-certs/
RUN for cert in /tmp/extra-certs/*.crt /tmp/extra-certs/*.pem; do \
      if [ -f "$cert" ]; then name=$(basename "$cert"); cp "$cert" "/usr/local/share/ca-certificates/extra-${name%.*}.crt"; fi; \
    done; \
    update-ca-certificates && rm -rf /tmp/extra-certs
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Crawler.Worker.dll"]
