# Lidarr.Plugin.Monochrome – Katalog Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Alben und Singles eindeutig zuordnen und die Grenzen einer sicheren Lidarr-Vorschau belegen.

**Architecture:** Der Katalogclient liefert typisierte Daten an eine netzwerkfreie Zuordnung. Ein schmaler Hostadapter verwendet dieselbe Suchlogik wie der Diagnosebericht. Die Vorschau bleibt standardmäßig gesperrt.

**Tech Stack:** C#, .NET 8, System.Text.Json, HttpClient, TimeProvider, NUnit, Lidarr plugins 3.1.2.4913.

**Spec:** [Freigegebener Entwurf](../specs/2026-12-17-monochrome-katalog-design.md) und [Recherche](../../monochrome-machbarkeit.md).

## Global Constraints

- Repository `pashol/Lidarr.Plugin.Monochrome`. Nur lokale Commits. Keine Änderungen an produktivem Lidarr, Musikbibliothek, Plex oder mcparr.
- Ausschließlich synthetische Testdaten. Keine PDF-, Musik-, Sitzungs- oder Zugangsdaten im Git. Live-Katalogtest deaktiviert bis zur Klärung der Nutzungsbedingungen.
- Keine Browser, zusätzlichen Container, dauerhaften Dienste, Core-Patches, Wiedergabeanfragen, Downloadclients, RSS oder erfundenen Releaseangaben.
- Quelle `https://conductor.monochrome.st/catalog`. 15 s pro Anfrage, zwei Wiederholungen, maximal zwei gleichzeitige Anfragen pro Instanz, 45 s Gesamtbudget. Erfolgscache fünf Minuten.

## Review Focus

1. Ein manueller API-Grab darf die Sperre der Oberfläche nicht umgehen.
2. IDs mit `:`, `/` oder Punktsegmenten dürfen die Katalogbasis nicht verändern.
3. Widersprüchliche Editionen dürfen trotz identischer ISRC nicht zusammenfallen.
4. Ein Fehler bei der zweiten Disc darf kein eindeutiges Teilalbum ergeben.
5. Ein langes `Retry-After` darf weder das Zeitbudget überschreiten noch verfrühte Anfragen auslösen.

---

## Dateistruktur

Alle Pfade relativ zum Repository. `P` = `src/Lidarr.Plugin.Monochrome`, `T` = `tests/Monochrome.Tests`, `H` = `tests/Monochrome.HostTests`. Katalog und Matching liegen in `P/Catalog` und werden für Offline-Tests als verknüpfte Quelldateien in `T` kompiliert. Der Hosttest lädt die tatsächlich gebaute Plugin-DLL. Keine Abhängigkeit der Produktion von Testprojekten.

### Task 1: Hostvertrag und Grenzen der Vorschau

**Dateien:** Neu `global.json`, `.gitignore`, `H/Monochrome.HostTests.csproj`, `H/HostContractTests.cs`, `H/PreviewPolicyTests.cs`, `P/PreviewPolicy.cs`, `docs/host-contract.md`.

**Schnittstelle:** `PreviewPolicy.CanPublish(bool interactive, bool verifiedHostProtection) : bool`. `verifiedHostProtection` ist eine interne Buildentscheidung, keine Benutzereinstellung.

