# Lidarr.Plugin.Monochrome – Katalog und Zuordnung

Entwurf zur Freigabe, 17.12.2026. [Recherche, Quellstände und Live-Tests](../../monochrome-machbarkeit.md).

## Ziel und Grenzen

Der Nutzer möchte Alben und Singles über die vorhandene Lidarr-Installation finden und später herunterladen. Der erste Abschnitt liefert eine verifizierbare Zuordnung zwischen Lidarr und dem Monochrome-Katalog. Die produktive Installation, Plex und mcparr bleiben unverändert. Keine Browser, externen Dienste im Eigenbetrieb, Core-Änderungen oder zusätzlichen Container. Dieser Abschnitt lädt keine Audiodaten und registriert keinen Downloadclient.

## Ansätze und Entscheidung

Der Nutzer hat den Katalogentwurf vor der Klärung des Audiozugangs gewählt. Ein vorheriger Downloadtest hätte das Integrationsrisiko früher geklärt, benötigt aber einen zugelassenen Zugang. Ein zweiter MusicGrabber-Test könnte die Abdeckung für eine weitere Aufnahme zeigen. Für die Referenz hat nur Conductor die richtige Aufnahme geliefert. Daher schlage ich Conductor als einzige Quelle im ersten Abschnitt vor. Keine Vermischung der unterschiedlichen ID-Räume.

## Technischer Vorschlag

Conductor ist eine beobachtete Webschnittstelle ohne zugesicherte Drittanbieterunterstützung. Die vorliegende unsignierte Erklärung belegt keine wirksame Freigabe. Entwicklung und Tests sind zunächst offline mit synthetischen Daten vorgesehen. Weitere Live-Tests nur nach Klärung der zulässigen Nutzung. Der interne Wiedergabeschlüssel ist keine Integrationsoption.

Eigenständiger C#-Code für .NET 8 im Repository `pashol/Lidarr.Plugin.Monochrome`, orientiert an TrevTV. Zuerst eine isolierte Testinstallation auf Basis der Plugin-Schnittstellen von Lidarr 3.1.2.4913 prüfen. Abhängigkeiten und Hostversion festhalten. Die folgenden Festlegungen sind Vorschläge.

### Katalog

`MonochromeCatalogClient` kapselt den HTTP-Zugriff, DTOs und Schemafehler. Standardbasis `https://conductor.monochrome.st/catalog`, optional explizite HTTPS-Katalogbasis ohne Zugangsdaten, Query oder Fragment. Keine automatische Erkennung aus JavaScript. Nur relative bekannte Pfade, einzelne IDs URL-kodieren, keine hostübergreifenden Redirects. Keine Wiedergabe- oder Sessionaufrufe.

`GET /search/{artists|releases|tracks}?q=…&limit=…` sowie `GET /{artists|releases|tracks}/{id}` relativ zur Basis. Listen und Details getrennt validieren. Pflichtfelder für Treffer: ID, Name bzw. Titel; für die Zuordnung zusätzlich Künstler und Release-ID. Fehlende optionale Felder bleiben unbekannt. 404 bei Details als veralteten Treffer behandeln, 401/403 und ungültiges Schema klar melden. Keine API-Störung als leere Suche ausgeben.

Voreinstellungen: 15 Sekunden je Anfrage, maximal zwei parallele Anfragen je Instanz, höchstens zwei Wiederholungen bei vorübergehenden Netzwerkfehlern, 429 und 5xx. `Retry-After` beachten, sonst exponentielle Wartezeit mit Zufallsanteil. Gesamtbudget 45 Sekunden pro Suche, bei Überschreitung unvollständige Ergebnisse ausdrücklich kennzeichnen und keine automatische Zuordnung. Abbruch beendet auch wartende Anfragen. Erfolgreiche Metadaten fünf Minuten je Basis und Anfrage im begrenzten Speicher halten. Keine kompletten URLs, Suchbegriffe oder Antwortinhalte in Standardlogs.

### Zuordnung

`MonochromeReleaseMatcher` vergleicht lokale Lidarr-Metadaten und Katalogdaten ohne Netzwerkzugriff.

