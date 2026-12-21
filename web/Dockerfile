# Build context is the repository root (see docker-compose.yml).
FROM node:24-slim AS build
# Extra CA certificates before any network access (npm), for example the CA of a TLS-inspecting proxy:
# every *.crt / *.pem file in certs/. With only certs/.gitkeep (no proxy) nothing changes.
COPY certs/ /extra-certs/
WORKDIR /web

# Copy only the package files first, so npm ci is cached until a dependency changes.
COPY web/package.json web/package-lock.json ./
# Node has its own CA list (update-ca-certificates does not affect it) and reads one bundle file from
# NODE_EXTRA_CA_CERTS, so the certificates are joined into one file. The variable is set only when there
# is a certificate: an empty bundle would only make Node print a warning.
RUN for cert in /extra-certs/*.crt /extra-certs/*.pem; do \
      if [ -f "$cert" ]; then cat "$cert"; echo; fi; \
    done > /extra-ca-bundle.pem; \
    if [ -s /extra-ca-bundle.pem ]; then export NODE_EXTRA_CA_CERTS=/extra-ca-bundle.pem; fi; \
    npm ci

COPY web/ ./
RUN npm run build

# nginx only serves files and calls the API over HTTP, so it does not need the CA.
FROM nginx:1.30-alpine
COPY web/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /web/dist /usr/share/nginx/html
EXPOSE 80