- [ ] .NET-8-SDK lokal isoliert bereitstellen, exakte Version und NuGet-Lockdateien fixieren. Testhost aus vertrauenswürdigen Binärdateien der Zielversion in separatem temporärem Datenverzeichnis auf Loopback einrichten. Keine produktiven Konfigurationen kopieren. Fehlt der exakte Build, Hostfreigabe sperren und nur Offline-Tests fortsetzen.
- [ ] Gegen `plugins`-Referenz `e42a7ca` und verfügbare Zielassemblies `IIndexer.Fetch`, `SearchCriteriaBase.InteractiveSearch`, `ReleaseInfo`, `ReleaseResource.DownloadAllowed` und `ReleaseController` bis `DownloadService.DownloadReport` verfolgen. Im Hostvertrag festhalten, ob der Indexer eine vom Server erzwungene Sperre setzen kann. Bei fehlendem Nachweis `false` festlegen.
- [ ] Tests schreiben:
```csharp
[TestCase(false, true, false)]
[TestCase(true, false, false)]
[TestCase(true, true, true)]
public void PublishRequiresBoth(bool interactive, bool protection, bool expected) =>
    Assert.That(PreviewPolicy.CanPublish(interactive, protection), Is.EqualTo(expected));
```
- [ ] `dotnet test tests/Monochrome.HostTests --filter PublishRequiresBoth` → zuerst fehlende Policy, dann `CanPublish` als Konjunktion implementieren und erneut ausführen → drei grüne Fälle. Hostvertrag separat per Reflection auf beide `Fetch`-Überladungen prüfen; fehlender Host ist ein dokumentierter Blocker.
- [ ] `git add global.json .gitignore tests/Monochrome.HostTests src/Lidarr.Plugin.Monochrome/PreviewPolicy.cs docs/host-contract.md` und `git commit -m "test: pin Lidarr host contract and guard preview publication"`.

### Task 2: HTTP-Vertrag und Fehlerverhalten

**Dateien:** Neu `T/Monochrome.Tests.csproj`, `T/CatalogClientTests.cs`, `T/ScriptedHandler.cs`, `P/Catalog/CatalogOptions.cs`, `P/Catalog/MonochromeCatalogClient.cs`, `P/Catalog/CatalogModels.cs`.

**Schnittstellen:** `CatalogOptions(Uri BaseUri, TimeSpan Timeout, int Retries)`. `MonochromeCatalogClient(HttpClient http, CatalogOptions options, TimeProvider clock)`. `Task<IReadOnlyList<Hit>> SearchAsync(Kind kind, string query, int limit, CancellationToken ct)` und `Task<Detail?> GetAsync(Kind kind, string id, CancellationToken ct)`. `Kind` = Artist, Release, Track. `Hit` trägt ID, Name, Künstler und optionale Release-ID. `Detail` enthält zusätzlich typabhängige Release-Verweise, Ausgabe, Jahr, GTIN, optionale MBIDs, deklarierte Disc-/Titelzahlen und geordnete Tracks mit Disc, Position, ISRC.

- [ ] Synthetische JSON-Antworten im Testhandler anlegen. Assertions in `CatalogClientTests`:
```csharp
Assert.That(handler.Paths, Is.EqualTo(new[]{"/catalog/tracks/x%3Aa%2Fb"}));
Assert.That(handler.PeakConcurrency, Is.LessThanOrEqualTo(2));
Assert.That(handler.Attempts, Is.EqualTo(3)); // 503, 502, 200
Assert.That(handler.Attempts, Is.EqualTo(1)); // separater Fall: 429, Retry-After 90 s
```
- [ ] `dotnet test tests/Monochrome.Tests --filter CatalogClientTests` → fehlender Client. Implementieren: ausschließlich HTTPS ohne Credentials, Query oder Fragment; Redirects aus, Punktsegmente abweisen, IDs als ein Segment kodieren. Pluralpfade `artists`, `releases`, `tracks` unter `/search/` mit `q`, `limit` und direkt unter Basis für Details. Pflichtfelder je Typ prüfen. Nur Detail-404 liefert `null`.
- [ ] Tests für 401/403, ungültiges JSON, leere Treffer, fremden Redirect, Timeout und Abbruch ergänzen. Vor Implementierung muss jeder Fehlerfall fehlschlagen. Bei 429 `Retry-After` als Datum oder Sekunden beachten, andernfalls bei temporären Fehlern 500/1000 ms plus 0–250 ms Zufall. Abbruch durchreichen. Erfolgsdaten nach Basis und Anfrage maximal 256 Einträge für fünf Minuten halten. Mit Testuhr `Assert.That(handler.Attempts, Is.EqualTo(2))` für identische Anfragen zu Minute 0, 4 und 6 prüfen.
- [ ] `dotnet test tests/Monochrome.Tests --filter CatalogClientTests` → alle Fälle grün, keine externen Anfragen.
- [ ] `git add src/Lidarr.Plugin.Monochrome/Catalog tests/Monochrome.Tests` und `git commit -m "feat: validate catalog responses and bound requests"`.

