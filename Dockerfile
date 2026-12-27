FROM node:22-alpine AS client
WORKDIR /client
RUN corepack enable
COPY client/package.json client/pnpm-lock.yaml client/pnpm-workspace.yaml ./
RUN pnpm fetch --frozen-lockfile
COPY client/ .
RUN pnpm install --offline --frozen-lockfile
RUN pnpm run build --configuration production

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY server/Damebooru.sln server/Directory.Build.props ./
COPY server/Damebooru.Analyzers/Damebooru.Analyzers.csproj Damebooru.Analyzers/
COPY server/Damebooru.Core/Damebooru.Core.csproj Damebooru.Core/
COPY server/Damebooru.Data/Damebooru.Data.csproj Damebooru.Data/
COPY server/Damebooru.Processing/Damebooru.Processing.csproj Damebooru.Processing/
COPY server/Damebooru.Server/Damebooru.Server.csproj Damebooru.Server/
RUN dotnet restore Damebooru.Server/Damebooru.Server.csproj

COPY server/ .
# Publishing also writes gzip and Brotli versions of everything in wwwroot
COPY --from=client /client/dist/damebooru-angular/browser Damebooru.Server/wwwroot
RUN dotnet publish Damebooru.Server/Damebooru.Server.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends tzdata \
    && rm -rf /var/lib/apt/lists/*

# Distro FFmpeg lags behind
COPY --from=mwader/static-ffmpeg:9.0.2 /ffmpeg /ffprobe /usr/local/bin/

RUN mkdir -p /app/data/previews /app/data/thumbnails

COPY --from=build /app/publish ./

ENV ASPNETCORE_HTTP_PORTS=6666
ENV Damebooru__Storage__DatabasePath=/app/data/damebooru.db
ENV Damebooru__Storage__ThumbnailPath=/app/data/thumbnails
ENV Damebooru__Storage__PreviewPath=/app/data/previews
ENV Damebooru__Storage__DataProtectionKeysPath=/app/data/keys

EXPOSE 6666

ENTRYPOINT ["dotnet", "Damebooru.Server.dll"]
