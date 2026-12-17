# Monochrome Sidecar + Lidarr DownloadClient Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Monochrome-Releases in Lidarr selbst suchen (Manual/Interactive Search) und per Download-Icon an einen Sidecar im selben Docker-Stack übergeben, der Session/Play/Download übernimmt und Lidarr die fertige Datei zum Import meldet.

**Architecture:** Dünnes natives Lidarr-Plugin (Indexer + DownloadClient, gleiches Protokoll `MonochromeDownloadProtocol`, Muster: ta264/Lidarr.Plugin.Deemix) plus externer Node-Sidecar im selben Compose-Stack. Der Indexer nutzt den vorhandenen C#-Katalogclient/Matcher direkt gegen `conductor.monochrome.st/catalog`; nur der Download läuft über den Sidecar (Chrome/Turnstile), weil im Lidarr-Prozess kein Browser verfügbar ist.

**Tech Stack:** C#/.NET 8 (Lidarr-Plugin-Host 3.1.2.4913, `ghcr.io/hotio/lidarr:pr-plugins-e964d88`), Node 22 + `node:http` + puppeteer-core/Chromium, Docker Compose.

**Spec:** `docs/superpowers/specs/2026-12-17-monochrome-katalog-design.md`, `docs/monochrome-machbarkeit.md`, `docs/host-contract.md`

## Global Constraints

- Keine Änderung an produktiver Lidarr-Instanz außerhalb des Stacks; E2E nur im Compose-Teststack.
- Keine erfundenen Audio-URLs, Größen oder Qualitätsstufen; Qualität wird erst nach Download-Validierung (MAGIC/ffprobe-Logik im Sidecar) behauptet.
- Automatische Suche veröffentlicht nur `Exact`-Matches; interaktive Suche zusätzlich `Possible` (Nutzer wählt). Kein Auto-Grab bei Ambiguous/Conflict.
- Secrets (Sidecar-Token, Session, signierte URLs) nie in Logs; Token nur als Env/Settings, nie im Git.
- Keine neuen npm-Dependencies im Sidecar (Node-Bordmittel `node:http`, `node:test`).
- Bestehende Änderung an `docs/monochrome-machbarkeit.md` (Arbeitskopie) nicht antasten.

## Review Focus

1. Automatische Suche darf bei `Possible`/`Ambiguous` nichts grabben (falsche Edition) — Test in HostTests.
2. Unvollständiges Album (ein Track schlägt fehl) darf nie `Completed`/OutputPath melden — Test im Sidecar.
3. 401 (Session abgelaufen) mitten im Album: genau einmal neu erzeugen, keine Endlosschleife; 429 mit `Retry-After` begrenzt wiederholen — Test mit Stub-Fetch.
4. Falsches/fehlendes Sidecar-Token → 401, kein Job angelegt; Logs enthalten Token/Session nicht — Test im Sidecar.
5. OutputPath-Pfadinkonsistenz Sidecar↔Lidarr (Containerpfade müssen gleich gemappt sein) — im Client per RemotePathMapping, im Stack per identischem Volume-Mount; Compose-Check.

---

### Task 1: Sidecar-Core extrahieren + HTTP-Job-API

**Files:**
- Create: `monochrome-mcp-server/src/core.js` (Katalog, Session, Play, Download aus `index.js` als Factory `createCore(deps)`)
- Create: `monochrome-mcp-server/src/server.js` (`createServer({core, token, dataDir, downloadDir, executor})`, `node:http`)
- Modify: `monochrome-mcp-server/src/index.js` (MCP nur noch Adapter auf Core; Verhalten unverändert)
- Test: `monochrome-mcp-server/test/server.test.js`, `monochrome-mcp-server/test/core.test.js`

**Interfaces:**
- Consumes: bestehende Funktionen in `index.js` (`catalogSearch`, `resolveTrack`, `ensureSession`, `resolvePlayUrl`, `downloadTrack`)
- Produces:
  - `core.downloadRelease({releaseId, quality, onProgress}) → {outputPath, files, totalBytes, sha256}` — lädt Release-Detail, je Track Play-URL + Datei nach `<downloadDir>/.incomplete/<jobId>/`, validiert FLAC-Magic, schlägt bei einem Fehlertrack fehl, bewegt erst vollständiges Album nach `<downloadDir>/<Artist> - <Album>/`
  - HTTP: `GET /health`, `GET /api/settings → {downloadLocation}`, `POST /api/jobs {releaseId, quality} → {id}`, `GET /api/jobs → {jobs:[JobItem]}`, `GET /api/jobs/:id`, `DELETE /api/jobs/:id`
  - `JobItem = {id, releaseId, quality, title, artist, status: queued|downloading|completed|failed, progress, totalSize, remainingSize, outputPath, error, createdAt, updatedAt}`
  - Auth: falls `SIDECAR_TOKEN` gesetzt, `Authorization: Bearer <token>` Pflicht (401 sonst); Jobs persistent in `<dataDir>/jobs.json` (atomar), keine Session in der Datei.

