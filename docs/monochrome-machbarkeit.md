# Lidarr.Plugin.Monochrome – Machbarkeit und Planentwurf

Zielrepository: [pashol/Lidarr.Plugin.Monochrome](https://github.com/pashol/Lidarr.Plugin.Monochrome)

Stand 17.12.2026. Lokale Referenz und Live-Katalog geprüft. Keine Installation, kein eigener Audiodownload und keine Änderungen an Lidarr. Der Entwurf steht zur Diskussion.

## Nachtrag: lokale Referenz und Zugangsbedingungen

Die vorgelegte Fassung der Freigabe ist unsigniert und laut Abschnitt 4 erst nach Unterschrift wirksam. Abschnitt 2 beschreibt keine unterstützte Drittanbieter-API, keinen Integrationsschlüssel und keinen unterstützten serverseitigen Sitzungsaufbau ohne Browser. `VITE_PLAYBACK_KEY` ist ausdrücklich keine unterstützte Drittanbieterschnittstelle. Das Dokument wird nicht ins Repository aufgenommen.

Das bereitgestellte `Misbehaviour - Fred V.zip` besteht die ZIP-CRC-Prüfung. FLAC, separates JPEG und M3U sind enthalten. Der Track stimmt über Katalog-ID, ISRC `GBCJY2601082` und Release-UPC `5061002408183` mit Conductor überein. Die zweite Suche über `tracks.monochrome.st` ergab bei Titel-, Künstler- und ISRC-Suchtext keinen bestätigten Treffer. Keine fremde Aufnahme als Ersatz verwenden.

- Stereo, 44.100 Hz, 24 Bit, 9.232.630 Samples pro Kanal, 209,357 s. FFmpeg `astats` meldet 24 aktive Bits. Das belegt weder die Master-Herkunft noch eine garantierte Qualitätsstufe für andere Titel.
- Eingebettetes JPEG 640 × 640 identisch mit `cover.jpg`. Albumartist Fred V, Artist als ein Wert `Fred V; Lottie Jones`, Disc 1, Track 1. Feld `TIDAL_DATA` nennt nur `source.type=catalog`.
- Original-FLAC SHA-256 `87a96a60ee87a9dc7f5d8d5af193ce83920b0f2b4157c3d0df53cf2ad6727534`. `flac -t` meldet LOST_SYNC nach allen Samples. Die MD5 des dekodierten PCM (`5f09036b5908f4fca3313a92751b3d7c`) entspricht STREAMINFO. Letzter Frame ab Byteoffset 47432951, CRC-16 gültig nach 151 Bytes. Eine temporäre Kopie ohne 30 nachgestellte Bytes besteht `flac -t`. Ursache des Anhangs ungeklärt. Original unverändert.
- Testfall für die Implementierung: Bei Strukturfehlern den Import zurückhalten, auch wenn die Samplezahl stimmt. Keine automatische Kürzung. Für CI synthetische Testdaten erzeugen; keine Musikdateien veröffentlichen.
- Direkter Abruf und Vergleich dekodierter Samples sind zurückgestellt. Eine Unterschrift allein würde keinen technischen Zugang schaffen.

## Ergebnis

Ein natives Plugin kann Katalogtreffer abfragen und mit einem eigenen Protokoll an einen Downloadclient vermitteln. Für unbeaufsichtigte Downloads fehlen der Nachweis eines zugelassenen Sitzungszugangs und ein autorisierter Audiotest. Ohne diese Nachweise keine automatische Freigabe von Releases. Ein reiner Indexer mit eigenem Protokoll reicht für den gewünschten Workflow nicht aus.

## Live-Befunde

**MusicGrabber-Gegenprobe, 17.12.2026:** Das unveränderte Python-Modul `monochrome_tracks.py` aus `f57a145` mit den Standardwerten für die Konfiguration isoliert ausgeführt. Die automatische Erkennung scheiterte am Bundle `index-DmOnb-3U.js`. Über den Fallback und die 308-Weiterleitung kamen beide Anfragen mit HTTP 200 zurück. `Fred V Misbehaviour` ergab bei `limit=25` null Treffer, `Misbehaviour` vier, davon zwei gleichnamige Aufnahmen anderer Künstler. `resolve_stream_url` lieferte `None`. Deezer und Conductor bestätigten unabhängig die gesuchte ISRC. Keine Audio-URL ermittelt, daher kein Test des Dateitransfers. Der Befund gilt für diesen Titel und das getestete Modul.

Basis `https://conductor.monochrome.st`. GET ohne Anmeldung, Suchparameter `q` und `limit=3`. Detail-IDs stammen jeweils aus dem Suchergebnis und werden als einzelnes URL-Segment kodiert.

| Suche | Detail | Befund |
|---|---|---|
| `/catalog/search/artists` – Fred V | `/catalog/artists/{id}` | 200/200, Alben und Singles |
| `/catalog/search/tracks` – Fred V Misbehaviour | `/catalog/tracks/{id}` | 200/200, Fred V und Lottie Jones, ISRC GBCJY2601082, `playable=true` |
| `/catalog/search/releases` – Fred V Luminous | `/catalog/releases/{id}` | 200/200, UPC 5061002401566, 13 von 13 Tracks |
| `/catalog/search/releases` – Fred V Misbehaviour | `/catalog/releases/{id}` | 200/200, SINGLE, 1 Track, 27.11.2026 |

`/catalog/search/albums` ergab 404. Der frühere Abruf von `/v2/play/{trackId}?q=lossless` ohne Sitzung ergab 401 `SESSION_REQUIRED`. Keine Audiodaten geladen. `playable`, FLAC-Anzeige und Katalogtreffer belegen weder Downloadberechtigung noch tatsächliches Format. Keine MBIDs in den geprüften Detailfeldern. Keine Quotenangaben in den geprüften Suchantworten; kein Belastungstest.

## Quellen und Grenzen

- [Monochrome v2](https://github.com/monochrome-music/monochrome/tree/6b319c58c19bd6c6b3a925db07e8628a22a94745/src/engine): `api/http.ts`, `search.ts`, `catalog.ts` entsprechen den beobachteten Katalogpfaden. Fester Host, abweichende Katalogbasis im Entwicklermodus. Kein bestätigtes Discovery-Protokoll. `api/normalize.ts:67` setzt die Anzeige pauschal auf `LOSSLESS`. `downloads/source.ts` verwendet denselben Abruf wie die Wiedergabe.
- [Sitzung](https://github.com/monochrome-music/monochrome/blob/6b319c58c19bd6c6b3a925db07e8628a22a94745/src/engine/api/session.ts#L43-L76): `POST /session` mit Turnstile-Token oder konfiguriertem `VITE_PLAYBACK_KEY`. Der Code belegt keine Ausgabe von Schlüsseln für Drittanbieter. Kein Einsatz von Lidarr-Zugangsdaten, kopierten Websitzungen oder Challenge-Umgehung.
- [Wiedergabe](https://github.com/monochrome-music/monochrome/blob/6b319c58c19bd6c6b3a925db07e8628a22a94745/src/engine/api/listen-source.ts): `low`, `high`, `lossless`; keine eigene Hi-Res-Stufe belegt. Der Client erwartet URL und optionale Angaben zu Quelle und Qualität. Er wartet bei 429 bis zu sechsmal anhand `Retry-After` (1–60 s, Standard 5 s), bei Netzwerkfehlern bis zu zwei Wiederholungen. Dies sind Clientregeln, keine Serverquoten.
- `storage/settings-schema.ts:58` nennt `newapi`, `fallback`, `fallback2`, `index`. Die tatsächlichen Lieferanten sind nicht bestätigt. TIDAL-Tag-Namen, externe Metadatendienste und Anbieter anderer Plugins belegen keine Audioherkunft.
- [Monochrome main](https://github.com/monochrome-music/monochrome/tree/4cb46661f1ae0533d8e052859f48ffc2a3b90bbb) enthält ältere `js/api.js`- und `instances.json`-Logik. Apache-2.0 auf main; im geprüften v2-Root fehlt eine Lizenzdatei. Keine Übernahme von v2-Code.
- [MusicGrabber](https://github.com/dbv111m/musicgrabber/tree/f57a14546e5df9ee7854d22d45a7340b288b10e8): `monochrome_tracks.py` ermittelt die Basis aus Web-Assets, speichert sie sechs Stunden und kennt `/track/{id}`. Die Suche über `tracks.monochrome.st` leitete live per 308 zu `apiv2.monochrome.st/default/search/tracks` weiter (200). Keine bestätigte Gleichheit der IDs oder Audioverträge mit Conductor. Die dort beschriebene 16/44,1-Qualität ist unbestätigt. `monochrome.py` nutzt u. a. Deezer-Metadaten und ISRC; `downloads.py` prüft Größe, Dauer und Codec. Unlicense für Software, keine Musikrechte.

## Lidarr

mcparr meldet `3.1.2.4913`. [Lidarr plugins](https://github.com/Lidarr/Lidarr/tree/e42a7ca4fd633e021d69da7daa0368b870b0282e) verwendet .NET 8, GPLv3. Versionsreihe passend; Binärkompatibilität und Installation ungeprüft. Lokal sind `flac` und `ffprobe` vorhanden, `dotnet` fehlt im PATH. Keine zusätzlichen Laufzeitdienste vorgesehen.

[Qobuz](https://github.com/TrevTV/Lidarr.Plugin.Qobuz/tree/1c3ff72ec7612a0bdc64f2a907079762a8a60b24) und [Tidal](https://github.com/TrevTV/Lidarr.Plugin.Tidal/tree/d9f03156e519ee1c9f7fe5114318302d86288e11) verwenden Lidarr-Submodul `53132987a13fff40fb6262c479193b37caeb38de`, `Plugin`, `HttpIndexerBase`, Requestgenerator, Parser, `IDownloadProtocol`, Blocklist und `DownloadClientBase`. Release-GUID aus Anbieter, Album und Qualität; separate Job-ID. Tidal löst Tracktreffer zu Alben auf. Beide verwenden speicherbasierte Queues und paketieren per ILRepack. Keine eigenständige Root-Lizenz in beiden Referenzen gefunden. Eigenständige Implementierung unter GPLv3 vorgeschlagen; Abhängigkeiten und Lizenzhinweise vor Veröffentlichung einzeln prüfen.

Lidarr bietet dem Indexer Künstler- und Albumsuchen. Titelsuche daher intern zur Zuordnung zu Releases, kein zusätzliches freies Suchfeld ohne Core-Änderung. Automatische und interaktive Suche über Lidarr, kein RSS-Versprechen. Prioritäten und Profile bleiben bei Lidarr. Der vorhandene mcparr steuert Lidarr; Plex bleibt unverändert. Die frühere Rückfrage vor Upgrades ist im nativen automatischen Ablauf nicht garantiert. Für manuelle Upgrade-Freigabe automatische Upgrades im Profil ausschließen und interaktiv auswählen; Zusammenspiel im Testsystem prüfen.

## Vorgeschlagene Reihenfolge und Abnahmekriterien

1. **Zugang klären.** Anbieterfreigabe für unbeaufsichtigten Zugriff und einen freigegebenen Testtitel beschaffen. In einer isolierten Umgebung Sitzung, Ablauf, Erneuerung und Download testen. Codec, Sample-Rate, Bittiefe, Dauer, vollständige Decodierbarkeit und Prüfsumme protokollieren. Für Hi-Res einen entsprechenden Referenztitel separat prüfen. FLAC allein beweist keine verlustfreie Herkunft. Ohne Zugang keine Zusage für den Downloadclient.
2. **Hostvertrag prüfen.** .NET-8-SDK und Lidarr-Referenzen passend zum Testhost fixieren. In isolierter Lidarr-Kopie ohne produktive Daten Plugin-Erkennung, identisches Protokoll für Indexer, Blocklist und Client sowie beide Test-Buttons prüfen. Keine produktiven Attrappen.
3. **API und Matching.** Separate C#-Komponenten für Katalog, Sitzung und Audio. Versionierte HTTPS-Standardbasis und validierte manuelle URL; keine automatische Ausführung fremder Skripte. Sitzung nur zum autorisierten Host senden. UPC, optionale MBIDs, ISRC-Liste, Künstler, Titel, Edition, Jahr, Disc- und Trackzahl vergleichen. Widersprüche und Mehrdeutigkeit von automatischer Auswahl ausschließen. Tracktreffer per Release-ID deduplizieren. Tests mit Singles, Gastkünstlern, Deluxe-, Explicit- und Multi-Disc-Versionen.
4. **Indexer und Qualität.** Stabile Release-IDs, parsebare Titel, echte Lidarr-Qualitätswerte. Vor automatischem Grab muss die angebotene Qualitätsstufe belastbar sein. Falls nur unbekannte Qualität vorliegt, Verhalten mit Lidarr-Profilen testen und automatische Grabs sperren. Kein erfundenes Hi-Res, keine stillen Downgrades. Indexer-Test prüft Katalog und Antwortschema, Client-Test separat Zugang und Schreibrechte.
5. **Downloads und Import.** Konfigurierbarer Arbeitsordner außerhalb der Bibliothek, begrenzte Parallelität pro Client, Abbruch, Timeout, begrenzter Backoff mit `Retry-After`, keine Endlosschleife bei 401/403. Jobs auf Platte wiederherstellen; keine Sitzungen oder signierten URLs persistieren. Fortschritt und Fehler über `GetItems()`. Native FLAC-Daten ohne Transcoding validieren, Tags und Cover einbetten, Disc-/Trackreihenfolge und Dateipfade prüfen. Erst vollständige, geprüfte Alben atomar freigeben und `OutputPath` melden. Lidarr importiert und benennt um.
6. **Freigabe.** NUnit-Tests für Matching, Protokollrouting, 429, Abbruch, Neustart, unvollständige Transfers und Qualitätsabweichungen. Isolierter End-to-End-Test inklusive Queue, Import und Dubletten. Geheimnisse, Querystrings und signierte URLs aus Logs halten. SDK, Abhängigkeiten und Build-Eingaben fixieren, zwei saubere Builds vergleichen. GitHub Actions: Build, Tests, Release-Tag, ZIP mit `net8.0.zip` im Namen und Plugin-DLL im ZIP-Stamm, getestete Mindestversion im Release-Text. GitHub-URL-Installation, Neustart und Deinstallation im Testhost verifizieren. README mit Voraussetzungen, Grenzen und Konfiguration. Produktion nur nach eigener Freigabe.
