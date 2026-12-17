# Lidarr-Hostvertrag

Getestete Referenz: `ghcr.io/hotio/lidarr:pr-plugins-e964d88`, Linux amd64, Manifest `sha256:b6ed0416a31adf5d6315dea4cf63066a0a9040cdded554c33c062edbad773573`. Die extrahierte `app/bin/Lidarr.Core.dll` meldet 3.1.2.4913. Beide Fetch-Überladungen und `InteractiveSearch` wurden per Reflection geprüft.

## Sidecar-Phase (2026-12-17, aktuell)

- `MonochromeIndexer.Fetch` veröffentlicht Releases (interaktiv: `Exact` + `Possible`;
  automatisch: nur `Exact`). Die frühere Vorschau-Sperre (`PreviewPolicy`) ist entfernt,
  weil mit `MonochromeDownloadClient` jetzt ein passender Client existiert und der Grab
  in der interaktiven Suche gewollt ist. `ReleaseInfo` trägt kein serverseitig
  erzwungenes Download-Verbot; `DownloadAllowed` kommt weiterhin aus `RemoteAlbum`,
  gesteuert über das gemeinsame Protokoll `MonochromeDownloadProtocol`.
- `MonochromeDownloadClient` (dünner Proxy, Muster Deemix-Plugin) legt Jobs im
  Sidecar an (`POST /api/jobs`), spiegelt `GET /api/jobs` in Lidarrs Queue und gibt
  einen OutputPath nur für `completed`-Jobs zurück. Der Sidecar (Node/Chromium)
  beschafft Session/Play-URL, lädt Tracks in einen Staging-Ordner, validiert und
  stellt vollständige Alben atomar bereit.
- E2E im Compose-Teststack verifiziert (17.12.2026): Plugin wird unter
  `/config/plugins/pashol/Monochrome` geladen (`GET /api/v1/system/plugins` listet
  Monochrome 0.1.0.0); Indexer- und DownloadClient-Instanz angelegt, beide
  Test-Endpunkte erfolgreich (Indexer gegen den Live-Katalog, Client gegen den
  Sidecar im Stack-Netz); `GET /api/v1/release?albumId=…` (Interactive Search) liefert
  für „Radiate“ den Monochrome-Treffer mit FLAC-Kennzeichnung.
- Nicht verifiziert: ein echter Audio-Grab. Dafür fehlt die geklärte Zugangs-
  berechtigung (siehe Machbarkeitsbericht); der Grab wurde im Teststack nicht
  ausgelöst.

## Historischer Stand: Vorschau-Sperre

Im [plugins-Quellstand](https://github.com/Lidarr/Lidarr/tree/e42a7ca4fd633e021d69da7daa0368b870b0282e/src) kommt `ReleaseResource.DownloadAllowed` aus `RemoteAlbum`. `ReleaseInfo` bietet dem Indexer keine entsprechende verbindliche Sperre. `Lidarr.Api.V1/Indexers/ReleaseController.cs:130` ruft nach der Albumzuordnung `DownloadReport` auf. Eine zuverlässige Vorschau ist damit nicht belegt. Keine Treffer an Lidarr veröffentlichen. Diagnose nur im Testprojekt.

## Verifikation (historisch)

- Reflection-Test gegen die extrahierte Hotio-`Lidarr.Core.dll`: Version `3.1.2.4913`, beide `Fetch`-Signaturen und `InteractiveSearch` vorhanden.
- Host-Tests: 9 bestanden. Sie prüfen Plugin-/Indexer-Erkennung, Fehlen eines Downloadclients, Settings-Validierung, leere Suchergebnisse ohne HTTP-Anfragen sowie den Indexer-Test gegen einen lokalen HTTPS-Testserver.
- Der Testbutton erhält bei gültiger synthetischer Antwort einen gültigen Indexer-Status; bei ungültigem Schema bleibt der Status ungültig, ohne Antwortinhalte zu protokollieren.
- Kein tatsächlicher Lidarr-Prozess oder Release wurde in Produktion installiert. Die Einschränkung bleibt bestehen, bis ein Hosttest einen serverseitig erzwungenen Vorschau-Modus belegt.