- [x] Step 1: Failing tests schreiben (Server: Health ohne Token, 401 ohne Token bei gesetztem Token, Job-Lifecycle queued→completed mit Fake-Executor, fehlgeschlagener Job ≠ completed; Core: `resolvePlayUrl` 429→Retry, 401→Session-Neuaufbau mit injiziertem Fake-Fetch)
- [x] Step 2: `node --test` laufen lassen → FAIL (Module fehlen)
- [x] Step 3: `core.js`/`server.js` implementieren, `index.js` auf Core umstellen
- [x] Step 4: `node --test` + Node-Syntaxcheck + MCP-Smoke (tools/list über stdio) → PASS
- [x] Step 5: Commit nur falls Git-Repo vorhanden (monochrome-mcp-server ist keins → kein Commit, im Bericht vermerken)

### Task 2: Sidecar-Docker-Image + Compose-Stack

**Files:**
- Create: `monochrome-mcp-server/Dockerfile` (node:22-bookworm-slim, chromium, `CHROME_PATH`,_non-root-freundlich, `CMD node src/server.js`)
- Create: `monochrome-mcp-server/.dockerignore`
- Create: `docker-compose.yml` (Workspace-Root: `lidarr` hotio pr-plugins + `monochrome-sidecar`, shared `./downloads:/downloads`, identischer Pfad in beiden Containern, Sidecar-Port nur stack-intern, Env `SIDECAR_TOKEN`, `MONOCHROME_DOWNLOAD_DIR=/downloads/monochrome`)
- Test: `docker compose config`, Image-Build, Container-Smoke (`/health`, `/api/settings` mit/ohne Token)

**Interfaces:**
- Consumes: Task 1 (`src/server.js`, Env `PORT=7331`)
- Produces: laufender Sidecar unter `http://monochrome-sidecar:7331` im Stack-Netz

- [x] Step 1: Compose + Dockerfile schreiben
- [x] Step 2: `docker compose config` → valide; `docker build` → OK
- [x] Step 3: Sidecar-Container smoke: `/health` 200, ohne Token 401, mit Token Settings 200
- [x] Step 4: Lidarr-Container startet, Web-UI/API erreichbar (Port 8686)

### Task 3: Plugin — Proxy, Api-Modelle, DownloadClient

**Files:**
- Create: `src/Lidarr.Plugin.Monochrome/Download/MonochromeApi.cs` (DTOs `SidecarJob`, `SidecarJobsResponse`, `SidecarSettingsResponse`, `CreateJobRequest/Response`)
- Create: `src/Lidarr.Plugin.Monochrome/Download/MonochromeProxy.cs` (`IMonochromeProxy`: `CreateJob(releaseId, quality)`, `GetJobs()`, `RemoveJob(id)`, `GetSettings()`, `Authenticate`-äquivalent: Token-Header; injizierbarer `HttpClient`; statisches `ToDownloadClientItem(job)`)
- Create: `src/Lidarr.Plugin.Monochrome/Download/MonochromeClientSettings.cs` (Felder: Host `monochrome-sidecar`, Port `7331`, Token)
- Create: `src/Lidarr.Plugin.Monochrome/Download/MonochromeDownloadClient.cs` (`DownloadClientBase<MonochromeClientSettings>`, `Protocol = nameof(MonochromeDownloadProtocol)`)
- Test: `tests/Monochrome.HostTests/DownloadClientTests.cs` (Fake-HttpHandler: CreateJob parst Release aus DownloadUrl, Mapper-Status/OutputPath, Token-Header gesetzt, falsches Release-URL-Format → Exception)

**Interfaces:**
- Consumes: Task 1 HTTP-Vertrag; Task 4s DownloadUrl-Format `{catalogBase}releases/{id}?quality={lossless|high|low}`
- Produces: `Download(RemoteAlbum, IIndexer) → jobId (string)`, `GetItems()` mit RemotePathMapping, `RemoveItem`, `GetStatus()` (OutputRootFolders aus `/api/settings`), `Test()` (Health/Auth)

- [x] Step 1: Failing tests (Proxy+Mapper)
- [x] Step 2: In Docker-SDK (`mcr.microsoft.com/dotnet/sdk:8.0`, `LIDARR_ROOT` aus hotio-Image extrahiert) laufen lassen → FAIL
- [x] Step 3: Implementieren
- [x] Step 4: Tests + volle HostTests → PASS

