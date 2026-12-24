<p align="center">
  <img src="client/public/logo.png" width="128" alt="Damebooru logo">
</p>

<h1 align="center">Damebooru</h1>

<p align="center">
  A self-hosted booru for the media folders you already have.<br>
</p>

<p align="center">
  <a href="https://github.com/YelovSK/Damebooru/actions/workflows/publish-ghcr.yml"><img alt="Docker images" src="https://img.shields.io/github/actions/workflow/status/YelovSK/Damebooru/publish-ghcr.yml?branch=main&label=docker%20images"></a>
  <a href="LICENSE"><img alt="License" src="https://img.shields.io/github/license/YelovSK/Damebooru"></a>
</p>

Most booru boards manage their own file storage, not allowing users to use an existing file folder structure. This board is designed to use external libraries similar to Immich. Additionally, the job system was inspired by Immich as well. That includes scheduled library scanning, thumbnail generation etc.

There are no multi-user or community features (accounts, comments, uploads, ..), as I want to use the board as a single user just to manage my own media collection.

**Note:** This project is not intended to be used by anyone else other than me. It is 100% tailored for my own use case. This was the first project where I tried agentic coding, so it started mostly as a test bed.

## Tech Stack
- ASP.NET Core backend (`server/`) + EF Core with SQLite
- Angular frontend (`client/`)
- Optional Python (FastAPI) service for local AI tagging (`ai-tagging/`)

## Prerequisites (Local Development)
- .NET 11 SDK
- Node.js 22.22.3+, 24.15+ or 26+ with Corepack enabled for pnpm
- FFmpeg + FFprobe on `PATH` (required for video thumbnails/metadata)

## Features

### Library
- External library scanning (posts are created for images and videos in the given folder)
- Real-time file system tracking
- Inbox libraries for unsorted files, which can be moved into regular libraries with suggested folders
- Cron jobs (library scanning, thumbnail generation, metadata extraction, and so on)
- Export of tags and sources to a `jsonl` file in each library

### Browsing and search
- Posts grid using virtual scroll
- Preloading of thumbnails and data for fast navigation
- Animated panning and zooming of images
- Search by tags (include, exclude, OR, wildcards), rating, type, dimensions, file size, date, filename, source and more, with sorting including random (full syntax on the Help page)
- Favorites and content ratings

### Tagging
- Tag categories, aliases and implications
- Tags from folder names
- Reverse search for the sources of images and videos via Danbooru, Gelbooru, SauceNAO and IQDB
- Auto-tag from the Danbooru/Gelbooru posts found that way
- Auto-tag images via a local AI tagging service

### Duplicates and lookup
- Similar and duplicate post detection, with side-by-side review to merge posts, group them as variants or mark them as unrelated
- Detection of higher resolution copies on Danbooru/Gelbooru, with the option to replace the local file
- Reverse image lookup in the library, also from the browser with the [Chrome extension](chrome-extension/README.md)

### Access
- Single-user optional authentication

## Configuration
Configuration can be provided through `server/Damebooru.Server/appsettings.json`, environment variables, or Docker Compose environment blocks/secrets.

Environment variables use ASP.NET Core nested binding with `__`, for example `Damebooru__Scanner__EnableWatcher=true`.

`ConnectionStrings:DefaultConnection` is configured separately from the `Damebooru` settings.

See [docs/configuration.md](docs/configuration.md) for the full configuration reference.

## Run Locally

Backend:

```bash
cd server
dotnet run --project Damebooru.Server
```

Frontend:

```bash
cd client
corepack enable
pnpm install
pnpm start
```

### Database Migrations
Migrations are auto-applied when `Damebooru.Server` starts.

Before applying pending migrations, the server creates a SQLite online backup in a `backups/` folder next to the configured database file, then runs `PRAGMA integrity_check` against the backup. In the Docker example this resolves to `./data/server/backups/`.

## Deploy with Docker

### Option A: Use Published Images from GHCR
1. Copy the example compose file:

```bash
cp docker-compose.example.yml docker-compose.yml
```

2. Replace `./media` with your media folder, and edit anything else you need. All settings are listed in [docs/configuration.md](docs/configuration.md).

3. Create Docker secret files for auth/API keys:

```bash
mkdir -p secrets
printf '%s' 'change-me' > secrets/auth_password.txt
printf '%s' '' > secrets/saucenao_api_key.txt
printf '%s' '' > secrets/danbooru_api_key.txt
printf '%s' '' > secrets/gelbooru_api_key.txt
```

4. Start:

```bash
docker compose up -d
```

### Option B: Build Images Locally
1. Copy the dev compose example:

```bash
cp docker-compose.dev.example.yml docker-compose.yml
```

2. Edit it and create the `./secrets/*.txt` files as in Option A.

3. Build and start:

```bash
docker compose up -d --build
```

### AI Tagging (Optional)
Uncomment the `ai-tagging` service and `Damebooru__AiTagging__Enabled` in `docker-compose.yml`, then run `docker compose up -d` again. The model is downloaded on first use.

See [ai-tagging/README.md](ai-tagging/README.md) for the available models, and [docs/configuration.md](docs/configuration.md#ai-tagging-sidecar-container) for the service's settings and Intel GPU support.

## Notes
- Client uses `BACKEND_HOST` and `BACKEND_PORT` to point Nginx to the API container.
- In `docker-compose.example.yml`, server is intentionally not published to host by default; the client talks to it over the compose network.
- Set `Damebooru__Proxy__TrustForwardedHeaders` to `true` only when the app is behind a trusted reverse proxy that sends `X-Forwarded-For` / `X-Forwarded-Proto`.

## Images
<img width="1382" height="608" alt="Screenshot 2026-02-22 165425" src="https://github.com/user-attachments/assets/9b742e92-2c1b-4620-881f-3eef7b2848c2" />

<img width="1726" height="1244" alt="Screenshot 2026-02-22 165550" src="https://github.com/user-attachments/assets/0c7bc68d-de11-47f2-be73-e229ddc2bdb6" />

<img width="1220" height="1012" alt="Screenshot 2026-02-22 170032" src="https://github.com/user-attachments/assets/fa5c0f49-0666-4634-b13c-72f1dc08777e" />

<img width="1153" height="1239" alt="Screenshot 2026-02-22 165924" src="https://github.com/user-attachments/assets/d881c69d-1fb8-4454-9b7b-497865c26b9a" />

<img width="1916" height="1218" alt="Screenshot 2026-02-22 165850" src="https://github.com/user-attachments/assets/d13ff374-3c04-4bd3-b405-a45ad55910ce" />

<img width="1599" height="667" alt="Screenshot 2026-02-22 165726" src="https://github.com/user-attachments/assets/36f09f7c-ad74-47db-9d2f-4292f423dd84" />

<img width="1724" height="832" alt="Screenshot 2026-02-22 165656" src="https://github.com/user-attachments/assets/8dc878e0-3153-430a-8369-1d0994e38805" />

<img width="2531" height="501" alt="Screenshot 2026-02-22 165246" src="https://github.com/user-attachments/assets/6fdc24b1-b47e-4aff-afcc-1c0794a0a66e" />

<img width="1206" height="1235" alt="Screenshot 2026-02-22 170015" src="https://github.com/user-attachments/assets/593dfcdb-8f40-4459-b803-137d8a843544" />
