# Monochrome MCP-Server + Sidecar

Zwei Einstiegspunkte auf demselben Core (`src/core.js`):

- `src/index.js` — MCP-Server (stdio) für OpenCode/agentic Clients:
  `search_tracks`, `get_track`, `download_track`, `session_status`.
- `src/server.js` — HTTP-Sidecar für das Lidarr-Plugin: Job-API im Docker-Stack.

## Sidecar-API

| Endpoint | Beschreibung |
|---|---|
| `GET /health` | `{status:"ok"}` (kein Token nötig) |
| `GET /api/settings` | `{downloadLocation}` |
| `POST /api/jobs` | `{releaseId, quality}` (oder `{url}` mit Release-ID im Pfad) → Job |
| `GET /api/jobs` / `GET /api/jobs/:id` | Job-Liste / einzelner Job (Status, Progress, `outputPath`, Fehler) |
| `DELETE /api/jobs/:id` | Job entfernen (nicht während `downloading`) |

Auth: Ist `SIDECAR_TOKEN` gesetzt, ist `Authorization: Bearer <token>` für alle
`/api/*`-Endpoints Pflicht. Jobs laufen sequenziell (eine Browser-Session),
werden als Metadaten in `SIDECAR_DATA_DIR/jobs.json` persistiert und laden Tracks
zuerst nach `<downloadDir>/.incomplete/<jobId>/`; erst das vollständige, validierte
Album erscheint unter `<downloadDir>/<Artist> - <Album>/`.

## Lokal / Docker

```bash
# Node (Tests ohne neue Dependencies)
npm test

# Sidecar lokal (Chrome muss vorhanden sein, CHROME_PATH setzen)
SIDECAR_TOKEN=$(openssl rand -hex 32) npm run server

# Docker (empfohlen, im Stack mit Lidarr)
docker build -t monochrome-sidecar:local .
```

Env: `PORT` (Default 7331), `MONOCHROME_DOWNLOAD_DIR` (Default `~/Music/Monochrome`),
`MONOCHROME_API_BASE`, `SIDECAR_TOKEN`, `SIDECAR_DATA_DIR`, `CHROME_PATH`.

Der eigentliche Audioabruf braucht eine gültige Monochrome-Session (Turnstile via
Chromium im Sidecar). Ohne geklärte Zugangsberechtigung keine Live-Downloads —
siehe die lokalen Projektdokumente (nicht im Git-Repo enthalten).