### Task 4: Indexer veröffentlicht Releases (statt Withhold)

**Files:**
- Modify: `src/Lidarr.Plugin.Monochrome/MonochromeIndexer.cs` (`Fetch` Album/Artist echt, `SupportsSearch=true`, `FetchRecent` bleibt leer)
- Modify: `src/Lidarr.Plugin.Monochrome/MonochromeSettings.cs` (Feld `Quality`, Default `lossless`, Validierung enum)
- Create: `src/Lidarr.Plugin.Monochrome/Catalog/ReleasePublisher.cs` (`WantedDetail` aus Criteria; `ToReleaseInfo(candidate, quality, baseUri)`; Publish-Regel Exact/auto, Exact+Possible/interaktiv)
- Delete: `src/Lidarr.Plugin.Monochrome/PreviewPolicy.cs` (+ Tests in `PreviewPolicyTests.cs` ersetzen)
- Modify: `tests/Monochrome.HostTests/IndexerTests.cs`, `PreviewHostTests.cs` (Erwartung: interaktiv Possible→1 Release, automatisch Possible→0; Test-Button unverändert)
- Modify: `Lidarr.Plugin.Monochrome.csproj` (Zip-Publish wie Deemix: `ZipDirectory`-Target, damit Stack-Mount/Release ein `*.zip` mit DLL im Stamm liefert)

**Interfaces:**
- Consumes: `CatalogSearch.FindAsync(Kind, Detail, ct)`, `SearchResult {Complete, Candidates, Match.Reasons}` (Evidence-Id = Kandidaten-ID)
- Produces: `ReleaseInfo { Guid=$"monochrome-{id}-{quality}", DownloadUrl=$"{base}releases/{id}?quality={quality}", DownloadProtocol=nameof(MonochromeDownloadProtocol), Title, Artist, Album, Codec/Container nur bei lossless (FLAC/Lossless), PublishDate aus Year }`

- [x] Step 1: Failing tests mit Fake-Catalog-Handler (synthetische JSON wie in `PreviewHostTests`)
- [x] Step 2: RED im Docker-SDK verifizieren
- [x] Step 3: Implementieren, `PreviewPolicy` entfernen
- [x] Step 4: Alle HostTests + Offline-Tests (`Monochrome.Tests`) grün; Plugin-ZIP bauen

### Task 5: Stack-E2E + Doku

**Files:**
- Modify: `README.md` (Sidecar-Architektur, Stack-Setup, Grenzen: Auto-Suche nur Exact — Lidarr-Criteria ohne UPC/ISRC ⇒ praktisch interaktiv)
- Modify: `docs/host-contract.md` (Publish-Regel + DownloadClient nachgetragen; Vorschau-Abschnitt als historisch markieren)
- Modify: `docker-compose.yml` (Plugin-Publish-Output read-only in Lidarrrs Plugin-Ordner mounten — Pfad per Container-Inspektion verifizieren)

**Interfaces:**
- Consumes: Tasks 1–4
- Produces: `docker compose up` → Lidarr erkennt Indexer+DownloadClient „Monochrome“; Sidecar-Health grün

- [x] Step 1: Stack hochfahren, Plugin-Ordner im hotio-Image lokalisieren, Mount korrigieren
- [x] Step 2: Lidarr-Log/API prüfen: Plugin geladen, Provider „Monochrome“ sichtbar (Indexer- und Client-Testbutton gegen Sidecar)
- [x] Step 3: Doku-Updates, `git diff --check`, Gesamttests (Node + C#) erneut
- [x] Step 4: Bericht: was läuft, was ist offen ( echter Audio-Download braucht autorisierte Session; nicht Teil dieses Tests)

## Self-Review

- Spec-Abdeckung: Katalogphase (vorhanden) + spätere Phase aus Spec „native Downloadclient, gemeinsames Protokoll, Blocklist, Fortschritt, Prüfung, Tags und Import“ → Tasks 3–5; Blocklist-Interface (`IBlocklistForProtocol`) wird bei Bedarf analog Deemix nachgezogen, ist für den Stack-Beweis nicht blockierend und wird im Bericht als offen benannt.
- Keine nicht-prüfbaren Schritte: Jeder Task endet mit Test-/Compose-/Container-Check.
- Typkonsistenz: HTTP-Vertrag (Task 1) ≡ Proxy-DTOs (Task 3); DownloadUrl-Format (Task 4) ≡ Parse-Regel (Task 3).
