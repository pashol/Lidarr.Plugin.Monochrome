# Monochrome MCP-Server + Sidecar

Zwei Einstiegspunkte auf demselben Core (`src/core.js`):

- `src/index.js` — MCP-Server (stdio) für OpenCode/agentic Clients:
  `search_tracks`, `get_track`, `download_track`, `session_status`.
- `src/server.js` — HTTP-Sidecar für das Lidarr-Plugin: Job-API im Docker-Stack.

## Schnellstart

Lokal: Node.js 22, Chrome oder Chromium für die Anmeldung sowie `ffmpeg` und
`ffprobe` für Albumdownloads und Tests. Die Tests benötigen keine Live-Downloads.

```bash
npm ci
npm test

# HTTP-Sidecar starten. Für den Dauerbetrieb ein festes, geheimes Token verwenden.
export SIDECAR_TOKEN="$(openssl rand -hex 32)"
export SIDECAR_DATA_DIR="$PWD/data"
npm run server
```

Für MCP stattdessen `npm start` verwenden oder den Client mit `node` und dem
absoluten Pfad zu `src/index.js` konfigurieren. `download_track` lädt einzelne
Titel direkt ins Zielverzeichnis und verwendet standardmäßig `high`.

### Docker und Lidarr

Das Image enthält Chromium, FFmpeg und ffprobe. Aus dem Verzeichnis dieser README:

```bash
docker build -t monochrome-sidecar:local .
```

Sidecar und Lidarr müssen denselben Downloadordner unter demselben Pfad sehen,
zum Beispiel `/downloads`. Der Containerbenutzer `node` braucht Schreibrechte
auf `/downloads/monochrome` und `/data`. Für dauerhafte Jobdaten `/data` als
Volume einbinden. Im gemeinsamen Docker-Netz erreicht Lidarr den Dienst unter
`http://monochrome-sidecar:7331`, sofern der Service `monochrome-sidecar` heißt.
Dasselbe Token im Sidecar und im Lidarr-Downloadclient hinterlegen.

Das Plugin-ZIP aktualisiert nur Lidarr. Bei Änderungen am Sidecar das Image
neu bauen und den Container neu erstellen, sobald keine Jobs mehr offen sind.

## Qualität und Import

Mit `Quality = auto` bietet der **Lidarr-Indexer** FLAC und MP3 320 getrennt an.
Lidarr wählt nach Künstlerprofil. Der Sidecar erhält die gewählte Stufe und
prüft die tatsächliche Qualität beim Download:

| `quality` im Job | Prüfung |
|---|---|
| `lossless` | FLAC-Datei mit FLAC-Audiostream |
| `high` | MP3, AAC (M4A), Opus oder Vorbis (Ogg) in Originalqualität. FLAC wird in MP3 mit 320 kbit/s umgewandelt. |
| `low` | Keine feste Codec- oder Bitratenvorgabe |

`auto` ist nur eine Indexer-Einstellung. Fehlt `quality` im HTTP-Aufruf oder
ist der Wert unbekannt, verwendet der Sidecar `lossless`.

Der Sidecar lädt zunächst nach `.incomplete/<jobId>/`. Für MP3, FLAC, M4A,
Opus und Ogg schreibt er die verfügbaren Tags (Album, Albuminterpret, Interpret,
Titel, Jahr, Track, Disc und ISRC) ohne Neukodierung. Erst wenn alle Tracks
erfolgreich verarbeitet sind, verschiebt er den Albumordner an den `outputPath`:

```text
/downloads/monochrome/Au5/Crashing Down (2026)/
└── 01 - Crashing Down.mp3
```

Fehlt das Jahr, entfällt der Klammerzusatz. Bei Namenskonflikten erhält der
Ordner eine laufende Nummer, etwa `Crashing Down (2026) (1)`.

## Sidecar-API

| Endpoint | Beschreibung |
|---|---|
| `GET /health` | `{status:"ok"}` (kein Token nötig) |
| `GET /api/settings` | `{downloadLocation}` |
| `POST /api/jobs` | `{releaseId, quality}` (oder `{url}` mit Release-ID im Pfad) → Job |
| `GET /api/jobs` / `GET /api/jobs/:id` | Job-Liste / einzelner Job (Status, Progress, `outputPath`, Fehler) |
| `DELETE /api/jobs/:id` | Nur den Jobeintrag entfernen; während `downloading` HTTP 409 |

Auth: Ist `SIDECAR_TOKEN` gesetzt, ist `Authorization: Bearer <token>` für alle
`/api/*`-Endpoints Pflicht. Ohne Token ist die API ungeschützt. Der Server
lauscht auf `0.0.0.0`; den Port nur für vertrauenswürdige Clients freigeben.

```bash
curl -fsS http://localhost:7331/health
curl -fsS -H "Authorization: Bearer $SIDECAR_TOKEN" http://localhost:7331/api/jobs
```

Jobs laufen nacheinander. `POST /api/jobs` liefert HTTP 201 für einen neuen Job
oder HTTP 200 für einen bereits aktiven Job mit gleicher Release-ID und Qualität.
Bei gesetztem `SIDECAR_DATA_DIR` speichert der Sidecar die Metadaten in `jobs.json`.
Nach einem Neustart werden offene Jobs (`queued`, `downloading`) als `failed`
markiert und müssen erneut angefordert werden.

## Konfiguration

| Variable | Standard lokal | Standard im Docker-Image |
|---|---|---|
| `PORT` | `7331` | `7331` |
| `MONOCHROME_DOWNLOAD_DIR` | `~/Music/Monochrome` | `/downloads/monochrome` |
| `SIDECAR_DATA_DIR` | Nur im Arbeitsspeicher | `/data` |
| `SIDECAR_TOKEN` | Kein Token | Kein Token |
| `CHROME_PATH` | Automatische Suche | `/usr/bin/chromium` |
| `MONOCHROME_API_BASE` | `https://conductor.monochrome.st` | Wie lokal |

Für den Audioabruf ist eine gültige Monochrome-Sitzung erforderlich. Der Core
startet Chromium nur für die Anmeldung, schließt ihn danach auch bei Fehlern
und verwendet die Sitzung bis zur Erneuerung weiter. Nur Inhalte herunterladen,
für die eine entsprechende Berechtigung vorliegt.