### Task 3: Ausgaben und Aufnahmen vergleichen

**Dateien:** Neu `P/Catalog/MonochromeReleaseMatcher.cs`, `T/ReleaseMatcherTests.cs`, `T/CatalogExamples.cs`.

**Schnittstelle:** `MatchResult Match(Detail wanted, IReadOnlyList<Detail> candidates)` mit `Status` = `Exact`, `Possible`, `Ambiguous`, `Conflict`, `None` und Gründen je Kandidat. Verwendet `Detail` aus Aufgabe 2.

- [ ] In `ReleaseMatcherTests` separate synthetische Fälle anlegen:
```csharp
Assert.That(Match(single, [sameWithGuest]).Status, Is.EqualTo(Status.Exact));
Assert.That(Match(single, [differentPrimaryArtist]).Status, Is.EqualTo(Status.Conflict));
Assert.That(Match(single, [deluxeSameIsrc]).Status, Is.EqualTo(Status.Conflict));
Assert.That(Match(twoDiscs, [missingDisc]).Status, Is.Not.EqualTo(Status.Exact));
Assert.That(Match(single, [editionA, editionB]).Status, Is.EqualTo(Status.Ambiguous));
Assert.That(Match(single, [noIds]).Status, Is.EqualTo(Status.Possible));
```
- [ ] `dotnet test tests/Monochrome.Tests --filter ReleaseMatcherTests` → fehlender Matcher.
- [ ] `Match` implementieren. Unicode NFC, Leerzeichen und Großschreibung normalisieren. Hauptkünstler, Titel, Edition, explizite Version und Discstruktur vergleichen. IDs gleicher Art mit Konfliktvorrang; GTIN-Prüfziffer vor Linksauffüllung auf 14 Stellen validieren. Ein eindeutiger Kandidat benötigt passende Release-MBID, GTIN oder vollständige geordnete ISRC-Liste. Release-Group allein reicht nicht. Fehlende Angaben konservativ behandeln, Jahr nur als Hinweis.
- [ ] Zusätzliche Tests für führende Nullen, falsche Prüfziffer, vertauschte Tracks, gleiche Gruppe bei abweichender Release-MBID, Live/Remaster und zwei unterschiedliche Künstlernamen aus dem Entwurf. `dotnet test tests/Monochrome.Tests --filter ReleaseMatcherTests` → grün.
- [ ] `git add src/Lidarr.Plugin.Monochrome/Catalog tests/Monochrome.Tests` und `git commit -m "feat: distinguish recordings and release editions"`.

### Task 4: Suchablauf und Diagnosebericht

**Dateien:** Neu `P/Catalog/CatalogSearch.cs`, `T/CatalogSearchTests.cs`, `T/DiagnosticReport.cs`, `T/LiveCatalogTests.cs`.

**Schnittstellen:** `CatalogSearch(MonochromeCatalogClient client, MonochromeReleaseMatcher matcher, TimeProvider clock)`; `Task<SearchResult> FindAsync(Kind kind, Detail wanted, CancellationToken ct)`; `SearchResult` trägt `Complete`, Kandidaten und Zuordnung. `DiagnosticReport.Render(SearchResult result) : string` existiert nur im Testprojekt.

- [ ] `CatalogSearchTests` mit Testhandler schreiben:
```csharp
Assert.That(result.Candidates.Select(x => x.Id), Is.EqualTo(new[]{"r1","r2"}));
Assert.That(partial.Complete, Is.False);
Assert.That(partial.Match.Status, Is.Not.EqualTo(Status.Exact));
Assert.That(DiagnosticReport.Render(result), Does.Contain("Audioqualität: unbekannt · Download: gesperrt"));
```
- [ ] `dotnet test tests/Monochrome.Tests --filter CatalogSearchTests` → fehlende Suche. `FindAsync` für Release zunächst mit Künstler und Album, nur bei leerer Liste zusätzlich Tracks suchen. Bei Artist eindeutige Künstleridentität vor Detailabruf und anschließend Alben und Singles auswerten. Tracksuche stets auf Release auflösen. Limit 25, identische Release-IDs vor Detailabruf deduplizieren, Reihenfolge erhalten.
- [ ] 45-s-Budget mit verknüpftem CancellationToken und Testuhr prüfen. Bei Budgetablauf, abgeschnittener Liste oder fehlenden Details `Complete=false`; externen Abbruch weiterreichen. Zeitüberschreitung beim zweiten Release darf kein sicheres Gesamtergebnis liefern. Diagnose mit Disc-/Trackzahl, Gründen und unbekannter Qualität ausgeben.
- [ ] `dotnet test tests/Monochrome.Tests --filter CatalogSearchTests` → grün. Einen separaten `[Explicit]`-Katalogtest für die Referenz-ISRC unabhängig von Trefferreihenfolge anlegen, bis zur Freigabe nicht starten. Kein Audioendpunkt im Testhandler zulässig.
- [ ] `git add src/Lidarr.Plugin.Monochrome/Catalog tests/Monochrome.Tests` und `git commit -m "feat: resolve catalog searches and explain uncertain matches"`.

