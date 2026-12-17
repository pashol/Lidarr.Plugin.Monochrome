# Lidarr.Plugin.Monochrome

Experimenteller, nativer Ansatz für eine Monochrome-Anbindung in Lidarr.

## Aktueller Status

Diese Phase ist bewusst auf den Katalog beschränkt:

- Die Suche nach Künstlern, Alben, Singles und Titeln ist offline getestet.
- Album- und Single-Zuordnungen werden mit IDs, Editionen und Tracklisten geprüft.
- Der Indexer-Testbutton prüft nur Erreichbarkeit und Antwortschema des Katalogs.
- `Fetch` gibt derzeit keine Releases an Lidarr zurück.
- Es gibt keinen Downloadclient und keine Audioabrufe.

Grund für die Sperre: Bei der geprüften Lidarr-Version ist kein serverseitig erzwungener „nur Vorschau“-Modus nachgewiesen. Ein sichtbarer Treffer ohne Downloadmöglichkeit könnte sonst versehentlich übernommen werden. Details stehen in [`docs/host-contract.md`](docs/host-contract.md).

## Voraussetzungen

- .NET SDK 8.0.428 (siehe `global.json`)
- Ein Verzeichnis mit den Assemblies der Ziel-Lidarr-Version, mindestens:
  - `Lidarr.Core.dll`
  - `Lidarr.Common.dll`
  - `FluentValidation.dll`
  - `NLog.dll`

Der Pfad wird über `LIDARR_ROOT` angegeben. Für Tests wurde `ghcr.io/hotio/lidarr:pr-plugins-e964d88` verwendet; die extrahierte `Lidarr.Core.dll` meldet Version `3.1.2.4913`.

## Tests

Offline-Tests ohne Lidarr-Host:

```bash
dotnet test tests/Monochrome.Tests
```

Host-Tests mit den oben genannten Assemblies:

```bash
LIDARR_ROOT=/pfad/zu/Lidarr dotnet test tests/Monochrome.HostTests
```

Der Live-Katalogtest ist als Explicittest hinterlegt und wird nur nach gesonderter Freigabe ausgeführt. Ein einzelner Test ist derzeit übersprungen.

## Konfiguration

Die Indexer-Einstellungen enthalten nur:

- Katalog-URL (HTTPS, ohne Zugangsdaten, Query oder Fragment)
- Timeout in Sekunden
- Anzahl der Wiederholungen

Der Testbutton führt genau eine kleine Katalogsuche über diese Einstellungen aus. Er belegt keinen Download und keine Audioqualität.

## Dokumentation

- [Machbarkeitsbericht](docs/monochrome-machbarkeit.md)
- [Hostvertrag](docs/host-contract.md)
- [Freigegebener Entwurf](docs/superpowers/specs/2026-12-17-monochrome-katalog-design.md)
- [Implementierungsplan](docs/superpowers/plans/2026-12-17-monochrome-katalog.md)

## Nicht enthalten

Keine Installation in einer produktiven Lidarr-Instanz, keine Releases über GitHub, keine Umgehung von Zugriffsbeschränkungen und keine Audio-Downloads.
