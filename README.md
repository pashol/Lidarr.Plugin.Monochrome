# Lidarr.Plugin.Monochrome

Experimenteller, nativer Ansatz für eine Monochrome-Anbindung in Lidarr, mit externem
Sidecar (Docker) für Session- und Audioabruf — aufgebaut nach dem Muster von
`ta264/Lidarr.Plugin.Deemix` (dünnes Plugin + separater Download-Server).

## Architektur

```
Lidarr-UI (Manual/Interactive Search am Album)
  → MonochromeIndexer (Katalog direkt gegen conductor.monochrome.st,
    Matching per UPC/ISRC/Edition/Trackliste)
  → ReleaseInfo (Guid monochrome-<releaseId>-<quality>,
    DownloadUrl = Katalog-Release-URL mit ?quality=…)
  → Lidarr-Grab (Download-Icon)
  → MonochromeDownloadClient (MonochromeProxy)
  → Monochrome-Sidecar (Node + Chromium, eigener Container im selben
    Compose-Stack): Session (Turnstile), Play-URL, Download der Tracks,
    Validierung, atomares Bereitstellen des Albums
  → GetItems() meldet Status/Fortschritt/OutputPath über die Sidecar-API
  → Lidarr importiert wie bei jedem DownloadClient
```

Indexer und DownloadClient teilen das Protokoll `MonochromeDownloadProtocol`.

## Status

- Katalogsuche, Matching und Diagnose sind offline getestet (`tests/Monochrome.Tests`).
- Automatische Suche: nur eindeutige Treffer bei vollständiger Suche. Ohne UPC/ISRC
  müssen Künstler, Titel, Typ, Jahr, Disc- und Trackstruktur sowie alle Tracktitel
  und Laufzeiten (maximal 2 Sekunden Differenz pro Track) übereinstimmen.
  Die interaktive Suche zeigt zusätzlich mögliche Treffer.
- Der DownloadClient legt Jobs im Sidecar an (`POST /api/jobs`), spiegelt deren Status
  in Lidarrs Queue und liefert den OutputPath erst für vollständige, geprüfte Alben.
- Echter Audioabruf setzt eine autorisierte Monochrome-Session voraus. Diese Freigabe
  ist nicht geklärt (siehe `docs/monochrome-machbarkeit.md`); im Teststack wurde kein
  Audio-Grab gegen den Live-Dienst ausgelöst.

## Voraussetzungen

- .NET SDK 8.0.428 (siehe `global.json`) — ohne lokalen SDK über das Docker-Image
  `mcr.microsoft.com/dotnet/sdk:8.0.428` nutzbar.
- Ein Verzeichnis mit den Assemblies der Ziel-Lidarr-Version, mindestens:
  `Lidarr.Core.dll`, `Lidarr.Common.dll`, `FluentValidation.dll`, `NLog.dll`
  (Pfad über `LIDARR_ROOT`; für Tests wurde `ghcr.io/hotio/lidarr:pr-plugins-e964d88`
  extrahiert, Lidarr 3.1.2.4913).
- Docker-Compose-Stack (`docker-compose.yml` im Repo-Root): `lidarr`
  (hotio `pr-plugins`) + `monochrome-sidecar` (Build aus `sidecar/`).

## Tests

```bash
# Offline (ohne Lidarr-Host)
dotnet test tests/Monochrome.Tests

# Host-Tests (Indexer-/Client-Verhalten gegen Fake-Handler)
LIDARR_ROOT=/pfad/zu/Lidarr dotnet test tests/Monochrome.HostTests
```

## Stack starten

1. Plugin publizieren: `dotnet publish src/Lidarr.Plugin.Monochrome -c Release -o plugin-publish`
2. Im Repo-Root `.env` aus `.env.example` anlegen und `SIDECAR_TOKEN` setzen
   (`openssl rand -hex 32`).
3. `docker compose up -d` — Lidarr unter `:8686`, Sidecar nur im Stack-Netz
   (`monochrome-sidecar:7331`, zusätzlich Loopback `:7331`).
4. In Lidarr: *Settings → Indexers → + → Monochrome* (Katalog-URL, Qualität) und
   *Settings → Download Clients → + → Monochrome* (Host `monochrome-sidecar`,
   Port `7331`, gleiches Token wie `SIDECAR_TOKEN`).
5. Album öffnen → Manual Search (Person) → Monochrome-Treffer → Download-Symbol;
   Fortschritt unter *Activity → Queue*.

Der Sidecar schreibt nach `/downloads/monochrome` (im Stack derselbe Host-Pfad wie
in Lidarr gemountet). `SIDECAR_DATA_DIR` (`/data`) hält nur Job-Metadaten.

## Konfiguration (Indexer)

- Katalog-URL (HTTPS, ohne Zugangsdaten, Query oder Fragment)
- Timeout in Sekunden, Wiederholungen
- Quality: `auto` (Standard) bietet FLAC und MP3 320 getrennt an. Lidarr wählt
  anhand des Künstlerprofils. Die Verfügbarkeit prüft der Sidecar erst beim
  Download. `lossless`, `high` und `low` bleiben als feste Auswahl erhalten.
  Die Anzeige „MP3 320“ steht für `high`. Je nach Quelle bleibt der Ton als
  MP3, AAC, Opus oder Vorbis mit der ursprünglichen Bitrate erhalten.

## Dokumentation

Interne Dokumente (Machbarkeitsbericht, Hostvertrag, Pläne) liegen lokal unter
`docs/` und werden bewusst nicht im Git-Repository geführt.

## Nicht enthalten

Keine Installation in einer produktiven Lidarr-Instanz außerhalb des Teststacks,
keine Releases über GitHub, keine Umgehung von Zugriffsbeschränkungen und keine
Audio-Downloads gegen den Live-Dienst ohne geklärte Freigabe.