### Task 5: Isolierte Lidarr-Integration und Abnahme

**Dateien:** Neu `P/Lidarr.Plugin.Monochrome.csproj`, `P/Plugin.cs`, `P/MonochromeIndexer.cs`, `P/MonochromeSettings.cs`, `P/MonochromeDownloadProtocol.cs`, `H/IndexerTests.cs`, `H/PreviewHostTests.cs`, `README.md`. `docs/host-contract.md` mit Resultaten aktualisieren.

**Schnittstellen:** `MonochromeIndexer : IndexerBase<MonochromeSettings>` mit `Task<IList<ReleaseInfo>> Fetch(AlbumSearchCriteria searchCriteria)`, gleicher Überladung für `ArtistSearchCriteria`, `FetchRecent()` und `protected override Task Test(List<ValidationFailure> failures)`. Nutzt Aufgaben 1 und 4. Nur mit verfügbarem isolierten Host starten.

- [ ] Tests vor Adapter schreiben:
```csharp
Assert.That(await indexer.Fetch(automaticAlbum), Is.Empty);
Assert.That(await indexer.Fetch(automaticArtist), Is.Empty);
Assert.That(indexer.SupportsRss, Is.False);
Assert.That(await indexer.FetchRecent(), Is.Empty);
Assert.That(queueAfter, Is.EqualTo(queueBefore));
Assert.That(audioRequests, Is.Zero);
```
- [ ] `dotnet test tests/Monochrome.HostTests --filter IndexerTests` → fehlender Adapter. Zielassemblies ohne Kopieren von Lidarr-Core referenzieren. Plugin-Metadaten, Katalogbasis, Timeout, Wiederholungen und Test-Button für eine kleine Katalogabfrage implementieren. Im Testhost nur synthetischen lokalen HTTPS-Testserver verwenden. Keine fremden URLs oder Antwortinhalte protokollieren.
- [ ] Automatische Suche und unsichere Vorschau vor jeder Veröffentlichung abbrechen. Nur bei positivem Nachweis aus Aufgabe 1 interaktive Kandidaten mit stabiler GUID aus Quelle und Release-ID, unbekannter Qualität und ohne Download-URL abbilden. Keine Freischaltung über die Settings. Sonst ausschließlich Testbericht, keine Verteilung des Adapters.
- [ ] `dotnet test tests/Monochrome.HostTests` → Plugin-Erkennung, Test-Button bei Erfolg und Schemafehler, beide Suchtypen und Queue prüfen. Wenn Treffer sichtbar sind, manuelle Übernahme über Oberfläche und API im Testhost versuchen; beide müssen vor `DownloadReport` gesperrt sein. Andernfalls Vorschau deaktivieren und Tests erneut ausführen.
- [ ] `dotnet test tests/Monochrome.Tests` → Offline-Suite grün. `git diff --check` → keine Formatfehler. Hostversion, fehlende Vergleichsfelder, Vorschauergebnis, Einschränkungen und Testbefehle dokumentieren. Keine Releases oder Installation in Produktion.
- [ ] `git add src/Lidarr.Plugin.Monochrome tests/Monochrome.HostTests README.md docs/host-contract.md` und `git commit -m "feat: verify catalog adapter in isolated Lidarr host"`.
