# Contexto de build: raiz do repositório.
#   docker build -f backend/src/McpMaster.Api/Dockerfile -t mcpmaster-api .

FROM node:24-alpine AS frontend
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
# O vite.config.js grava em ../backend/src/McpMaster.Api/wwwroot (= /src/backend/src/McpMaster.Api/wwwroot).
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src
COPY backend/ backend/
RUN dotnet publish backend/src/McpMaster.Api/McpMaster.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# O Npgsql tenta carregar a GSSAPI na subida; sem a lib, loga um erro inofensivo.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=backend /app ./
# A API serve o SPA: painel e API na mesma origem (o cookie do Easy Auth vale para os dois).
COPY --from=frontend /src/backend/src/McpMaster.Api/wwwroot ./wwwroot
# Sem o prefixo ASPNETCORE_ de propósito: a variável entra na configuração da app depois do
# appsettings.json e vence um "Urls" de lá (ASPNETCORE_URLS é config de host e perderia).
ENV Urls=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "McpMaster.Api.dll"]
