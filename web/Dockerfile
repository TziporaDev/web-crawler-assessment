# Build context is the repository root (see docker-compose.yml).
FROM node:24-slim AS build
# Trust the TLS-inspecting proxy CA before any network access (npm).
# Node has its own CA list, so it needs this variable instead of update-ca-certificates.
COPY netfree-ca.pem /usr/local/share/ca-certificates/netfree-ca.crt
ENV NODE_EXTRA_CA_CERTS=/usr/local/share/ca-certificates/netfree-ca.crt
WORKDIR /web

# Copy only the package files first, so npm ci is cached until a dependency changes.
COPY web/package.json web/package-lock.json ./
RUN npm ci

COPY web/ ./
RUN npm run build

# nginx only serves files and calls the API over HTTP, so it does not need the CA.
FROM nginx:1.30-alpine
COPY web/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /web/dist /usr/share/nginx/html
EXPOSE 80