1. Bei Albumsuche zunächst Künstler und Albumtitel suchen. Bei Künstlersuche Künstleridentität prüfen und dessen Alben und Singles lesen. Tracktreffer ergänzen die Albumsuche bei fehlenden Treffern; sie verweisen immer auf ein Release. Keine separate globale Titelsuche in der Lidarr-Oberfläche versprechen.
2. Nur identische Release-IDs zusammenführen. Deluxe-, Live-, Remaster-, Explicit- und Mehrfach-CD-Ausgaben getrennt halten. Für den Vergleich Unicode, Leerzeichen und Großschreibung normalisieren, Versionsangaben und Gastkünstler erhalten. Hauptkünstler gesondert vergleichen.
3. Nur gleichartige IDs vergleichen: MusicBrainz-Release und Release-Group getrennt, ISRC pro Aufnahme, UPC/EAN als validierte GTIN mit führenden Nullen. Widersprüchliche IDs, abweichende Editionen oder unvollständige Tracklisten verhindern eine eindeutige Zuordnung. Ein einzelner ISRC-Treffer identifiziert kein Album.
4. Eindeutig nur bei einem verbleibenden Kandidaten mit übereinstimmendem Künstler, Titel, Edition und vollständiger Disc-/Trackstruktur sowie passender Release-MBID, GTIN oder vollständiger geordneter ISRC-Liste. Ohne ausreichende Belege als möglicher Treffer kennzeichnen. Mehrere gleichwertige Ausgaben bleiben mehrdeutig. Jahr als Hinweis protokollieren. Fehlende Gegenfelder in Lidarr anhand des Testhosts dokumentieren.

Beispiel für den Diagnosebericht im Testprojekt bei vorhandenen Vergleichsdaten:

```text
Fred V – Misbehaviour (2026) · Single · 1/1 Titel
GTIN 5061002408183 · ISRC GBCJY2601082
Zuordnung: eindeutig · Audioqualität: unbekannt · Download: gesperrt
```

### Lidarr und Sicherheit

`MonochromeIndexer` adaptiert Künstler- und Albumsuchen an den Katalog. Vorgesehene Einstellungen: Katalogbasis, Timeout und Wiederholungen. Der Indexer-Test prüft Erreichbarkeit und Antwortschema mit einer kleinen Katalogsuche. Das Ergebnis bescheinigt ausschließlich Katalogzugriff. RSS bleibt deaktiviert. Release-GUIDs basieren auf Quelle und Release-ID. Indexer-Prioritäten bleiben bei Lidarr.

**Abnahmeschranke:** Im isolierten Host prüfen, ob Lidarr tatsächlich einen nicht greifbaren Vorschautreffer mit unbekannter Qualität unterstützt. Automatische Suchen dürfen in dieser Phase keine greifbaren Releases zurückgeben. Weder ein fehlender Client noch ein unbekanntes Qualitätslabel gelten als Schutz vor manuellem Grab. Falls es keinen verlässlichen Vorschauweg gibt, bleibt die Trefferliste im Diagnosebericht des Testprojekts und der Indexer wird nicht für produktive Installation ausgeliefert. Keine erfundenen Download-URLs, Größen, Qualitätsstufen oder absichtlich fehlschlagenden Clients.

### Tests und Abschluss

- Unit-Tests mit synthetischen Daten: Fred V gegenüber Fred V & Grafix, Gastkünstler, gleiche Titel anderer Künstler, abweichende IDs, fehlende Felder, UPC mit führender Null, Varianten, doppelte Suchtreffer, Mehrfach-CD und fehlende Tracks.
- HTTP-Tests mit simuliertem Transport nur im Testprojekt: Zeitüberschreitung, Abbruch, 429, 5xx, Schemawechsel und Weiterleitungen. Opt-in-Livetest ausschließlich gegen den Katalog, ohne feste Trefferreihenfolge.
- Isolierter Hosttest: Erkennung des Plugins, Test-Button, Sucharten, Qualität unbekannt, keine Queue-Einträge oder Audioanfragen selbst bei manuellem Grab-Versuch. Falls keine Vorschau möglich ist, Einschränkung dokumentieren und stattdessen Diagnosebericht prüfen.
- Akzeptanz: nachvollziehbare Zuordnung für die Referenz, kein falsches Album bei widersprüchlichen Angaben, keine Produktionsänderungen. Keine Veröffentlichung vor gesonderter Freigabe.

## Spätere Phase

Erst nach autorisiertem Audioabruf und Validierung der gelieferten Qualität folgen der native Downloadclient, gemeinsames Protokoll, Blocklist, Fortschritt, Prüfung, Tags und regulärer Import. Die frühere Rückfrage vor Upgrades muss vor Aktivierung automatischer Grabs separat mit Lidarr-Profilen abgestimmt werden. Der konkrete Implementierungsplan folgt nach Freigabe dieses Entwurfs.
