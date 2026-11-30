# Code Review – gesamte WawiCallPro-Solution

Erstprüfung: 27.11.2026. Branch `feature/mail-connectors`, Ausgangscommit `94d43d8`
(„Pin the warning-free local CSCore revision“) **plus nicht committeter Arbeitsbaum**
(48 geänderte Dateien, 3 gelöschte Repository-Dateien).
Ziel ist die eigene Solution [WawiCallProSolution.sln](../WawiCallProSolution.sln). Ausgenommen sind
die Fremdquellen unter `src/` und die externen Quantarix-Projekte; diese werden nur dort betrachtet,
wo WawiCallPro direkt von ihrem Verhalten abhängt.

**Prüftiefe (ehrliche Abgrenzung):** Phasen 0–7 beruhen auf solutionweitem Build, Testläufen,
Musterprüfungen über alle eigenen Projekte und gezielt gelesenen Einzeldateien. Daraus folgt keine
vollständige inhaltliche Durchsicht. Die Durchsicht Projekt für Projekt läuft in
[Teil B](#teil-b--durchsicht-projekt-für-projekt). Ein Projekt gilt erst dann als vollständig geprüft,
wenn sein Abschnitt dort ✅ trägt.

Grundlage sind die verbindlichen Regeln aus [AGENTS.md](../AGENTS.md), die
[CRA-Arbeitsanweisung](../../_Agents/CRA-Anleitung-fuer-AGENTS.md) und für DevExpress-Fragen die
offizielle DevExpress-Dokumentation (dxdocs, WinForms 26.1).

## Nachprüfung am 29.11.2026

Die Nachprüfung bezieht sich auf Commit `848ccaa` und die zu diesem Zeitpunkt sichtbaren
lokalen Änderungen zu DB-02. Abgeglichen wurden die 40 direkt eingetragenen Projekte mit
Projektdateien im Repository außerhalb von `src/` sowie deren Build-, CI- und Testanbindung.
Die gezielte Quellcodeprüfung umfasste insbesondere den Mailimport, Aufnahmekonvertierung,
Datenbank-Transaktionen, die Historie und die Test- und Projektgrenzen. Die physisch unter
`ThirdParty/` liegende DTMF-Anbindung blieb wie in der Erstprüfung im Umfang. Der Code in
`src/` und in Schwester-Repositories war ausgenommen. Ihre Referenzen aus der eigenen
Solution und aus den Buildskripten waren Teil der Prüfung.

Neu sind OF-03 bis OF-05, UT-05 und CI-01 bis CI-03. Ihre Auswirkungen sind aus den
referenzierten Codepfaden abgeleitet. Der Teststand unten stammt aus der Erstprüfung und
den dokumentierten Folgefixes. Die Nachprüfung war statisch.

## Legende und Abhaken

- ⬜ offen · 🟨 teilweise · ✅ erledigt und geprüft · ➖ bewusst nicht umgesetzt (Begründung in der Zeile ergänzen)
- Schwere: **Hoch** = Datenverlust-, Sicherheits- oder Repository-Risiko · **Mittel** = Regelverstoß
  oder Fehler mit realistischer Auswirkung · **Niedrig** = Robustheit/Konsistenz · **Info** = geprüft, konform
- Einen Punkt erst auf ✅ setzen, wenn Fix, Build (Debug, Pro) und passende Tests abgeschlossen sind.
  Eine Phase erhält ✅ in der Überschrift, wenn alle Punkte ✅ oder ➖ sind. Fix und Planaktualisierung
  gemeinsam pro Punkt committen.

## Ausgangsbefund (Prüfungen dieses Reviews)

| Prüfung | Ergebnis |
|---|---|
| `dotnet build WawiCallProSolution.sln -c Debug` (Pro, Arbeitsbaum) | ✅ erfolgreich, 0 Fehler, 0 Warnungen |
| Tests (Debug, Pro, `--no-build`): Core, Telephony, Interfaces, Utilities, Database | ✅ bestanden |
| Tests: Automation | ✅ bestanden |
| Tests: Office (2), Console (3), Plugins.Lexware.Pro (4 Fälle) | ❌ **9 Fehlschläge**, siehe Phase 1 (T-01 bis T-03) – ✅ behoben 28.11.2026 |
| App.Tests (GUI-nah) | bewusst nicht gestartet (keine sichtbaren Tests ohne Absprache) |
| FinOffice-Build/-Tests | nicht ausgeführt (nur auf ausdrücklichen Auftrag) |
| Datenbank-Provider gegen echte Engines | nicht ausgeführt, siehe R-05/R-07 |

---

## Phase 0 – Arbeitsbaum sichern ✅

Der Arbeitsbaum vom 27.11.2026 mischte Paketupdates, Code-Cleanup, eine Designer-Neuserialisierung
und das Löschen zentraler Repository-Dateien. Die Punkte unten halten diesen Ausgangsbefund
und die jeweiligen Folgearbeiten fest.

- ✅ **R-01 · Hoch · Repository** – `.gitignore`, `.editorconfig` und `.gitattributes` sind gelöscht und
  zusätzlich aus dem Solution-Ordner „Solution Files“ entfernt (`WawiCallProSolution.sln`, Diff −3 Zeilen).
  Folgen: `bin/`, `obj/`, `.idea/`, `.artifacts/` erscheinen als untracked und können versehentlich committet
  werden; `appsettings.Local.json`, `*.snk`, `*.pfx` und `connection.local.json` sind nicht mehr ausgeschlossen
  (Geheimnisrisiko); Code-Style- und Zeilenendregeln fehlen. Mehrere geänderte Dateien liegen inzwischen mit LF
  vor (Git-Warnung „LF will be replaced by CRLF“ u. a. bei `Program.cs`, `AppApplicationContext.cs`, `LexwarePlugin.cs`).
  → `git checkout HEAD -- .gitignore .editorconfig .gitattributes`, die Solution-Einträge wiederherstellen und
  die Zeilenenden der betroffenen Dateien normalisieren. Klären, welches Werkzeug die Dateien entfernt hat.
  - ✅ Erledigt 28.11.2026: Die Löschung war in `93ccede` („Projekt bereinigen“) committet. Alle drei Dateien
    sind aus `93ccede^` wiederhergestellt und wieder unter „Solution Files“ eingetragen. Die Ignore-Zeilen für
    `src/CSCore`, `src/NAudio` und `src/libphonenumber-csharp` sind entfallen, weil diese Ordner seit
    `fe16006` Submodule sind. 59 inzwischen eingecheckte, wieder ignorierte Dateien (`.artifacts/`, `.idea/`,
    `WawiCallProSolution.sln.DotSettings.user`) sind aus dem Index genommen und liegen weiter auf der Platte.
    Die Blobs im Repository waren bereits normalisiert (`git add --renormalize` ohne Änderung). 753 Arbeitskopien
    sind entsprechend `.editorconfig`/`.gitattributes` auf CRLF bzw. bei `eol=lf` auf LF umgestellt.
    Solution-Build Debug/Pro: 0 Fehler, 0 Warnungen.
- ✅ **R-02 · Hoch · Sicherheit/Regel** – [`WawiCallPro.App/appsettings.json`](../WawiCallPro.App/appsettings.json)
  enthält im Arbeitsbaum `LexwareApi.ClientKey = "{C6778DBF-…}"` im Klartext (HEAD: `""`). Laut AGENTS.md
  wird `LexwareApiClientKeyPro` ausschließlich durch die Debug-Pro-Buildaktion **verschlüsselt** in die
  *Ausgabe*-appsettings übernommen; die Quellvorlage bleibt leer und Velopack-/Release-Ausgaben dürfen keinen Key
  enthalten (`appsettings.json` wird per `CopyToPublishDirectory` veröffentlicht). Zusätzlich wurden die
  Abschnitte `PrintDialog`/`PrintForms` entfernt und `LexwareApi` umsortiert.
  → ClientKey in der Quelle auf `""` zurücksetzen; das Entfernen der Druckabschnitte nur als eigenen,
  begründeten Commit übernehmen, falls gewollt. Prüfen, ob eine Buildaktion die Quelldatei statt der
  Ausgabedatei beschrieben hat (`scripts/initialize-appsettings.ps1`, Targets in `Directory.Build.targets`).
  - ✅ Erledigt 28.11.2026: Der Klartextwert war in `93ccede` committet. Die Vorlage enthält wieder `"ClientKey": ""`.
    Weil `scripts/initialize-appsettings.ps1` nur einen leeren Key provisioniert, hatte der Klartextwert die
    Verschlüsselung in der Ausgabe verhindert. Nach dem Debug/Pro-Build steht in der Ausgabe ein frisch
    verschlüsselter Wert, der zum `LexwareApiClientKeyPro` aus `Solution.props` entschlüsselt (geprüft).
    Die Abschnitte `PrintDialog` und `PrintForms` bleiben entfernt, da sie im Code nicht verwendet werden (LxTranslate-Rest).
    Tests: `ApplicationSettingsFilesTests`, `TemplateSettingsTests` (9/9), `ClientKeyExitTests`, `VelopackStartupTests` (5/5).
- ✅ **R-03 · Mittel · Pro ist die Standard-Produktlinie** – Der Kommentar in
  [`Solution.props`](../Solution.props) entspricht dem Pro-Standard. Der gemeinsame Resolver für
  Batch und Velopack liefert Pro. Die editionsspezifischen Wrapper übergeben ihre Produktlinie
  explizit. App und Konsole bauten in Pro Debug mit 0 Warnungen und 0 Fehlern.
- ✅ **R-04 · Mittel · Designer-DPI** –
  [`LexwareSettingsPage.Designer.cs`](../WawiCallPro.Plugins.Lexware.Pro/LexwareSettingsPage.Designer.cs) wurde vom
  Designer neu serialisiert: `AutoScaleDimensions` 7F×15F → **9F×19F**, neue `Margin = 4`, `Size (0, 266)`,
  Kindgrößen `(1, 58)`/`(1, 208)`, `RowStyle()` statt `AutoSize`. Das ist die in AGENTS.md beschriebene
  Designer-DPI-Drift („Unbeabsichtigte Größenänderungen durch abweichende Designer-DPI nicht mitcommitten“).
  Leere `RowStyle()` entspricht zwar `SizeType.AutoSize`, die Skalierungsbasis ändert sich aber für die gesamte View.
  → Datei auf HEAD zurücksetzen oder in einer Designer-Sitzung mit 96 DPI/Standard-Schrift neu speichern; danach
  Einstellungsdialog-Tab „Lexware“ gezielt visuell prüfen (`LX_UI_AUDIT_SURFACES=FrmSettings`).
  - ✅ Die Designerfassung mit 7F×15F ist wiederhergestellt. Pro Debug baut warnungsfrei.
    Der isolierte Lexware-Dialogtest prüfte Basic und Office 2019 Black mit kleiner und großer
    Schrift, 900 Pixel Dialogbreite und simulierter 150-%-Skalierung. Die gerenderten Ansichten
    zeigen bündige Eingabefelder und erreichbare Schaltflächen.
- ✅ **R-05 · Mittel · Abhängigkeiten** – Paketupdates im Arbeitsbaum: `Microsoft.Extensions.*`,
  `Microsoft.Data.Sqlite`, `System.Security.Cryptography.Pkcs` 10.0.14 → 11.0.0, `Npgsql` 10.0.3 → 11.0.0,
  **`MySqlConnector` 2.6.2 → 3.0.0 (Major)**, `Microsoft.Data.SqlClient` 7.1.1 → 7.1.2, `Dapper` 2.1.89 → 2.1.100,
  `Google.Apis.Auth` 1.72 → 1.78, MSTest 4.5.2 → 4.5.3 (Office.Tests erhält neu ein explizites Update).
  → Als eigenen Commit führen; Release Notes von MySqlConnector 3 und Npgsql 11 auf Breaking Changes prüfen;
  `scripts/test-database-providers.ps1` gegen SQLite, PostgreSQL, SQL Server, **MySQL und MariaDB getrennt**
  ausführen; SBOM/Lizenzliste (CRA) aktualisieren.
  - Die Updates sind seit `93ccede` im Repository. Ältere PostgreSQL-Verbindungsstrings bleiben im
    Betrieb und im Einrichtungsassistenten verwendbar. Beim Lesen werden die in Npgsql 11 entfernten
    Multiplexing- und Write-Coalescing-Schlüssel entfernt. Der Migration-Lock nutzt weiterhin eine
    eigene Verbindung ohne Pooling. MySqlConnector 3 unterstützt .NET 11. Die Anwendung verwendet
    keine Datenbankwechsel auf gepoolten Verbindungen und deaktiviert Auto-Enlistment.
    [Npgsql 11](https://www.npgsql.org/doc/release-notes/11.0.html) ·
    [MySqlConnector 3](https://mysqlconnector.net/overview/version-history/#300)
  - Pro Debug baute App und Konsole ohne Warnungen und Fehler. Die Abnahme bestand mit 171
    Datenbanktests einschließlich SQLite sowie separaten Durchläufen gegen PostgreSQL 17.11,
    SQL Server 15.00.4382, MySQL 8.4.9 und MariaDB 11.1.2. Der isolierte Assistententest bestätigte
    das Laden und erneute Erstellen eines alten PostgreSQL-Verbindungsstrings.
  - NuGet-Laufzeitinventare im CycloneDX-Format für Pro Debug: [App](CRA/sbom/Pro-Debug-App.cdx.json) (167 Pakete)
    und [Konsole](CRA/sbom/Pro-Debug-Console.cdx.json) (117 Pakete). Je Host wurden die eindeutigen
    NuGet-Paket-IDs und Versionen aus seiner `.deps.json` und den `.deps.json` der ausgegebenen Plugins
    als `packages.config` an CycloneDX für .NET 6.3.1 mit `-F Json -ns -dpr -ilt` übergeben und mit der
    Ausgabe abgeglichen. Vier Lizenzangaben stammen aus den Projektquellen. Der CRA-Release-Nachweis
    einschließlich separater nativer Beistellungen und Installer bleibt Teil von CRA-03.4.
- ✅ **R-06 · Niedrig · Cleanup** – Reine Stiländerungen (verkürzte Namespaces `Interfaces.…`/`Views.…`,
  `object` → `System.Threading.Lock` in `CallStateMachine`, Leerzeilen in Migrationen/Plugin, `using` in
  `SettingsPage.cs`) sowie die geänderte Hotkey-Validierungsmeldung in `ApplicationOptionsValidator.cs:27`.
  Die neue Meldung passt zur tatsächlichen Logik in `GlobalHotkeySettings.TryGetRegistration` (F1–F11, optional
  Strg/Alt/Umschalt). → Inhaltlich unkritisch; getrennt von R-01 bis R-05 committen. Migrationen sind nur
  um Leerzeilen ergänzt (kein Schemaeffekt), trotzdem nicht mit Schemaänderungen vermischen.
  - Die Änderungen aus `93ccede` sind im bestehenden Stand geprüft. Migrationen und `LexwarePlugin.cs`
    unterscheiden sich ausschließlich in Leerzeilen. `CallStateMachine` verwendet den neuen Lock an
    beiden bisherigen Sperrstellen. Der Validierungstext entspricht den akzeptierten Tastenkürzeln.
    Pro Debug: 8 Tests zur Zustandsmaschine, 16 Konfigurationstests und 4 App-Hotkey-Tests bestanden.
    Dieser Commit hält die Abnahme fest. Die ursprüngliche Änderung bleibt in `93ccede` dokumentiert.

## Phase 1 – Rote Tests beheben ✅

Ausführung: `dotnet test <Projekt> -c Debug --no-build` auf dem Arbeitsbaum (Pro, net11.0).
Ob T-02/T-03 schon auf HEAD `94d43d8` fehlschlagen, ist noch offen. Erst nach der Trennung aus Phase 0
gegen HEAD und gegen jeden einzelnen Arbeitsbaum-Commit, vor allem die Paketupdates aus R-05, abgleichen.

- ✅ **T-01 · Mittel · veraltete Erwartung** – `WawiCallPro.Office.Tests/MailCacheTests.cs:30,56`
  (`SqliteCacheIncludesProtectedAttachmentBlobsAndWorksWithoutTheProvider`,
  `ExistingVersionThirteenCacheUpgradesContactSchemaWithoutReplacingMailOrBlobs`) erwarten
  `MAX(version) = 14`, tatsächlich 15. Ursache: `Migration015RecordingFormats` (Commit `ccd3d53`, 23.11.2026)
  wurde ohne Anpassung dieser Tests ergänzt. Der Fehler bestand also schon vor dem Arbeitsbaum.
  → Erwartung aus der höchsten registrierten Migration ableiten statt eine Zahl fest einzutragen.
  - ✅ Erledigt 28.11.2026: Beide Tests vergleichen jetzt mit `LatestVersion` des SQLite-Migrationskatalogs.
    Der Upgrade-Test setzt den Cache vollständig auf Schema 13 zurück (`version>=14`), weil das Entfernen
    nur von Version 14 seit Migration 15 eine Lücke im Versionsverlauf erzeugt. Er prüft, dass Version 14 wieder
    angewendet ist. `WawiCallPro.Office.Tests` 77/77 bestanden.
- ✅ **T-02 · Hoch · Aufnahme/Diagnose** – `WawiCallPro.Console.Tests`:
  `FragmentedSourceBlockRetainsOnePcmWindowWithoutInventingPacketSequenceNumbers` (`packetCount > 1` falsch),
  `AFragmentedSourceBlockIsRecordedAsOneContinuousPcmWindow` (`Codec.Encodes` erwartet 1, tatsächlich 25),
  beide in `SentRtpPcmTests*.cs`, sowie `DiagnosticLogTests.ReaderSharesFilesWithActiveWritersAndReturnsAllCompletedRecords`.
  Für den Log-Test ist die Ursache geklärt: Das Log-Schema wurde in `230af10` erweitert, der Leser nicht (siehe **CN-01**). Der Log-Test ist mit CN-01 behoben; offen sind noch die beiden `SentRtpPcmTests`.
  Betroffen ist die gesendete RTP/PCM-Aufnahme, also die fachlich kritische Gesprächsaufzeichnung.
  Im Arbeitsbaum geändert: `PcmObservingAudioEncoder` (`object` → `Lock`, alle Zugriffe nur über `lock`,
  semantisch gleich) und `ConversationWaveMixer` (`using` → `await using`); `RtpPcmRecordingFeed` und
  `SentPcmRecordingBinding` unterscheiden sich nur in Leerraum/Zeilenenden. Verdacht: Verhaltensänderung durch die
  Paketupdates 11.0.0 (R-05) oder ein bereits zuvor roter Test. Zusätzliche Spur: Commit `94d43d8`
  („Pin the warning-free local CSCore revision“, 27.11.2026) hat die lokale CSCore-WASAPI-Revision
  (`deps.json`, `dependency-patches/CSCore-Wasapi.bundle`) geändert. Beide Aufnahme-Tests betreffen fragmentierte
  Quellblöcke der Aufnahmequelle. → Ursache gegen HEAD eingrenzen, dann den
  Produktfehler beheben, nicht die Erwartung.
  - ✅ Erledigt 28.11.2026: Für die beiden Aufnahme-Tests liegt kein Produktfehler vor. Commit `905a911` in
    `SIPSorceryMedia.Windows.CSCore` („Send complete G.722 packets from the WASAPI microphone“) zerlegt G.722 bewusst
    vor dem Kodieren in 20-ms-Pakete. Die G722-Zeilen erwarteten noch einen einzigen Kodiervorgang mit
    SIPSorcery-Fragmentierung. Der Fragmentierungstest läuft jetzt nur noch für PCMA, der Aufnahmetest erwartet
    für G.722 einen Kodiervorgang je 20 ms, und `G722SourceBlockIsSentAsWhole20MsPacketsWithContiguousPcmWindows`
    prüft Paketgröße, RTP-Zeitstempel (+160) und lückenloses PCM. Der Log-Test ist über CN-01 behoben.
    `WawiCallPro.Console.Tests` 413/413.
- ✅ **T-03 · Hoch · Fehlerklassifikation Pro-API** – `WawiCallPro.Plugins.Lexware.Pro.Tests/ProAdapterTests.cs:259`
  (`MalformedPartialOrInconsistentResultsNeverBecomeEmptySuccess`, `IncompletePartyResponsesNeverBecomeSuccessfulEmptySnapshots`):
  Fehlerhafte oder unvollständige GraphQL-Antworten liefern `ApiUnavailable` statt `InvalidResponse`. Das
  Sicherheitsziel bleibt erhalten, denn es entsteht kein leerer Erfolg. Die Diagnose lenkt den Benutzer aber auf
  „Dienst nicht erreichbar“ statt auf „ungültige Antwort“. Möglicher Auslöser: der Stand von
  `Quantarix.Lexware.APIService` (`b7d3bc4`, 26.11.2026, „Align Professional finalization …“) oder
  System.Text.Json 11. **Ursache (Codeanalyse):** `ProResponseGuard` (Z. 45–57) setzt für ein `errors`-Objekt bzw. einen
  fehlerhaften Inhalt korrekt `Failure = InvalidResponse`. Wirft danach jedoch der API-Client beim
  Deserialisieren selbst, z. B. wegen `errors` als Objekt statt Array, landet die Ausnahme im pauschalen
  `catch` von [`ProApiSession.cs`](../WawiCallPro.Plugins.Lexware.Pro/ProApiSession.cs) (Z. 81) und wird
  unabhängig vom bereits ermittelten Guard-Ergebnis zu `ApiUnavailable`. Ob der Client wirft oder `null`
  liefert, hängt vom Stand von `Quantarix.Lexware.APIService` bzw. System.Text.Json ab.
  → Im pauschalen `catch` zuerst `_connection?.Failure` übernehmen (`?? ApiUnavailable`). Danach
  ProAdapterTests erneut ausführen.
  - ✅ Erledigt 28.11.2026: Das pauschale `catch` übernimmt jetzt `_connection.Failure` des Guards und bildet
    eine `JsonException` des Upstream-Deserializers (fehlendes `[JsonRequired]`-Feld) auf `InvalidResponse` ab.
    Nur sonstige Ausnahmen bleiben `ApiUnavailable`. `WawiCallPro.Plugins.Lexware.Pro.Tests` 85/85, App-Build Debug/Pro ohne Warnungen.

## Phase 2 – Datenbank und Migrationen ✅

- ✅ **R-07 · Mittel · Regel „Dapper für alle Zugriffe“** – Direkte ADO.NET-Command-Ausführung entgegen
  AGENTS.md („einschließlich Infrastruktur- und Metadatenabfragen … keine direkte ADO.NET-Command-Ausführung“):
  - [`DatabaseMigrationLock.cs:65,77,144`](../WawiCallPro.Database/DatabaseMigrationLock.cs) (`sp_getapplock`, `GET_LOCK`, `pg_try_advisory_lock`, `pg_backend_pid`)
  - [`DatabaseMigrationPermissions.cs:32,80,95,117,129`](../WawiCallPro.Database/DatabaseMigrationPermissions.cs)
  - [`DatabaseProvisioner.cs:68,75`](../WawiCallPro.Database/DatabaseProvisioner.cs) (`PRAGMA user_version`, `CREATE DATABASE`)
  - [`SqliteDatabaseBackup.cs:50–54`](../WawiCallPro.Database/SqliteDatabaseBackup.cs) (`journal_mode`, `integrity_check`, `foreign_key_check`)
  - [`Migration006MultiCompanyLookup.cs:14–18`](../WawiCallPro.Database/Migrations/Migration006MultiCompanyLookup.cs)
    (`connection.CreateCommand()` + `ExecuteScalar`), während `Migration015RecordingFormats.cs:29` im selben
    Muster bereits Dapper (`connection.ExecuteScalar<string>(…, transaction)`) verwendet.
  → Auf Dapper mit `CommandDefinition(sql, parameters, transaction, commandTimeout, cancellationToken: …)`
  umstellen; `DatabaseFactory.Command` danach entfernen. Bestehende Migrationsklassen nur im Ausführungsweg ändern,
  Versionsnummer und Schemaergebnis bleiben gleich. Nachweis auf allen fünf Engines (Lock-Semantik von
  `sp_getapplock`-Rückgabewerten und `GET_LOCK` = NULL beachten).
  - Berechtigungen, Provisionierung, Statusabfragen, SQLite-Sicherungsprüfungen und der Vorabcheck der
    Migration 006 laufen über Dapper. Metadaten werden weiterhin zeilenweise geprüft. Die Transaktion
    der Migration sowie ihr SQL und ihre Versionsnummer bleiben erhalten. Die Sperrabfragen liefen
    bereits über Dapper. `DatabaseFactory.Command` wurde entfernt.
  - Pro Debug: App und Konsole mit 0 Warnungen und 0 Fehlern gebaut. 171 Datenbanktests einschließlich
    SQLite bestanden. Die isolierten Serverprüfungen bestanden auf allen vier Server-Engines (R-21).
- ✅ **R-08 · Info · SQL-Aufbau** – Tabellen-, Spalten- und Sortierbezeichner der Repositories sowie
  die SQL-Fragmente der Migrationen 003/006/007/014/015 stammen aus dem Code. Filter-, Listen- und
  Schreibwerte sind als Dapper-Parameter gebunden. Seitenlimit und Offset wurden zuvor als validierte
  Zahlen eingesetzt und werden jetzt ebenfalls gebunden. Die Abfragen lesen weiterhin eine zusätzliche
  Zeile für `HasMore`.
  - Zwei Verwaltungsbefehle benötigen Bezeichner aus anderen Quellen. `CREATE DATABASE` verwendet den
    validierten Konfigurationsnamen, `SHOW GRANTS` die aktiven Rollen aus dem Serverkatalog. Beide
    Pfade quoten die jeweiligen Bezeichner und verdoppeln enthaltene Abschlusszeichen. Der Datenbankname
    im Existenz- und Rechtevergleich sowie das Berechtigungsmuster sind als Werte parametrisiert.
  - Pro Debug: App und Konsole ohne Warnungen und Fehler gebaut. 171 Datenbanktests und die isolierten
    Serverabnahmen bestanden. Der erweiterte Paginierungstest prüft den Offset und `HasMore` unter SQLite,
    PostgreSQL, SQL Server, MySQL und MariaDB.

## Phase 3 – Sicherheit (CRA) ✅

- ✅ **R-09 · Mittel · Plugin-Vertrauen** – Vor der Behebung stützte sich die Plugin-Freigabe allein auf das
  **Public-Key-Token**: [`PluginTrust.cs:15`](../WawiCallPro.Utilities/Plugins/PluginTrust.cs),
  [`FunctionPluginRuntime.cs:141–144`](../WawiCallPro.Utilities/Plugins/FunctionPluginRuntime.cs) und
  `Quantarix.Plugin.Hosting/PluginManager.cs:194–205`. Unter .NET (Core/5+) werden Strong-Name-Signaturen nicht
  geprüft; das Token ist aus dem öffentlichen Schlüssel ableitbar und damit ohne privaten Schlüssel fälschbar.
  Der Kommentar „trust anchor“ verspricht mehr Integrität, als technisch vorhanden ist. Plugins liegen unter
  `AppContext.BaseDirectory\plugins` (bei Velopack-Installation im benutzerbeschreibbaren `%LocalAppData%`).
  → Bedrohungsmodell in der CRA-Dokumentation ausdrücklich festhalten (Token = Identität, keine
  Integrität); Option prüfen: Authenticode-Prüfung (`WinVerifyTrust`) oder signiertes Hash-Manifest der
  Plugin-Assemblies, gekoppelt an den Velopack-Paketinhalt.
  - App und Konsole verankern die SHA-256-Hashes ihrer Pluginpakete in der jeweiligen Hostassembly.
    Der Build hasht die Bereitstellungsdateien nach der gegebenenfalls erforderlichen DevExpress-Bereinigung.
    Vor Quantarix prüft der Host Haupt-DLL, `.deps.json`, private verwaltete und native Abhängigkeiten
    sowie weitere Paketdateien. Neue oder fehlende Dateien führen zur Ablehnung. PDBs sind von der
    Integritätsprüfung ausgenommen. Bestätigte Dateien bleiben während der Sitzung schreibgesperrt geöffnet.
    Das Public-Key-Token dient weiter der Assembly-Identität.
  - Die Integritätsgrenze umfasst die Pluginpakete und setzt einen unveränderten Host einschließlich
    seiner geladenen gemeinsamen Abhängigkeiten voraus. Freigegebene Plugins laufen im Hostprozess.
    Für eine Aktualisierung oder Rückkehr zu einem früheren Stand Host und Plugins aus demselben Paket installieren.
  - Pro Debug: App und Konsole ohne Warnungen oder Fehler gebaut. 33 Pluginlaufzeit-, vier App- und zwei
    Konsolentests bestanden. Geprüft sind zugelassene Produkt- und Funktionsplugins sowie die Ablehnung
    veränderter Haupt-DLLs mit unverändertem Token, privater und nativer Abhängigkeiten, `.deps.json`,
    fehlender Dateien und zusätzlicher DLLs. Die normalen Ausgabeordner und die isolierten Pro-Debug-
    Publishordner wurden gegen die jeweiligen eingebetteten Dateilisten abgeglichen.
- ✅ **R-10 · Niedrig · Lexware-Installationsprüfung** – `LexwareRegistryProbe.HasFinOfficeMarker`
  ([`LexwareInstallation.cs:43–57`](../WawiCallPro.Utilities/Plugins/LexwareInstallation.cs)) verwirft
  `IOException`/`UnauthorizedAccessException` der Registry32-Prüfung und fällt auf `WOW6432Node` zurück. Das
  entspricht exakt `PcfkRegistry.OpenLocalMachine32` (Quantarix.Pcfk.Core), widerspricht aber der Regel
  „Prüfungsfehler bleiben fehlersperrend“: Ein Zugriffsfehler wird zu „nicht installiert“ statt `CheckFailed`;
  ist Pro installiert, bleibt Lexware dadurch freigegeben. → Entscheiden, ob Zugriffsfehler als Prüfungsfehler
  gelten; dann in beiden Implementierungen gleich ändern und mit Test-Doubles (Fehler in nur einer Prüfung) belegen.
  - Beide FinOffice-Probes fallen nur bei fehlendem Registry32-Schlüssel zurück. Zugriffsausnahmen führen
    zu `CheckFailed`, auch wenn die jeweils andere Edition gefunden wurde. Der PCFK-Fix `73b7b7d` ist in
    `deps.json` gepinnt. Pro Debug: App und Konsole ohne Warnungen und Fehler, 16 isolierte Prüfungen
    einschließlich `IOException` und `UnauthorizedAccessException` in beiden Richtungen sowie zwei App-Tests bestanden.
- ✅ **R-11 · Niedrig · Temporäre Mail-Anhänge** –
  [`OutlookDesktopConnector.cs:115–125`](../WawiCallPro.Office/OutlookDesktopConnector.cs) speichert Anhänge
  kurzzeitig unter `%TEMP%\wcp-mail-<guid>`. Im `finally` kann `File.Delete`/`Directory.Delete` werfen; dann
  bleibt die Datei mit personenbezogenen Daten liegen **und** die ursprüngliche Ausnahme wird verdeckt.
  → Löschen im `finally` einzeln absichern (Fehler nur protokollieren), optional Aufräumen alter
  `wcp-mail-*`-Ordner beim Start.
  - Datei und temporärer Ordner werden unabhängig voneinander entfernt. Bei einer Dateisperre bleibt
    der ursprüngliche Fehler erhalten und das Log enthält genau eine Warnung ohne Pfad oder Maildaten.
    Pro Debug: App und Konsole ohne Warnungen und Fehler, alle 86 Office-Tests einschließlich der
    Prüfung mit einer tatsächlich gesperrten Windows-Datei bestanden.
- ✅ **R-12 · Info · Geheimnisse** – SIP-, Azure-/Google-TTS- und Mail-Geheimnisse laufen über
  `ISecretProtector`/DPAPI `CurrentUser` mit Zweck-Entropie (`WindowsUserSecretProtector`, `ProtectedMailBlob`);
  MSAL- und Google-Tokencaches werden über `MailTokenStore` geschützt; `AnswerCredentials.ToString()` maskiert.
  Keine Klartextgeheimnisse im Produktcode (Testwerte sind synthetisch). COM-Registrierung nutzt ausschließlich
  HKCU-Klassen ohne TLB-Registrierung. → Konform; nur bei Änderungen erneut prüfen.
  - Die Speicher- und Lesepfade samt Zweckbindung wurden im aktuellen Stand nachvollzogen. MSAL und
    Google nutzen denselben geschützten, konten- und clientgebundenen Tokenstore. Der portable Export
    lässt Zugangsdaten und SIP-Profile aus. Die eingecheckte App-Vorlage enthält einen leeren Lexware-Client-Key.
    COM schreibt eigene Klassen- und ProgID-Einträge unter `HKCU\Software\Classes`. Der TLB-Vertragstest
    lädt mit `REGKIND_NONE`. 28 Konfigurations-, 20 App- und drei Typbibliothekstests in Pro Debug bestanden.
    Die 86 Office-Tests aus R-11 enthalten die Tokenstore- und DPAPI-Prüfungen. Der Lexware-Build-Key-Pfad
    ist separat in R-02 und UT-01 dokumentiert.

## Phase 4 – Robustheit, Nebenläufigkeit und Fehlerbehandlung ✅

- ✅ **R-13 · Mittel · Sync-over-Async** – [`AppCompositionRoot.cs:131`](../WawiCallPro.App/Hosting/AppCompositionRoot.cs):
  Die Factory `Func<AnnouncementSpeechProvider, IAnnouncementSpeech?>` ruft
  `store.LoadAsync().GetAwaiter().GetResult()` auf und wird über `form.ResolveCloudAnnouncementSpeech`
  (`AppApplicationContext.cs:190`) aus der UI verwendet. `ConfigurationStore.LoadAsync` nutzt zwar
  `ConfigureAwait(false)` (kein Deadlock), blockiert aber den UI-Thread für Datei-I/O und DPAPI.
  Weitere Stellen: `AppLicenseMaintenance.cs:36,41` (Startpfad, vertretbar) sowie die Audio-Dispose-Pfade
  (`WindowsSipMediaSessionFactory.cs:69–76`, `RecoveringConversationAudio.cs`, `HistoryRecordingPlayback.cs`).
  → Factory asynchron gestalten (`Func<…, CancellationToken, ValueTask<…>>`) oder die Cloud-Einstellungen
  an den Aufrufer übergeben; Audio-Fälle dokumentieren, wenn das CSCore-/SIPSorcery-API keinen async-Dispose erlaubt.
  - Einstellungen und Ansagendialog warten auf denselben asynchronen Resolver. Er reicht den Abbruchtoken
    an den Konfigurationsspeicher weiter und verlagert synchrone DPAPI- und SDK-Arbeit auf den Threadpool.
    Anbieterwahl und Budgetprüfung bleiben erhalten. Pro Debug baute ohne Warnungen. Sechs Tests bestanden,
    einschließlich einer WinForms-Nachricht während einer ausstehenden Auflösung und eines Abbruchtests.
  - Die übrigen Wartepfade haben eigene Ausführungsgrenzen. Die Lizenzwartung läuft als exklusives CLI-Kommando
    vor dem UI-Start. Die synchrone SIP-Medienfactory wartet im Fehlerpfad auf die Freigabe vor der Rückgabe.
    Audio-Gerätewechsel und Wiedergabe verwenden ihre Audio-Worker und synchrone Geräteadapter. Der RTP-Pfad
    ist bereits über AU-01 vom Gerätewechsel entkoppelt.
- ✅ **R-14 · Niedrig · SIP-Antworten** – [`SipTelephonyService.cs:158`](../WawiCallPro.Telephony.Sip/SipTelephonyService.cs):
  Die OPTIONS-Antwort wird direkt im Transport-Handler abgewartet, die BusyHere-Antwort (Zeile 466) dagegen über
  `Track(...)`. Per Reflection gegen SIPSorcery 10.0.17 geprüft: `SIPTransportRequestReceived` ist ein
  `SIPTransportRequestAsyncDelegate` mit Rückgabe `Task`, also **kein** `async void`; ein Fehler landet daher
  nur im SIPSorcery-Log und nicht in `Failure(...)`. Außerdem liest der Handler `_transport` erneut statt
  `activeTransport`. → `activeTransport` verwenden und die Antwort über `Track` oder ein lokales `try/catch` mit
  Diagnosecode senden.
  - Der Handler antwortet über den bei der Registrierung erfassten Transport. Ein Socketfehler oder
    eine Ausnahme meldet `OptionsResponseFailed`, solange dieser Transport noch aktiv ist. Zwei
    Loopback-Tests decken beide Fehlerarten sowie eine nachfolgende erfolgreiche OPTIONS-Antwort ab.
    Fünf gezielte SIP-Tests in Pro Debug bestanden. Für die TCP-Regression fordert der Testregistrar
    einen freien TCP-Port an. App und Konsole bauten ohne Warnungen oder Fehler.
- ✅ **R-15 · Niedrig · Verschluckte Ausnahmen** – Leere `catch`-Blöcke ohne Diagnose:
  [`LexwareSettingsPage.cs:82`](../WawiCallPro.Plugins.Lexware.Pro/LexwareSettingsPage.cs) (Zugriffstest; Ergebnis
  wird zwar als Notice gemeldet, Fehlerkategorie geht aber verloren),
  [`AppAutomationCatalog.cs:52`](../WawiCallPro.App/Hosting/AppAutomationCatalog.cs) (`catch { }` im 2-s-Watcher,
  fängt auch Programmierfehler dauerhaft ab), `AppCompositionRoot.cs:122`, `AzureAnnouncementSpeech.cs:58`.
  Die Audio-/RTP-Fälle (`SipRtpAudioReceiver`, `DuplexPcmRecording*`, `LiveRecording*`) sind kommentiert und
  bewusst (Timer-/Callback-Grenzen). → In den App-/Plugin-Fällen mindestens eine Kategorie ohne Quell- oder
  Zugangsdaten protokollieren (AGENTS.md: Quellfehler, Zugangsdaten und Mandantennamen auslassen).
  - Der Lexware-Zugriffstest meldet bekannte Fehlerkategorien des Adapters. Die Automation protokolliert
    einen fehlgeschlagenen Verbindungsstatusabruf einmal je Fehlerfolge und prüft weiter. Ungültige
    Azure-Endpunkte und Fehler beim Beenden einer abgebrochenen Synthese erhalten feste Warnungen.
    Die zugrunde liegenden Ausnahme- und Konfigurationstexte werden dabei ausgelassen. Acht gezielte
    App-Tests bestanden. App und Konsole bauten in Pro Debug ohne Warnungen und Fehler.
- ✅ **R-16 · Niedrig · Erwartbare Fehler bleiben bei der jeweiligen UI-Aktion** –
  Die Stichprobe aus Mail, Datenbank, Dokument- und Über-Dialog wurde bis zur eigentlichen
  asynchronen Aktion verfolgt. [`PageOperation`](../WawiCallPro.App/Hosting/PageOperation.cs)
  behandelt auch Abbrüche durch die aufgerufene Aktion lokal und umfasst den Start der
  Datenbankaktion. Der Datenbank-Busy-Zustand wird im `finally` zurückgesetzt.
  Das Mail-Ribbon protokolliert einen fehlgeschlagenen Statusabruf lokal und hält die
  übrigen Mailaktionen bedienbar. Abbrüche beim Schließen von Dokumenten oder beim Öffnen
  des Über-Dialogs werden als Abbruch behandelt. AP-01 bleibt die zentrale Absicherung.
  Pro Debug: regulärer Build mit 0 Warnungen und 0 Fehlern. Sieben gezielte App-Tests
  bestanden, darunter Abbruch, fehlende Datenbank, fehlende Plugin-Funktion und die nächste
  ausführbare Aktion sowie die vorhandenen Mail-Ribbon-Tests.
  Der Fix liegt in `72b271c`. Nach R-13 bis R-15 bestanden erneut fünf Pro-Debug-Tests
  für `PageOperation` und das Mail-Ribbon einschließlich Abbruch und geordnetem Beenden.

## Phase 5 – WinForms/DevExpress-Regelkonformität ✅

- ✅ **R-17 · Info · Dialoge, Layout, Meldungen** – Die eigenen Oberflächen verwenden DevExpress-Dateidialoge
  und `TableLayoutPanel`. Meldungen aus offenen Fenstern verwenden `XtraMessageBox` mit Owner.
  Meldungen beim Start und nach dem Beenden können erscheinen, wenn kein Hauptfenster zur Verfügung steht.
  Der Aufnahmeexport verwendet jetzt den zentralen Wartecursor von der Exportvorbereitung bis zum Abschluss.
  Die Prüfung der Designer-Dateien bestätigte die Aufteilung in `.cs`/`.Designer.cs`/`.resx` und die
  Serialisierungsregeln. Die Designermatrix enthält jetzt auch Audio-Mixer und Audio-Selbsttest.
  Regulärer Pro-Debug-Build ohne Warnungen und Fehler, Designer-Vertragstest bestanden.
- ✅ **R-18 · Info · Grid-Layoutpersistenz** – `AppUiState` deaktiviert das Speichern und Wiederherstellen
  der Dateneinstellungen über `StoreDataSettings = false`. Der Test in einem isolierten HKCU-Zweig bestätigte
  die Wiederherstellung von Spaltenbreite, Reihenfolge und einer über die Spaltenauswahl eingeblendeten Spalte.
  Spaltenfilter und Suchtext waren nach dem Laden leer. Die Kachelansicht stellte ihre Spaltenzuordnung wieder her.
  Beides geprüft in Pro Debug unter `Software\WawiCallPro\<Produktlinie>\App\v1\Grids\…`.
  [DevExpress-Dokumentation zu StoreDataSettings](https://docs.devexpress.com/CoreLibraries/DevExpress.Utils.OptionsLayoutGrid.StoreDataSettings)
- ✅ **R-19 · Niedrig · Layoutschlüssel** – Alle Grid- und Kachellayouts verwenden `<Name>-vN`.
  Plugin-Fähigkeiten, Cache-Quellen, Kontaktsuche, Rufnummernsuche und Mail-Kacheln beginnen bei der
  ersten Verwendung der neuen Schlüssel mit dem jeweiligen Standardlayout. Der isolierte Registry-Test
  bestätigte anhand der Kontaktsuche, dass der neue Schlüssel geschrieben und wieder gelesen wird,
  während das bisherige Layout unter `PartySearch_v1` beim Laden unbeachtet bleibt.
  Regulärer Pro-Debug-Build und Registry-Test bestanden.
- ✅ **R-20 · Info · Kombinationsfelder** – Feste Auswahlfelder verwenden `DisableTextEditor`, die acht
  durchsuchbaren Lookups behalten ihre Texteingabe mit `AutoSearch`. Das Mandantenfeld der Kontaktsuche
  begrenzt die Popup-Höhe jetzt über `UseDropDownRowsAsMaxCount`. Der Designer-Vertragstest prüft die
  Popup-Eigenschaften einschließlich ausgeblendeter Kopf- und Fußzeilen in der App und im gemeinsamen
  Windows-Plugin. Regulärer Pro-Debug-Build, Designer- und Kontaktsuchtests sowie Hintergrund-Renderprüfung
  mit verschiedenen Schriftgrößen, Skins und Skalierungen bestanden. Die geöffnete Liste wurde über die
  getesteten Eigenschaften geprüft. Der Bildvergleich zeigt die Ansicht mit geschlossenem Popup.
  [DevExpress-Dokumentation zur Popup-Höhe](https://docs.devexpress.com/WindowsForms/DevExpress.XtraEditors.Repository.RepositoryItemLookUpEdit.UseDropDownRowsAsMaxCount)

## Phase 6 – Tests und Nachweise ✅

- ✅ **R-21 · Mittel · Engine-Nachweis** – `scripts/test-database-providers.ps1 -LexwareProductLine Pro`
  bestand für R-05 und erneut nach R-07 auf isolierten Instanzen. Geprüft wurden SQLite 3.53.4,
  PostgreSQL 17.11, SQL Server 15.00.4382, MySQL 8.4.9 und MariaDB 11.1.2. MySQL und MariaDB
  wurden getrennt geprüft, jeweils mit direkten Rechten sowie aktiven und inaktiven Rollen.
- ✅ **R-22 · Niedrig · Testlücken** – Die Tests aus den jeweiligen Fixes decken alle vier Fälle ab.
  Gezielter Wiederholungslauf in Pro Debug mit 22 bestandenen Fällen:
  - `LexwareInstallationTests` (16): Ein Zugriffsfehler in einer der beiden Registry-Prüfungen führt zu
    `CheckFailed` und sperrt den Lexware-Zugriff auch bei vorhandenem Marker der anderen Edition.
  - `OptionsResponseFailureIsReportedAndLaterRequestsStillWork` (2): Socket-Fehler und Ausnahme liefern
    `OptionsResponseFailed`. Die nächste lokale OPTIONS-Anfrage erhält OK.
  - `TemporaryOutlookAttachmentTests` (3): Eine tatsächlich gesperrte Datei erzeugt eine bereinigte Warnung
    und verdeckt den ursprünglichen Fehler nicht. Reguläres Aufräumen ist ebenfalls geprüft.
  - `AnnouncementSettingsLoadPreviewAndSaveTheSelectedVoice` (1): WinForms verarbeitet eine Nachricht,
    während die Auflösung des Cloud-TTS-Anbieters noch aussteht.
- ✅ **R-23 · Info · GUI-Nachweis** – Der isolierte Pro-Debug-Test rendert gezielt „Einstellungen → Lexware“
  bei simulierter 125-%- und 150-%-Skalierung mit leerem und gefülltem Mandantenkatalog. Der gespeicherte
  Skin „The Bezier“ mit Palette „Twenty Gold“ wurde für beide Skalierungen verwendet. Der Test fordert
  900 × 740 Pixel Inhaltsgröße an. Bei 150 % greift die Mindestbreite von 1020 Pixeln.
  Die vier Bilder zeigen bündige Eingabefelder, lesbare Beschriftungen und sichtbare Aktionen.
  Der Test lief im Hintergrund ohne Änderung der Windows-DPI. Pro-Debug-Build ohne Warnungen und Fehler.
  Nachweise unter `.artifacts/app-shell/settings-ui/pro-connection-editor/dialog-scale{125,150}-{empty,filled}.png`.

## Phase 7 – Abschluss ✅

- ✅ Debug/Pro: 1 663 Tests in den zehn fensterlosen Projekten der Pro-Matrix bestanden,
  einschließlich T-01 bis T-03. Zusätzlich bestanden 21 Tests im separaten Projekt `OutlookImport.Tests`.
  Der Skriptaufruf meldete lokal `MSTest.Sdk` als fehlend. Der Nachweis stammt aus direkten
  `dotnet test --project … -c Debug -p:LexwareProductLine=Pro --no-build`-Aufrufen nach dem Build.
  Die Projektlogs der Pro-Matrix liegen unter `.artifacts/tests/Phase7-*.log`.
- ✅ `WawiCallProSolution.sln` in Debug/Pro, Any CPU, gebaut. Ergebnis: 0 Warnungen, 0 Fehler.
- ✅ `git status --porcelain` und der Git-Index waren vor der Abschlussdokumentation leer.
  Die Checkliste der Phasen 0 bis 7 ist vollständig abgehakt. Die offenen Befunde aus Teil B
  bleiben in Teil C für die weitere Abarbeitung priorisiert.

## Ausdrücklich geprüft und unauffällig

- Start/Splash-Fokusübergabe erfasst den Vordergrund vor dem Schließen (`StartupSplash.cs:28,112`);
  Zweitinstanz-Aktivierung per Mutex + `AllowSetForegroundWindow` (`AppInstanceGuard.cs:41–107`).
  Laufzeitnachweis nicht Teil dieses Reviews.
- DI: Service-Locator-Zugriffe nur im Composition-Root/Host (`AppApplicationContext`, `AppCompositionRoot`)
  und in Test-Workern; keine Auflösung in Views oder Fachlogik gefunden.
- Telefonie ausschließlich über SIPSorcery; keine NAudio-Referenz in Produktprojekten (nur der Fremdquellordner `src/NAudio`).
- RTP-Empfang (`SipRtpAudioReceiver`) serialisiert Dekodierung, verhindert Rekursion und loggt keine Payloads.
- Keine `TODO`/`FIXME`/`HACK`-Marker im Produktcode.

---

# Teil B – Durchsicht Projekt für Projekt

Reihenfolge nach fachlichem Risiko. Ein Abschnitt erhält ✅ in der Überschrift, wenn das Projekt
vollständig gelesen ist und alle Befunde eingetragen sind; behobene Befunde werden einzeln abgehakt.
Befundnummern: `<Kürzel>-NN`.

| Projekt | Kürzel | Zeilen ohne Designer | Durchsicht |
|---|---|---|---|
| WawiCallPro.Audio | AU | ~6 450 | ✅ (B1) |
| WawiCallPro.Telephony.Sip / WawiCallPro.Telephony | TS | ~1 670 | ✅ (B2) |
| WawiCallPro.Automation / .Automation.Contracts | AT | ~930 | ✅ (B3) |
| WawiCallPro.App (Hosting, Views, MainForm) | AP | ~16 460 | ✅ (B4) |
| WawiCallPro.Core | CO | ~1 940 | ✅ (B5) |
| WawiCallPro.Database | DB | ~5 500 | ✅ (B6) |
| WawiCallPro.Utilities | UT | ~8 380 | ✅ (B7) |
| WawiCallPro.Office | OF | ~1 740 | ✅ (B8) |
| WawiCallPro.Interfaces | IF | ~2 140 | ✅ (B13) |
| WawiCallPro.Plugins.Lexware.Pro / .FinOffice | LX | ~1 800 | ✅ (B9) |
| WawiCallPro.Plugin.Windows | PW | ~1 110 | ✅ (B11) |
| WawiCallPro.Console | CN | ~880 | ✅ (B10) |
| WawiCallPro.PhoneMenu, Plugins.JtlWawi, Functions.Dummy* | KL | <200 | ✅ (B11) |
| Tools (StripDxLicenseInformation, ComPrototype.TestWorker, OutlookImport.Tests) | TL | ~1 500 | ✅ (B12) |
| ThirdParty/DtmfDetection (nur Anbindung/Änderungen) | DT | ~1 100 | ✅ (B13) |
| Testprojekte (Qualität, Isolation, Lücken) | TE | ~40 000 | ✅ (B14) |

## B1 – WawiCallPro.Audio ✅ abgeschlossen (AU-01 bis AU-07)

Insgesamt sehr defensiv gebaut: begrenzte Warteschlangen, atomare Veröffentlichung von Dateien
(`CreateNew` mit anschließendem `Move` ohne Überschreiben), Prüfung auf Reparse-Points im Aufnahmepfad,
keine Payloads oder Gerätedetails im Log, klare Besitzregeln beim Dispose.

- ✅ **AU-01 · Mittel · RTP-Empfang von der Geräteverwaltung entkoppelt** –
  [`RecoveringConversationAudio`](../WawiCallPro.Audio/RecoveringConversationAudio.cs)
  verwendet im Empfangspfad keinen Gerätebefehls-Lock. Auflösung, Öffnen und
  Freigabe der Endpunkte laufen außerhalb der kurzen Ausgabesperre. Ein
  Codecwechsel weckt den Geräteworker. Ein inzwischen überholter Endpunkt wird
  freigegeben. Wenn das passende Ausgabegerät noch fehlt, dekodiert der
  Empfangspfad weiterhin für die RTP-Aufnahme.
  Pro Debug: Build mit 0 Warnungen und 0 Fehlern. 53 Tests bestanden, darunter
  Wiedergabe über den bisherigen Endpunkt während eines blockierten Öffnens,
  fortgesetzte PCM-Beobachtung mit RTP-Metadaten, Verwerfen einer überholten
  Ausgabe und Wechsel auf die neue. Zwei hardwareabhängige WASAPI-Tests waren opt-in
  und wurden übersprungen.
- ✅ **AU-02 · Niedrig · Datenschutz bei der Loopback-Aufnahme** – Die vorhandene
  Einstellungsseite weist bereits darauf hin, dass Loopback alle Töne des Gesprächsausgabegeräts
  einschließlich anderer Programme erfasst. Die Dokumentation nennt zusätzlich Systemtöne und
  weitere Gespräche, RTP als Standard sowie ein ausschließlich für Telefonie verwendetes Ausgabegerät.
  Einstellungstext, Standardwert und WASAPI-Aufnahmeweg wurden im Quellcode abgeglichen.
  [Aufnahmeumfang und Datenschutz](Architektur.md)
- ✅ **AU-03 · Niedrig · Namensreservierung und Start nach Sitzungsende** – Eine wegen fehlender
  Zugriffsrechte nicht zu öffnende Namensreservierung gilt als belegt. Der nächste freie Name wird
  verwendet. Nach Beginn der Sitzungsfreigabe meldet der Aufnahmestart `RecordingUnavailable`.
  Der Windows-Test weist die verweigerte Öffnung über eine isolierte Semaphore-ACL nach und prüft
  die WAV-Datei unter dem Ausweichnamen. Ein zweiter Test prüft den Fehlercode nach der Freigabe.
  Pro Debug für Any CPU mit 0 Warnungen und 0 Fehlern gebaut. Alle 23 LiveRecordingTests bestanden.
  [Implementierung](../WawiCallPro.Audio/LiveRecordingMediaSession.cs)
- ✅ **AU-04 · Niedrig · Ansage-Aufnahme meldet das Zeitlimit** – Erreicht die
  Mikrofonaufnahme die Höchstdauer von fünf Minuten, erscheint eine Warnung im Log-Fenster
  und im Betriebsprotokoll. Die Aufnahme wird weiterhin als Entwurf bereitgestellt.
  Pro Debug für Any CPU mit 0 Warnungen und 0 Fehlern gebaut. Alle 19 Tests zur Meldungsausgabe
  bestanden. Die Zeitlimit-Verzweigung wurde im Code geprüft, ohne ein Mikrofon zu öffnen.
  [Ansageaufnahme](../WawiCallPro.Audio/WindowsAnnouncementAudio.cs)
- ✅ **AU-05 · Info · Netzwerkpfade** – Die vorhandene Pfadregel für WAV-Mischung und
  Konvertierung bleibt bestehen. Die Build-Dokumentation erklärt die Anforderung eines
  absoluten Pfades mit Laufwerksbuchstaben und die Voraussetzungen für ein verbundenes
  Netzlaufwerk. Beide Pfadprüfungen wurden im Quellcode abgeglichen.
  [Audioendpunkt und Pfadvorgaben](Build.md#eigener-cscore-audioendpunkt)
- ✅ **AU-06 · Info · Prüfweg für zurückgestellte Wiederherstellungen** – Die vorhandene
  Konsoleninventur weist vorhandene Dateien mit unbestätigtem Abschluss unter
  `--recordings-inventory --details` als „WAV-Abschluss ausstehend“ aus. Für spielbare
  PCM-WAV-Dateien gibt es `--recording-recover-wave` mit einem neuen Ziel außerhalb des
  App-Ordners. Die Kopie erhält Original und Journal. Der Weg steht jetzt auch in der
  Architekturbeschreibung. 115 gezielte Pro-Debug-Konsolentests bestanden, darunter die
  Inventur mit unbestätigtem Abschluss und die Rettung einer PCM-WAV über die echte Konsole.
  [Aufnahmeinventur und WAV-Rettung](Architektur.md#explizite-aufnahmeinventur-in-der-diagnosekonsole-19112026)
- ✅ **AU-07 · Niedrig · Cloud-Stimmenkatalog** – Der Desktop-Resolver verwendet Azure- und
  Google-Adapter je Konfigurationsstand erneut und verwirft sie bei einer Änderung der
  Cloud-Einstellungen. Azure-Schlüssel bleiben im Adapter verschlüsselt gebunden und werden erst
  beim Öffnen einer SDK-Sitzung entschlüsselt. Pro Adapter lädt jeweils ein Aufruf den Katalog.
  Wartende Aufrufe können unabhängig abbrechen. Erfolgreiche Ergebnisse werden unveränderlich
  veröffentlicht. Pro Debug für Any CPU mit 0 Warnungen und 0 Fehlern gebaut. Sechs gezielte
  Tests bestanden, darunter parallele Auflösung, Wiederverwendung nach Konfigurationsneuladen,
  Katalogabruf und Abbruch eines wartenden Aufrufs. Die Prüfungen verwendeten Testdaten ohne
  echte Cloud-Abrufe. [Katalogtests](../WawiCallPro.App.Tests/CloudAnnouncementSpeechTests.cs)

## B2 – WawiCallPro.Telephony.Sip / WawiCallPro.Telephony ✅ abgeschlossen (TS-01 bis TS-06)

Gut gelöst: Die Zustandsmaschine bildet dieselben Regeln ab wie die CHECK-Constraints der Datenbank.
Die geordnete Warteschlange schreibt jede Beobachtung zuerst als DPAPI-geschütztes Journal und erst danach
in die Datenbank. P-Asserted-Identity wird nur vom registrierten Proxy übernommen, Rufnummernunterdrückung
(`Privacy: id`) wird beachtet. Zugangsdaten werden nur kurzzeitig entschlüsselt.

- ✅ **TS-01 · Hoch · Fremd-INVITE blockiert die Gesprächsspeicherung (behoben 28.11.2026)** –
  Drei Eigenschaften greifen ineinander:
  1. Der Transport lauscht standardmäßig auf `0.0.0.0:5060`
     (`ApplicationOptions.cs:73–74`). [`SipTelephonyService.cs:144–156`](../WawiCallPro.Telephony.Sip/SipTelephonyService.cs)
     nimmt INVITEs **von jeder Quelle** an, nicht nur vom Registrar. Jeder Host im Netz kann damit klingeln
     lassen, das bekannte Muster der SIP-Scanner-Geisteranrufe.
  2. [`SipCallerIdentity.Read`](../WawiCallPro.Telephony.Sip/SipCallerIdentity.cs) (Z. 27) übernimmt einen
     beliebigen From-User **ohne Längen- oder Zeichenprüfung** als `RemoteAddress.OriginalValue`.
  3. `StorageContract.Address` lehnt mehr als 2048 Zeichen, Steuerzeichen und reinen Leerraum mit
     `ArgumentException` ab. `FlushPendingAsync` (Z. 603–627) wertet **jeden** Fehler als vorübergehend und
     verarbeitet die Warteschlange strikt der Reihe nach.

  Folge: Ein einzelner präparierter INVITE blockiert dauerhaft die Speicherung dieses und **aller folgenden**
  Gespräche. `_pendingWrites` wächst unbegrenzt, und nach einem Neustart spielt das Journal denselben Eintrag
  wieder ein. Überschreitet ein Journal-Eintrag 64 KiB (`ProtectedSipCallOutbox.cs:45`), schlägt beim
  nächsten Start sogar `ConnectAsync` mit `DatabaseNotReady` fehl.
  → (a) INVITEs standardmäßig nur vom registrierten Proxy annehmen, andere mit 403/Ignorieren beantworten,
  optional per Einstellung zulassen. (b) Die Absenderkennung begrenzen und bereinigen (Länge,
  Steuerzeichen, sonst `Unknown`). (c) Dauerhafte Validierungs- und Konfliktfehler vom Wiederholen
  ausnehmen: betroffenen Snapshot in Quarantäne verschieben, sichtbar melden und nachfolgende Einträge
  weiterverarbeiten. (d) Tests mit überlangem und steuerzeichenhaltigem From-Header sowie mit fremder Quelladresse ergänzen.
  - ✅ (a) Neue INVITEs werden nur noch vom exakten Registrar-Endpunkt angenommen (Protokoll, Adresse, Port;
    `SipCallerIdentity.IsRegisteredPeer`), alle anderen ohne Anruf, Journal oder Klingelton verworfen.
    Expertenoption „Anrufe von abweichender Adresse“ (`SipConnectionOptions.AcceptInvitesFromAnySource`,
    Standard aus). Test `DefaultSettingsAcceptNewInvitesOnlyFromTheRegisteredProxy` (Registrar/Scanner).
  - ✅ (b) `SipCallerIdentity` übernimmt eine signalisierte Kennung nur bis 256 Zeichen, ohne Steuer- oder
    Surrogatzeichen und nicht als reinen Leerraum, sonst `Unknown`. Test `OversizedSignalledIdentityIsStoredAsUnknownCaller`.
  - ✅ (c) `FlushPendingAsync` erkennt dauerhafte Ablehnungen (`ArgumentException`, `RepositoryConflictException`
    außer `VersionMismatch`). Der Snapshot wird über `ISipCallOutbox.Quarantine` als DPAPI-geschütztes
    `*.rejected` beiseitegelegt und nicht erneut eingespielt; es wird `CallSnapshotRejected` gemeldet und die
    Warteschlange läuft weiter. Tests `QuarantinedRecordIsNeitherReplayedNorBlockingLaterRecords`,
    `PermanentlyRejectedCallIsQuarantinedAndLaterCallsAreStillPersisted`.
  - ✅ (d) Tests ergänzt (fremde Quelle, Kennungslänge, Quarantäne). Nachweis: Debug/Pro, App und Console ohne
    Warnungen, `WawiCallPro.Telephony.Tests` 91/91 und `WawiCallPro.Utilities.Tests` 455/455 bestanden.
    Die Sichtprüfung der Zeile „Anrufe von abweichender Adresse“ bestand im Hintergrund-Renderlauf
    mit den Skins Basic und Office 2019 Black jeweils bei 10 und 16 pt. Beschriftung und Standardwert
    waren in allen vier Renderings vollständig sichtbar. Der Dialog wurde ohne Aktivierung gerendert.
    Nutzerangabe vom 28.11.2026: Die FRITZ!Box ist korrekt konfiguriert, eingehende Anrufe kommen vom
    registrierten Endpunkt. Die Standardeinstellung (Option aus) genügt, die Expertenoption bleibt nur für
    abweichend signalisierende Anlagen nötig.
- ✅ **TS-02 · Mittel · Gespräch bleibt nach eigenem Auflegen „verbunden“** – `HangUpAsync`
  (Z. 299–316) berechnet den Endegrund aus dem Stand **vor** der Einreihung. Nimmt die Gegenstelle einen
  ausgehenden Anruf gleichzeitig mit dem Auflegen an, verarbeitet die Ereignisschleife zuerst `Connected`.
  Danach weist die Zustandsmaschine `Ended/Cancelled` als `InvalidEndReason` ab, und `ChangeAsync` kehrt
  still zurück (Z. 549). Weil `LocalHangupRequested` gesetzt ist, ignoriert `OnCallHungup` das eigene BYE
  (Z. 427). Der Anruf bleibt `Connected`, Medien bleiben offen, und neue Anrufe melden `Busy`, bis der
  Benutzer erneut auflegt. → Den Endegrund erst in `ChangeAsync` aus dem aktuellen Zustand ableiten oder
  bei `InvalidEndReason` für einen Endzustand auf einen gültigen Grund zurückfallen. Wettlauftest ergänzen.
  - ✅ Erledigt 29.11.2026: `HangUpAsync` leitet den Endegrund jetzt erst innerhalb der Ereignisschleife aus dem
    dann aktuellen Zustand ab (`LocalHangupReason`). Ein zuvor eingereihtes `Connected` führt damit zu
    `Completed` statt zu einem abgewiesenen `Cancelled`. Der Test `HangUpRacingWithTheRemoteAnswerEndsTheCallAsCompleted`
    hält die Ereignisschleife während `Ringing` an, lässt die Gegenstelle annehmen, reiht das Auflegen dahinter ein
    und prüft `Ended/Completed` sowie geschlossene Medien. Ohne den Fix bleibt der Anruf `Connected` (Test rot, geprüft).
    Pro Debug: `WawiCallPro.Telephony.Tests` 96/96, App und Konsole 0 Warnungen, 0 Fehler.
- ✅ **TS-03 · Mittel · Manueller Aufnahmestart belegt die Ereignisschleife** –
  `StartLiveRecordingAsync` ([`SipTelephonyService.LiveRecording.cs:14–23`](../WawiCallPro.Telephony.Sip/SipTelephonyService.LiveRecording.cs))
  führt `StartRecordingOnMediaAsync` **in** der SIP-Ereignisschleife aus und hält dabei `_commands`. Dazu
  gehören bis zu 5 s Warten auf beide PCM-Eingänge (`LivePcmRecordingFactory`), Datenbankzugriffe und
  der Journal-Beginn. BYE, Halten und DTMF der Gegenstelle bleiben solange liegen. Der automatische Start
  vermeidet das ausdrücklich (Z. 45–46). → Manuellen Start wie den automatischen außerhalb der Schleife
  ausführen und nur die Zustandsprüfung einreihen.
  - ✅ Erledigt 29.11.2026: `StartLiveRecordingAsync` reiht nur noch die Zustandsprüfung in die Ereignisschleife ein und
    startet die Aufnahme auf einem eigenen Task (`Agent.ManualRecordingStart`). Das Kommando-Lock wird danach
    freigegeben; der Aufrufer wartet außerhalb darauf. Ein zweiter Start meldet `RecordingAlreadyActive`, ein
    automatischer Start wird bei laufendem manuellem Start nicht doppelt ausgelöst. Test
    `PendingManualLiveStartDoesNotOccupyTheSipEventLoop` (Halten der Gegenstelle und zweiter Start während des
    hängenden Starts, Abbruch durch Auflegen); gegen den alten Stand rot (geprüft).
    Pro Debug: `WawiCallPro.Telephony.Tests` 97/97, App und Konsole 0 Warnungen, 0 Fehler.
- ✅ **TS-04 · Mittel · Wiederherstellung lädt nur offene Gespräche des Arbeitsplatzes** –
  Die Repository-Abfrage filtert nach Arbeitsplatz und offenen Zuständen. Migration 16 ergänzt
  den passenden Index. Nach jeder bestätigten Seite liest die Wiederherstellung erneut ab dem
  ersten Treffer, weil die inzwischen beendeten Gespräche aus der Treffermenge fallen.
  Der Regressionstest mit 101 offenen Gesprächen prüft beide Seiten und die unveränderte
  Historie abgeschlossener und fremder Gespräche. Debug/Pro für Any CPU mit 0 Warnungen
  und 0 Fehlern gebaut. 171 Datenbanktests, sechs SIP-Persistenztests, der Mailcache-Upgradetest
  und 15 Persistenzhosttests bestanden. Migration und Abfrage liefen auf isolierten Instanzen
  von SQLite, SQL Server, PostgreSQL, MySQL und MariaDB.
  [SIP-Wiederherstellung](../WawiCallPro.Telephony.Sip/SipCallPersistence.cs)
- ✅ **TS-05 · Niedrig · Agentwechsel und Transportabbau sind synchronisiert** –
  `CleanupTransport` entfernt Agent und Transport gemeinsam unter `_gate` aus dem aktiven
  Zustand. Ein Folgeagent wird ausschließlich für den weiterhin aktuellen Transport angelegt.
  Rückrufe eines abgelösten Transports verwenden keinen Agenten der neuen Verbindung.
  Zwei gezielte SIP-Loopbacktests bestanden. Nach abgewiesener Registrierung und Portkonflikt
  verarbeitet der erneut verbundene Dienst zwei aufeinanderfolgende Gespräche. Der Test für
  konkurrierende Rufannahme und Auflegen blieb grün. Debug/Pro für Any CPU mit 0 Warnungen
  und 0 Fehlern gebaut. [SIP-Dienst](../WawiCallPro.Telephony.Sip/SipTelephonyService.cs)
- ✅ **TS-06 · Niedrig · Re-INVITE-Zeitlimit und asynchroner Klingelton** –
  Halten und Fortsetzen warten bis zu 15 Sekunden auf die SIP-Bestätigung. Ein Gesprächsende
  bricht das Warten ab. Die Klingeltonausgabe wartet asynchron auf WASAPI-Abschluss oder
  Abbruch und behält Ausblenden, Pufferablauf und Freigabe bei. Der Loopbacktest unterdrückt
  die Gegenstellenbestätigung und löst gezielt die eigene Re-INVITE-Frist aus.
  Debug/Pro für Any CPU mit 0 Warnungen und 0 Fehlern gebaut. Alle 101 Telefonietests und
  neun Klingelton-/Ausgabeprüfungen mit Testausgabe bestanden. Die optionale physische Wiedergabe
  war nicht aktiviert. [Telefonietests](../WawiCallPro.Telephony.Tests/SipRuntimeTests.Audio.cs)
  [Klingeltontests](../WawiCallPro.App.Tests/IncomingRingtoneTests.cs)

## B3 – WawiCallPro.Automation / .Automation.Contracts 🟨 umgesetzt, nativer Sitzungstest offen

Sehr sauber begrenzt: Eingaben haben feste Längen- und Strukturgrenzen. Mandanten-Tokens werden nur aus
dem aktuellen, autorisierten Katalog aufgelöst, eine Deserialisierung fremder Schlüssel findet nicht statt.
Nach außen gehen nur feste Fehlertexte. Die `IDispatch`-Hülle hält die Referenzen nativ und exportiert keine
CLR-Schnittstellen. Die Klassenfabrik schreibt keine Registry-Einträge.

- 🟨 **AT-01 · Niedrig · Expliziter COM-Zugriffsschutz, zweite Sitzung offen** –
  Vor der Veröffentlichung der Klassenfabrik setzt `CoInitializeSecurity` eine explizite
  lokale DACL für die Windows-Anmeldung und SYSTEM sowie `RPC_C_IMP_LEVEL_IDENTIFY`.
  Klassenfabrik und Dispatch prüfen die Anmelde-SID und verlangen mindestens Medium-Integrität.
  COM verlangt für diesen Deskriptor eine NULL-SACL. Die Integritätsprüfung erfolgt deshalb
  beim Aufruf. Debug/Pro für Any CPU baute mit 0 Warnungen und 0 Fehlern. 23 Automation-Tests
  und 20 native Prüfungen bestanden. Ein verifizierter Low-Integrity-Client wurde abgewiesen.
  Der Medium-Client sowie x86 und x64 in derselben Anmeldung funktionierten. Die native
  Negativprüfung aus einer zweiten interaktiven Anmeldung bleibt offen.
  [COM-Grenze](../WawiCallPro.Automation/AutomationCallerSecurity.cs)
  [Microsoft zu CoInitializeSecurity](https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-coinitializesecurity)
- ✅ **AT-02 · Niedrig · Lokale Freigabe für SIP-Anmeldung und Wählen per COM** –
  Die Freigabe unter **Einstellungen → Allgemein** ist standardmäßig aus. Die App prüft
  sie bei der Annahme und der Ausführung von `ConnectTelephony` und `Dial`. Nach dem
  Ausschalten bleiben Gesprächsstatus und Auflegen verfügbar. Portable Einstellungen
  übertragen die Freigabe nicht. Bestehende Profile übernehmen den Standardwert aus Format 27.
  [COM-Anleitung](COM-Automation-Anleitung.md#telefonie-und-aufträge)
  - Debug/Pro für Any CPU mit 0 Warnungen und 0 Fehlern gebaut. 24 App-, 34 Konfigurations-
    und 23 Automation-Tests bestanden. Die Checkbox war im Hintergrund bei 16 pt, 150 Prozent
    simulierter Skalierung und zwei Skins vollständig lesbar. Der native COM-Lauf bestätigte
    die Sperre des Standardprofils. Im ersten Lauf trat später ein Zeitlimit bei der
    RPC-Freigabe nach einem abrupten Clientende auf. Die Wiederholung bestand mit 21 Prüfungen.

## B4 – WawiCallPro.App ✅ gelesen (Kernpfade, Stand 27.11.2026)

Vollständig gelesen: `Program.cs`, `AppApplicationContext`, `StartupSplash`/`StartupFocusHandoff`,
`AppInstanceGuard`, `AppExceptionBoundary`, `AppStartArguments`, `AppComIdentity`, `UserComRegistration`
(Kern), `PageOperation`, `UiWaitCursor`, `AppSettingsCommand`, `ClientKeyExitProtection`,
`LicenseStartupGate`, `AppAutomationState`, Fenster-Persistenz in `AppUiState`, Aufnahme-Bestätigung in
`CallControlPanel` sowie die HTML/Anhang-Behandlung in `MailPage`. Die weiteren gelesenen Views und
`MainForm.*`-Teile stehen unter AP-99. Nicht einzeln gelesene, reine Darstellungs-Views wurden über die
solutionweiten Musterprüfungen (Designer, Dialoge, Grids, Lookups, `async void`) erfasst.

Konform: Die Splash-Übergabe hält die Reihenfolge „Erfassen → Aktivieren → Schließen“ ein, mit `finally`.
Die Zweitinstanz-Aktivierung nutzt `AllowSetForegroundWindow` und ein benanntes Ereignis und merkt
Anforderungen vor, die vor dem Fenster eintreffen. COM wird nur unter HKCU registriert, ohne rekursives
Löschen und mit Rollback. Alle Dialoge werden über `AppUiState.AttachWindow` unter
`Software\WawiCallPro\<Linie>\App\v1\Windows\v2\…` gespeichert und dabei an den sichtbaren
Arbeitsbereich angepasst. Browse-Dialoge laufen über `XtraOpen/SaveFileDialog` mit Owner und
`UiWaitCursor`. Mail-HTML lädt keine externen Ressourcen (`BlockedMailResources`) und öffnet keine Links.

- ✅ **AP-01 · Mittel · UI-Aktionen können nach Fehlern weiterlaufen** –
  Nach dem Start protokolliert [`AppExceptionBoundary`](../WawiCallPro.App/Hosting/AppExceptionBoundary.cs)
  gewöhnliche UI-Ausnahmen als `UiFailed`. Die Nachrichtenschleife bleibt aktiv.
  Folgefehler erscheinen als eigene Logeinträge mit Sequenznummer und bereinigter Diagnose.
  Start-, Host- und Prozessfehler sowie kritische UI-Ausnahmen wie eine Speicherzugriffsverletzung
  behalten den geordneten Host-Stopp. Die erste fatale Ausnahme bestimmt den Absturzbericht.
  Abnahme in Pro Debug mit vier gezielten Tests. Eine WinForms-Nachrichtenschleife protokollierte
  zwei Fehler separat und führte eine nachfolgende Aktion aus. Weitere Tests bestätigten das
  Loggen von Folgefehlern nach einer fatalen Ausnahme sowie den geordneten Host-Stopp.
  Der reguläre Pro-Debug-Build war warnungsfrei. Ein echtes SIP-Gespräch war nicht Teil der Prüfung.
- ⬜ **AP-02 · Mittel · Rechtlicher Hinweis bei automatischer Aufnahme fehlt** – Die manuelle Aufnahme fragt
  bei jedem Start nach der Zustimmung gemäß § 201 StGB (`CallControlPanel.cs:228–233`). Die Einstellung
  „Verbundene Gespräche automatisch aufzeichnen“ (`SettingsPage.Designer.cs:1490`) startet dagegen
  **jede** verbundene Aufnahme ohne Bestätigung, ohne Ansage und ohne Hinweis beim Aktivieren
  (`SipTelephonyService.LiveRecording.cs:32–58`). → Beim Einschalten eine Bestätigung mit Rechtshinweis
  verlangen und dokumentieren. Optional eine automatische Ansage vor Aufnahmebeginn anbieten. Die Pflichten
  laut DSGVO und Betriebsvereinbarung in der Benutzerdokumentation beschreiben.
- ⬜ **AP-03 · Niedrig · Test- und Fixture-Pfade im Produktbinary** – `--com-fixture`, `--ui-audit`,
  `--automation-docs`, `NativeTrayAudit` und die dateibasierte Steuerung in
  `AppApplicationContext.CheckIdle` (Z. 228–265: `stop.request`, `close-dialog.request`, `launch.request`
  mit `Shell.Application.ShellExecute`) sind auch in Release-Builds aktiv. Außer `AppComDeployment` ist
  nichts mit `#if DEBUG` abgegrenzt. Das betrifft zwar nur denselben Benutzer, vergrößert aber die
  Angriffs- und Prüffläche (CRA: keine unnötigen Funktionen). → Test-Hooks nur in Debug- oder
  Test-Konfigurationen kompilieren oder per Build-Schalter entfernen.
- ⬜ **AP-04 · Niedrig · Splash-Fehler bricht den Start ab** – `StartupSplash.ShowAsync` (Z. 61–62) und
  `CloseAsync` (Z. 142–149) werfen bei einem Fehler des Splash-Threads oder nach 10 s Zeitüberschreitung. Weil
  `StartupSplashHost.StartAsync` den Fehler weiterreicht, startet die App dann gar nicht, etwa auf einer
  langsamen VM beim ersten Laden des DevExpress-Skins. → Splash-Fehler protokollieren und ohne Splash weiterstarten.
- ⬜ **AP-05 · Niedrig · Idle-Shutdown hängt vom Garbage Collector ab** – `AppAutomationState.Track`
  zählt COM-Clients über einen Finalizer in `ConditionalWeakTable` (Z. 76–79, `~Lease` mit `lock`).
  `TryIdleShutdown` wartet auf `_clients == 0`. Ein per COM gestarteter, verborgener Server bleibt deshalb
  laufen, bis zufällig eine GC die Fassaden finalisiert hat. Zusätzlich wird im Finalizer-Thread ein
  Lock genommen. → Clients über das deterministische native `Release` (`AutomationDispatch`/`ServerLock`)
  zählen und auf den Finalizer verzichten.
- ✅ **AP-99 · Abgeschlossen · Restliche Views und `MainForm.*`** – Ebenfalls gelesen:
  `MainForm.cs` (Start, Schließpfad `PrepareToCloseAsync`), `CallerLookupPage` (AP-07), `HistoryPage.LoadCallsAsync` (AP-08),
  `FrmDatabaseSetup` (Freigabe leerer Datenbanken, geordnetes Schließen), `MainForm.PluginShell`/`.Companies` (abgesicherte
  Hintergrundaufgaben), `FrmSettings` und `SettingsPage` (Speichern/Schließen, siehe AP-06), `FrmDial` und
  `.Search` (abgesicherte Suche, geordnetes Schließen), `FrmAnnouncements` (Entwurfsdateien) sowie die
  Lexware-Sperre (`AppWorkspace.CanUseBusinessDirectory` → `ProductPluginRuntime.CanActivate`/`EnsureAvailable`,
  Warnung über `LexwareMissing`/`LexwareCheckFailed`, AGENTS.md-konform). Nur über Musterprüfungen erfasst sind
  noch `HistoryPage*` (UI-Logik), `CallerLookupPage`, `PluginPage`, `FunctionPluginsPage`, `CompanySelector`,
  `CallDetailsPage`, `HomeDashboard` und der Datenbank-Assistent (`FrmDatabaseSetup`, `UcDb*`, `UcCon*`).

## B5 – WawiCallPro.Core ✅ gelesen (25 Dateien, Stand 27.11.2026)

RTP- und PCM-Zeitachsen (`RtpPcmRecordingFeed`, `SentPcmRecordingBinding`, `RtpAudioPacketBuffer`), die
WAV-Validierung (`PcmWaveHeader`), Rufnummerninterpretation, Trefferentscheidung und UI-Dispatcher sind
streng begrenzt und schlagen bei Unklarheit fehl statt zu raten (fail-closed): SSRC-, Takt- und
Sequenzwechsel, Überlappungen, Puffergrenzen und unvollständige Suchbereiche führen zu definierten Fehlern
statt zu stillen Reparaturen. Keine eigenständigen Befunde. Die roten Aufnahme-Tests werden unter T-02 verfolgt.

## B6 – WawiCallPro.Database ✅ gelesen (Kernpfade, Stand 27.11.2026)

Gelesen: `DatabaseRepositoryContext`, `DatabaseTarget`, `DatabaseFactory`, `DatabaseMigrationLock`,
`DatabaseMigrator`, `SqliteDatabaseBackup`, `DatabaseProvisioner`/`Permissions` (Ausschnitte),
`DapperCallRepository`, `StorageContract`, Migrationen 001/003/006/015. Die übrigen Repositories folgen
demselben `RepositorySession`-Muster und wurden stichprobenartig geprüft.

Gut gelöst: Verbindungszeichenfolgen werden validiert und normalisiert (keine `AttachDBFilename`, keine
Systemdatenbanken). Schreibzugriffe sind versioniert (optimistisches Locking über `writeversion`), Commits mit
unklarem Ausgang werden als `CommitUncertain` gemeldet. SQLite-Backups laufen über die Online-Backup-API mit
Integritäts- und FK-Prüfung und werden ohne Überschreiben veröffentlicht.

- ✅ **DB-01 · Hoch · Geteilte Sperre für normale Datenbankzugriffe** –
  [`DatabaseRepositoryContext`](../WawiCallPro.Database/Repositories/DatabaseRepositoryContext.cs)
  verwendet `AcquireSharedAsync` für Repository-Transaktionen. SQLite teilt den Sidecar-Lesehandle,
  SQL Server den Application Lock und PostgreSQL den Advisory Lock. MySQL und MariaDB reservieren
  pro Zugriff einen von 64 Slots. Exklusive Wartung sperrt dort weitere Zugriffe und wartet, bis alle
  Slots frei sind. Migrationen und SQLite-Sicherung/-Restore behalten ihren exklusiven Einstieg.
  Die Schemaprüfung läuft pro Operation innerhalb der Sperre, damit ein zwischenzeitlicher
  Schemawechsel erkannt wird.
  Pro-Debug-Abnahme nach dem separaten DB-02-Commit `cb6c86c`: 169 Datenbanktests und der isolierte
  Providerlauf für SQL Server LocalDB 15.00.4382, PostgreSQL 17.11, MySQL 8.4.9 und MariaDB 11.1.2
  bestanden. Der Sperrtest hielt auf allen fünf Engines einschließlich SQLite zwei
  Repository-Transaktionen gleichzeitig offen und prüfte den Ausschluss exklusiver Zugriffe
  in beide Richtungen. Auch die konkurrierenden Schreibtests bestanden. App und Konsole bauten
  mit 0 Warnungen und 0 Fehlern. Prüfskript: `scripts/test-database-providers.ps1 -LexwareProductLine Pro`.
- ✅ **DB-02 · Mittel · Transaktionswiederholung bei Serialisierungskonflikten** –
  [`DatabaseRepositoryContext.cs`](../WawiCallPro.Database/Repositories/DatabaseRepositoryContext.cs)
  wiederholt eindeutig zurückgerollte Transaktionen höchstens dreimal, einschließlich
  entsprechend klassifizierter Fehler beim Commit. Jeder Versuch beginnt eine neue
  Transaktion. Andere Commit-Fehler bleiben `CommitUncertain` und werden nicht automatisch
  wiederholt. Die Isolationsstufe bleibt `Serializable`.
  Pro-Debug-Abnahme separat mit exklusiver Sperre: 168 Datenbanktests, darunter
  Rollback und Wiederholungsgrenze. Ein aufgeschobener Trigger in einer isolierten
  PostgreSQL-Instanz löste `40001` gezielt beim Commit aus. Die Wiederholung
  speicherte genau einen Datensatz. Ein unklassifizierter Commit-Fehler löste keine
  Wiederholung aus. App und Konsole bauten mit 0 Warnungen und 0 Fehlern.
- ⬜ **DB-03 · Niedrig · N+1-Abfragen** – `DapperCallRepository.GetPageAsync` lädt mit Gesprächspartner-Filter
  die Kandidaten zeilenweise nach (Z. 55–60). `HistoryRecordingPlayback.PlayCoreAsync` fragt jeden
  offenen Konvertierungsauftrag einzeln ab. → Gesammelte Abfragen über `In(...)` bzw. `= ANY(...)`.
- ✅ **DB-04 · Verweis** – Die direkten ADO.NET-Abfragen wurden in **R-07** auf Dapper umgestellt.

## B7 – WawiCallPro.Utilities ✅ gelesen (Kernpfade, Stand 27.11.2026)

Gelesen: `ConfigurationStore`, `ClientKeyEncryptor`, `ProductLicenseService` (Aktivierung/Validierung),
`CrashReporting`/`CrashReportUploader`, `SafeFileLoggerProvider`, `ProductPluginRuntime`, `PluginTrust`,
`FunctionPluginRuntime`, `LexwareInstallation`, `RecordingArchive`, `RecordingConversionBatch`; übrige
Persistence-Dienste per Musterprüfung (gekapselte Fehlercodes, keine verschluckten Abbrüche).
Positiv: Crash-Reports ohne Meldungstexte/Argumente/Pfade, Upload nur bei aktivierter Produktkonfiguration;
Log nur strukturiert ohne fremde Meldungen; Einstellungen mit Hash-Konfliktschutz.

- ⬜ **UT-01 · Mittel · Client-Key-„Verschlüsselung“ mit eingebautem Schlüssel** –
  [`ClientKeyEncryptor`](../WawiCallPro.Utilities/Configuration/ClientKeyEncryptor.cs) (Z. 13–14) leitet den
  AES-128-Schlüssel aus der Konstante `"LxTranslate.LexwareClientKey.AES128.v1"` ab. Jeder, der die DLL
  hat, kann damit jeden „verschlüsselten“ `LexwareApi.ClientKey` aus `appsettings.json` entschlüsseln. CBC
  ohne MAC bietet außerdem keinen Integritätsschutz, und der Seed stammt erkennbar aus LxTranslate. Die
  UI und AGENTS.md sprechen von „verschlüsselt“ (`ClientKeyExitPrompt`, Debug-Pro-Buildaktion).
  → Ehrlich als Verschleierung dokumentieren oder echten Schutz einführen: DPAPI `CurrentUser` bzw.
  `LocalMachine` je Installationsart oder Bereitstellung über den Lizenzserver. Den produktspezifischen
  Seed nicht aus LxTranslate übernehmen. Die Abwägung in der CRA-Akte festhalten.
- ⬜ **UT-02 · Niedrig · Einstellungsdatei nicht dauerhaft gespeichert vor dem Ersetzen** –
  `ConfigurationStore.SaveCoreAsync` ([Z. 172–176](../WawiCallPro.Utilities/Configuration/ConfigurationStore.cs))
  schreibt die temporäre Datei mit `File.WriteAllBytesAsync` **ohne** `Flush(flushToDisk: true)` und
  ersetzt anschließend per `File.Move(…, true)`. Bei einem Stromausfall kann die ersetzte Datei leer oder
  abgeschnitten sein. Weil ungültige Einstellungen bewusst nicht repariert werden, startet die App danach
  nicht mehr. Die anderen Schreibpfade der Solution (Outbox, Journal, Crash-Reports) spülen dagegen
  ausdrücklich auf die Platte. → `FileStream` mit `Flush(true)` verwenden. Außerdem wird
  `ProductClientKeyEdit.Commit()` erst **nach** dem Ersetzen ausgeführt (Z. 174–176). Ein Fehler dort
  meldet „nicht gespeichert“, obwohl die Einstellungen bereits ersetzt sind. → Reihenfolge und Meldung
  angleichen bzw. beide Dateien vorbereiten und dann nacheinander veröffentlichen.
- ⬜ **UT-03 · Niedrig · Eine beschädigte Plugin-DLL blendet alle Produktplugins aus** –
  `ProductPluginRuntime.GetAvailablePlugins` ([Z. 43–58](../WawiCallPro.Utilities/Plugins/ProductPluginRuntime.cs))
  ruft `AssemblyName.GetAssemblyName` ohne Fehlerbehandlung auf. Eine beschädigte oder gesperrte DLL in
  einem Unterordner von `plugins` (`BadImageFormatException`, `IOException`) lässt damit die gesamte
  Pluginliste und den Pluginwechsel fehlschlagen. `FunctionPluginRuntime.ReadChoice` (Z. 136–149) fängt
  dieselben Fehler dagegen pro Datei ab. → Fehler pro Eintrag abfangen und den Eintrag als nicht verfügbar
  melden oder auslassen.
- ⬜ **UT-04 · Niedrig · Wechsel des Aufnahmeordners blockiert den Start** – Ein vorgemerkter Wechsel
  (`RecordingStorage.PendingDirectory`) wird in `RecordingArchive.OpenAsync`
  ([Z. 16–55](../WawiCallPro.Utilities/Operations/RecordingArchive.cs)) während `HostExecution.RunAsync`
  (Z. 35–36) ausgeführt. Dabei wird **der gesamte bisherige Aufnahmeordner kopiert**, bevor der Host
  startet: ohne Fortschrittsanzeige, ohne Abbruchmöglichkeit in der UI und bei Gigabytes an Aufnahmen
  über viele Minuten. Ein Fehler setzt nur `RecordingArchiveSwitchPending` und wiederholt die komplette
  Kopie beim nächsten Start. → Kopie im Hintergrund mit Fortschritt und Abbruch ausführen. Bereits
  kopierte, verifizierte Dateien beim Fortsetzen überspringen.

- ✅ **UT-05 · Niedrig · Konvertierungsfehler pro Auftrag nachvollziehbar** –
  Die Warnung `RecordingConversionJobFailed` enthält in den Protokolldetails die interne
  Auftrags-ID, die Phase und einen festen Fehlercode. Sie wird unabhängig von der Sammelwarnung
  ausgegeben. Die Details lassen WAV-Pfade, personenbezogene Daten und rohe Ausnahmetexte aus.
  [Warteschlange](../WawiCallPro.Utilities/Persistence/RecordingConversionQueue.cs)
  - Der Regressionstest liest das tatsächliche JSONL-Betriebsprotokoll. Er prüft drei Läufe
    mit gleicher Anzahl zurückgestellter Aufträge und unterschiedlichen IDs sowie Fehlern beim
    Start, bei der Ausführung und bei der Freigabe. Ein regulär als fehlgeschlagen bestätigter
    Auftrag erhält ebenfalls einen Eintrag. Debug/Pro für Any CPU mit 0 Warnungen und 0 Fehlern
    gebaut. 465 Utilities-Tests und 9 Console-Protokolltests bestanden. App und Console starteten
    erfolgreich mit isolierten Diagnoseprofilen.
    [Regressionstest](../WawiCallPro.Utilities.Tests/RecordingConversionQueueTests.cs)

## B8 – WawiCallPro.Office ✅ gelesen (16 Dateien, Stand 27.11.2026)

Gut gelöst: Tokens und Client-Secrets liegen DPAPI-geschützt im `MailTokenStore`. Interaktive Anmeldung gibt
es nur bei „Verbinden“. Konto und Identität werden bei stillen Abrufen erneut geprüft (`RemoteIdentity`).
URLs sind gegen Host, UserInfo, Fragment und Länge abgesichert (`MailHttp`), Abfrageparameter werden mit
`EscapeDataString` kodiert. Siehe auch R-11 (temporäre Outlook-Anhänge).

- ⬜ **OF-01 · Mittel · App-Berechtigung für Microsoft 365 wirkt mandantenweit** – Bei
  `ApplicationAuthentication` holt `MailAuthentication.MicrosoftAsync`
  ([Z. 53–61](../WawiCallPro.Office/MailAuthentication.cs)) per Client Credentials ein Token für
  `https://graph.microsoft.com/.default`. Mit der dafür nötigen Anwendungsberechtigung `Mail.Read` kann das
  Client-Secret **jedes Postfach des Mandanten** lesen, nicht nur das eingetragene `Mailbox`. Das Secret
  liegt auf jedem Arbeitsplatz, der das Konto nutzt. → In Einstellungsdialog und Dokumentation verpflichtend
  auf die Einschränkung per Exchange **RBAC for Applications** bzw. Application Access Policy hinweisen und
  das in der CRA-Bedrohungsanalyse festhalten. Optional prüfen, ob die Antwort für ein fremdes Postfach
  abgelehnt wird (Testkonto).
- ⬜ **OF-02 · Niedrig · Gmail-Import übernimmt Spam und Papierkorb** – `GmailConnector`
  ([Z. 35](../WawiCallPro.Office/GmailConnector.cs)) fragt mit `includeSpamTrash=true` ab. Spam- und
  gelöschte Nachrichten landen damit im lokalen Mail-Cache und in der Kundenansicht. Das erhöht das Risiko
  durch Phishing-Inhalte und widerspricht der Datensparsamkeit für bewusst gelöschte Mails.
  → Standardmäßig `false` setzen und höchstens pro Ordner gezielt zulassen.

- ✅ **OF-03 · Info · Mailimport unterscheidet Nachrichten mit fehlender oder gleicher Message-ID** –
  Die Nachprüfung korrigiert den ursprünglichen Befund. [Gmail](../WawiCallPro.Office/GmailConnector.cs#L53-L84)
  und [Graph](../WawiCallPro.Office/GraphMailConnector.cs#L75-L79) speichern den Header im separaten
  Feld `InternetMessageId`. Sie lassen `StableId` frei. Der [Import](../WawiCallPro.Office/MailImportService.cs#L62-L80)
  verwendet dadurch `Content.Key.Id`, also die ID des Anbieters. Für Graph fordert der Client
  [unveränderliche IDs](../WawiCallPro.Office/MailHttp.cs#L23-L28) an. Die Cache-Identität und bestehende
  Einträge erfordern für diesen Fall keine Migration. Die neuen [Connector-Tests](../WawiCallPro.Office.Tests/MailConnectorTests.cs)
  prüfen fehlende und identische Header mit unterschiedlichen Provider-IDs. Der
  [Importtest](../WawiCallPro.Office.Tests/MailImportServiceTests.cs) bestätigt getrennte SQLite-Einträge
  und die gezielte Aktualisierung einer Nachricht im zweiten Synchronisationslauf.
  Nachweis Pro Debug: 83 Office-Tests erfolgreich, darunter sechs neue Testfälle.

- ✅ **OF-04 · Mittel · Mehrseitige Ordner setzen den Import beim nächsten Lauf fort** –
  `MaximumMessages` begrenzt den regulären Import pro Ordner und Lauf. Der Import speichert
  die letzte abgerufene Seite vollständig mit ihrem Cursor und bearbeitet danach weitere Ordner.
  Bestehende Cursor bleiben verwendbar. Der Cache bereinigt beim vollständigen Abgleich ungesehene
  Nachrichten erst mit der letzten Seite. Beim expliziten Neuaufbau bleibt der aktive Cache bei
  Überschreitung des Limits erhalten. Die Offline-Suche hat eine eigene Obergrenze von 100 000
  geprüften Nachrichten. [Beschreibung des SQLite-Mailcaches](Architektur.md#optionaler-lokaler-sqlite-mailcache-18112026)
  - Pro Debug, Any CPU, mit 0 Warnungen und 0 Fehlern gebaut. Alle 88 Office-Tests bestanden.
    Neue Regressionstests belegen das Überschreiten des Kontingents an einer Seitengrenze, den
    Wiederanlauf mit unveränderten Einstellungen, den Import des zweiten Ordners, die Bereinigung
    erst nach der letzten Seite und den Erhalt des aktiven Caches beim abgelehnten Neuaufbau.
    [Importtest](../WawiCallPro.Office.Tests/MailImportServiceTests.cs)
    [Neuaufbautest](../WawiCallPro.Office.Tests/MailCacheTests.cs)

- ✅ **OF-05 · Mittel · Offline-Ansichten bleiben während Anbieterabfragen verfügbar** –
  Import und Neuaufbau behalten eine gemeinsame Schreibsperre. Die Sperre für den Zugriff
  auf die Cachedatei umfasst nur lokale Arbeit, etwa das Bestätigen einer Seite oder den
  atomaren Austausch der Datei. Bis zum Austausch lesen Ansichten beim Neuaufbau weiterhin
  aus der bisherigen Datei. Bereits gespeicherte Anhänge bleiben auch während eines
  Anbieterdownloads abrufbar. [MailCacheService](../WawiCallPro.Office/MailCacheService.cs)
  - Vier Regressionstests halten den Anbieter beim Seitenabruf, beim Abruf von Anhängen,
    beim Neuaufbau und beim manuellen Nachladen eines fehlenden Anhangs an. Ordnerliste,
    Suche, Nachricht und gespeicherte Anhänge sind in dieser Zeit abrufbar. Eine zweite
    Cacheinstanz prüft den Zugriff über die dateibasierte Sperre. Der Pro-Debug-Build für
    Any CPU meldete 0 Warnungen und 0 Fehler. Alle 92 Office-Tests bestanden.
    [Regressionstests](../WawiCallPro.Office.Tests/MailCacheTests.cs)

## B9 – WawiCallPro.Plugins.Lexware.Pro / .FinOffice ✅ gelesen (27 Dateien, Stand 27.11.2026)

Gut gelöst: Fehler werden auf feste Codes abgebildet, Upstream-Logs sind abgeschaltet (Rohantworten,
Logindaten), Standardmandant 1 wird nicht implizit gewählt, Mandanten sind an die Installations-ID gebunden,
FinOffice-Zugriffe laufen nur lesend, Redirects sind deaktiviert. Siehe auch T-03 (Ursache in `ProApiSession`).

- ⬜ **LX-01 · Mittel · Zugangsdaten an die Lexware-API ggf. unverschlüsselt im Netz** –
  `ProInstallationSource.Detect` ([Z. 101–107](../WawiCallPro.Plugins.Lexware.Pro/ProInstallationSource.cs))
  akzeptiert eine vom `LexwareApiUrlResolver` gelieferte `http://`-Adresse auch für **entfernte** Hosts.
  `ProApiConnectionFactory` schickt Benutzername, Passwort und Client-Key dann im Klartext über das LAN.
  Das betrifft eine Netzwerkinstallation mit API-Dienst auf einem Server. → `http` nur für Loopback
  zulassen, sonst `https` verlangen oder deutlich warnen und in der Benutzerdokumentation beschreiben.
  Mit Testdouble für Resolver-Ergebnisse (Loopback, entfernt mit `http`, entfernt mit `https`) belegen.
- ⬜ **LX-02 · Niedrig · Ein fehlender FinOffice-Mandant sperrt alle Mandanten** –
  `FinOfficeInstallationSource.Map` ([Z. 102](../WawiCallPro.Plugins.Lexware.FinOffice/FinOfficeInstallationSource.cs))
  wirft `CompanyUnavailable` für den **gesamten Katalog**, sobald die Datenbankdatei eines einzigen Mandanten
  fehlt, etwa bei einem archivierten, verschobenen oder gelöschten Mandanten. Danach stehen Rufnummernsuche
  und Mandantenauswahl für alle Mandanten nicht mehr zur Verfügung. → Betroffenen Mandanten als nicht
  verfügbar kennzeichnen und die übrigen weiter anbieten. Strukturelle Katalogfehler bleiben fehlersperrend.
- ⬜ **LX-03 · Niedrig · Katalog wird bei jedem Lesezugriff neu ermittelt** –
  `FinOfficeCompanySession.ReadAsync` ([Z. 23](../WawiCallPro.Plugins.Lexware.FinOffice/FinOfficeCompanySession.cs))
  ruft vor **jeder** Operation `DetectAsync` auf. Das bedeutet jedes Mal Registry-Erkennung, Lesen der
  Firmen-Datenbank und Dateiprüfungen aller Mandanten. Bei Rufnummernsuchen über viele Mandanten
  vervielfacht sich das. → Installation mit kurzer Gültigkeit oder Änderungsprüfung (Dateizeitstempel)
  zwischenspeichern und nur bei Fehlern sofort neu ermitteln.

## B10 – WawiCallPro.Console ✅ gelesen (15 Dateien, Stand 27.11.2026)

Gut gelöst: Zugangsdaten werden nur interaktiv und verdeckt erfasst, niemals über Argumente oder Umleitung.
Die N/P/G/Q-Navigation passt sich der Terminalgröße an, und umgeleitete Ausgaben werden vollständig ohne
Tastaturabfragen geschrieben (AGENTS.md-konform). Leere Tabellen sind abgefangen.

- ✅ **CN-01 · Mittel · Console kann aktuelle Betriebsprotokolle nicht mehr lesen** –
  [`DiagnosticLogReader.Parse`](../WawiCallPro.Console/Diagnostics/DiagnosticLogReader.cs) (Z. 51–53)
  verlangt **genau** sieben Eigenschaften (`TimestampUtc, RunId, ProcessId, Level, Event, EventId,
  ExceptionType`). `SafeFileLoggerProvider` schreibt seit `230af10` („Show exact file-backed diagnostics…“,
  27.11.2026) zusätzlich `Sequence` und `Details` (Z. 103–114). Jede aktuelle Zeile führt damit zu
  „Betriebsprotokoll konnte nicht vollständig gelesen werden“: Die Diagnose-Logauswertung der Console ist
  ausgefallen. Das erklärt den roten Test `DiagnosticLogTests.ReaderSharesFilesWithActiveWritersAndReturnsAllCompletedRecords` (T-02).
  → Leser auf das neue Schema anheben, `Sequence` prüfen und `Details` begrenzt zulassen. Schreiber und
  Leser über einen gemeinsamen Schema-Vertrag in `WawiCallPro.Utilities` koppeln und mit einem Test absichern.

## B11 – Plugin.Windows, PhoneMenu, Plugins.JtlWawi, Functions.Dummy* ✅ gelesen (Stand 27.11.2026)

`WawiCallPro.Plugin.Windows` ist sauber: Views und Einstellungen werden über Leases auf dem UI-Dispatcher
erzeugt und entsorgt, Registrierungen sind begrenzt (32 Sitzungen, 1024 Nutzer), Fehlertexte fest.
`WawiCallPro.PhoneMenu` enthält derzeit keinen Code, nur eine Projektreferenz.

  - ✅ Erledigt 28.11.2026: `DiagnosticLogReader` akzeptiert das aktuelle Schema (`Sequence` > 0 und `Details`
    als Zeichenkette oder `null`) und weiterhin das alte Schema mit sieben Feldern. Unvollständige oder falsch
    typisierte neue Zeilen werden mit fester Meldung abgelehnt (drei zusätzliche DataRows). `DiagnosticLogTests` 9/9.
- ⬜ **KL-01 · Mittel · Test- und Beispielplugins werden mit ausgeliefert** – `WawiCallPro.App.csproj`
  (Z. 28–30) referenziert `Plugins.JtlWawi` (nur lokale Beispieldaten „JTL-Wawi – Beispielkunde“),
  `Functions.DummyStatus` und `Functions.DummyClock`. `GetWawiPluginDeploymentFiles`
  (`Directory.Build.targets`, Z. 52–60) kopiert alle Plugin-Projekte ohne Konfigurations- oder
  Editionsbedingung nach `plugins\` bzw. `function-plugins\`, im Debug-Ausgabeordner nachweisbar. Damit
  erscheinen „JTL-Wawi“ und die Dummy-Funktionen beim Kunden in Pluginliste und Pluginwechsel, obwohl sie
  keine echte Datenquelle anbinden (CRA: keine unnötigen Komponenten, Irreführung).
  → In Release/Publish ausschließen (Bedingung oder eigenes Test-Paket) und mit einer Prüfung der
  Velopack-Ausgabe belegen. `WawiCallPro.PhoneMenu` ohne Code aus der Solution entfernen oder füllen.
- ⬜ **KL-02 · Niedrig · Reste der anderen Edition nach Editionswechsel** – Im aktuellen Pro-Debug-Ausgabeordner
  (`WawiCallPro.App\bin\Debug\net11.0-windows10.0.19041.0`) liegen nach dem Wechsel von FinOffice auf Pro noch
  `plugins\WawiCallPro.Plugins.Lexware.FinOffice\runtimes\{x64,x86}` als leere Ordner,
  `plugins\WawiCallPro.Plugins.Dummy\` (leer) und `System.Data.SQLite.dll.config` im Stamm. Die Assemblies
  selbst fehlen korrekt. AGENTS.md verlangt, dass Reste der anderen Edition einschließlich alter
  Plugin- und Runtime-Unterordner entfernt werden. → Bereinigung in `Directory.Build.targets` um leere
  Verzeichnisse und `System.Data.SQLite.dll.config` ergänzen, für Build und Publish in beiden Wechselrichtungen.

## B12 – Tools ✅ gelesen (StripDxLicenseInformation, ComPrototype.TestWorker, OutlookImport.Tests, Stand 27.11.2026)

- ⬜ **TL-01 · Mittel · Entfernen der DevExpress-Lizenzinformation unbelegt** –
  `Tools/StripDxLicenseInformation` entfernt in **Release** (`Directory.Build.targets`, Z. 148–175) per Mono.Cecil
  alle `DXLicenseInformation`-Attribute aus `WawiCallPro*.dll/exe` in Build- und Publish-Ausgabe. Laut
  DevExpress-Dokumentation („Use DevExpress .NET Products in Popular CI Systems“, v26.1) muss die
  Lizenzinformation zur Buildzeit **in die Binärartefakte injiziert** werden. Ob die Controls nach dem
  Entfernen zur Laufzeit lizenziert bleiben (keine Trial-Hinweise) und ob das Entfernen mit der
  DevExpress-EULA vereinbar ist, ist im Repository nicht belegt. Die Projektregel erlaubt derzeit nur
  Debug-Builds, deshalb ist das ungetestet. → Mit ausdrücklicher Freigabe einen Release-Build auf einer
  sauberen VM ohne DevExpress-Installation starten und auf Trial-Hinweise prüfen. Zweck und Rechtsgrundlage
  (z. B. Schutz personenbezogener Lizenzdaten) dokumentieren bzw. bei DevExpress bestätigen lassen.

`ComPrototype.TestWorker` ist als nicht veröffentlichbares Testwerkzeug gekennzeichnet (`IsPublishable=false`),
`OutlookImport.Tests` ist ein reiner Testcontainer. Keine weiteren Befunde.

## B13 – WawiCallPro.Interfaces und ThirdParty/DtmfDetection ✅ gelesen (Stand 27.11.2026)

`WawiCallPro.Interfaces` enthält nur Verträge, Records und Enums (207 Typen) ohne Logik. Einzige Ausnahme ist
die Standardimplementierung `IFunctionPlugin.Execute` mit Sync-over-Async, die vom Host nicht genutzt wird.
`ThirdParty/DtmfDetection` (mit `LICENSE`) wird nur von `WawiCallPro.App.Tests` referenziert und nicht
ausgeliefert. Die DTMF-Erkennung im Produkt läuft über SIPSorcery (`OnDtmfTone`). Keine Befunde.

## B14 – Testprojekte ✅ geprüft (11 Projekte, ca. 1 440 Testmethoden, Stand 27.11.2026)

Gut: Registry-Tests verwenden zufällige, isolierte Pfade unter `Software\WawiCallPro\Tests\…` und räumen
gezielt auf, mit Präfixprüfung vor `DeleteSubKeyTree`. Hardware- und Audiotests sind ausdrücklich opt-in
(`Assert.Inconclusive` ohne Umgebungsvariable), DPAPI-Tests sind auf Windows beschränkt. Es gibt keine
Zugriffe auf echte Profile unter `%LocalAppData%`.

- ✅ **TE-01 · Mittel · Rote Tests bleiben unbemerkt** – `MailCacheTests` ist seit `ccd3d53` (23.11.2026)
  rot (T-01), `DiagnosticLogTests` seit `230af10` (27.11.2026, CN-01), dazu kommen T-02 und T-03. Der
  vorhandene Workflow [`.github/workflows/debug.yml`](../.github/workflows/debug.yml) läuft nur bei Pushes auf
  `main` (Feature-Branches wie `feature/mail-connectors` werden nicht geprüft) und ruft nur
  `scripts/build-debug.ps1` auf, das **keine Tests** ausführt. Es gibt auch keinen Git-Hook.
  AGENTS.md verlangt „Erst fertigmelden, wenn die erforderlichen Prüfungen abgeschlossen sind“.
  → Den Workflow um einen Schritt mit den fensterlosen Testprojekten (Debug, Pro und FinOffice laut Matrix)
  erweitern, auf `pull_request` und Feature-Branches ausdehnen und lokal ein gleichwertiges Skript
  `scripts/test-headless.ps1` bereitstellen. 102 Stellen mit
  `Task.Delay`/`Thread.Sleep` auf mögliche Zeitabhängigkeit (Flakiness) prüfen und, wo möglich, auf
  `TimeProvider` umstellen.
  - ✅ Erledigt 28.11.2026: Neues Skript [`scripts/test-headless.ps1`](../scripts/test-headless.ps1) führt alle
    fensterlosen Testprojekte der gewählten Produktlinie in Debug aus und schlägt fehl, sobald ein Projekt rot
    ist (Logs unter `.artifacts/tests`). `debug.yml` ruft es nach dem Build mit `-NoBuild` auf und läuft zusätzlich
    bei `pull_request`. Das Skript ist unter „Scripts“ in der Solution eingetragen und in `Docs/Build.md`
    beschrieben. Lokaler Nachweis Pro: 10 Projekte, 1 632 Tests bestanden. FinOffice prüft nur die CI-Matrix.
    Der Punkt `Task.Delay`/`Thread.Sleep` auf `TimeProvider` umstellen bleibt als Verbesserung offen (kein roter Test).
- ⬜ **AP-06 · Niedrig · Einstellungsdialog verwirft Änderungen ohne Rückfrage** – „Abbrechen“ und das
  Fenster-X schließen `FrmSettings` über `Settings_FormClosing`
  ([`FrmSettings.cs:110–124`](../WawiCallPro.App/Views/FrmSettings.cs)) und `SettingsPage.StopAsync`
  (Z. 180–203) **ohne Prüfung auf Änderungen** an den allgemeinen Tabs (SIP, Audio, Aufnahme, Mail, Abgleich).
  Nur Plugin-Entwürfe werden über `RequireCleanPluginDraft` geschützt, und das nur beim Pluginwechsel bzw.
  Import. Zudem läuft `StopAsync` im `async void`-Handler ohne `try/catch`. Ein Fehler beim Schließen,
  etwa beim Aufräumen des Plugin-Editors, landet in `AppExceptionBoundary` und beendet die App (AP-01).
  → Dirty-Erkennung (Snapshot-Vergleich wie in `SaveMailSettingsAsync`) mit Rückfrage
  Speichern/Verwerfen/Abbrechen. Fehler beim Schließen lokal behandeln und im Log-Fenster melden.
- ⬜ **AP-07 · Niedrig · Technische Installations-ID in der Anrufzuordnung sichtbar** –
  `CallerLookupPage.UpdateFocusedDetails` ([Z. 251](../WawiCallPro.App/Views/CallerLookupPage.cs)) zeigt
  `"Installation: " + Party.Company.InstallationId`, also z. B. `lexware-pro/<sha256>` bzw. eine
  benutzerdefinierte ID, sowie interne Cache- und Regelrevisionen an. AGENTS.md: „Nur den Mandantennamen
  anzeigen; technische IDs bleiben intern.“ → Firmenname aus der Gruppe anzeigen. Technische Angaben nur
  im Log oder in der Diagnoseansicht (`PhoneNumberDiagnosticsPage`) ausgeben.
- ⬜ **AP-08 · Niedrig · Doppelte Einträge in der Gesprächshistorie beim Laden** – `HistoryPage.LoadCallsAsync`
  ([Z. 207–214](../WawiCallPro.App/Views/HistoryPage.cs)) lädt den ganzen Zeitraum per
  **OFFSET**-Paging in 500er-Seiten (Reihenfolge `startedatutc DESC, id ASC` im
  [Repository](../WawiCallPro.Database/Repositories/DapperCallRepository.cs#L43-L49)). Beginnt während des Ladens ein neues
  Gespräch, auch an einem anderen Arbeitsplatz, verschieben sich die Offsets: Ein Eintrag erscheint doppelt
  im Grid, oder einer am Seitenrand fehlt. Große Zeiträume werden außerdem vollständig in den Speicher
  geladen. → Keyset-Paging verwenden (`startedatutc, id` als Fortsetzungsschlüssel) und optional die
  Anzeige begrenzen bzw. nachladen.

## B15 – Solution, Bootstrap, CI und Testwerkzeuge

Geprüft wurden Solution-Zuordnung, Manifest und Wiederverwendung von Arbeitsverzeichnissen,
der editionsbezogene Debug-Build und die CI-Testauswahl. Der
[`Database.TestWorker`](../WawiCallPro.Database.TestWorker/Program.cs) ist der separate
Prozess für Migrations- und Sperrprüfungen. `OutlookImport.Tests` liegt unter `Tools/`
außerhalb der Hauptsolution. Dieser Testcontainer ist in der Pro-/FinOffice-Testmatrix
aus B14 nicht enthalten.

- ✅ **CI-01 · Hoch · Pull Requests vom selbst gehosteten Runner trennen** –
  [`debug.yml`](../.github/workflows/debug.yml) prüft den Merge-Diff eines Pull Requests
  auf einem GitHub-gehosteten Runner. Der interne Windows-Build ist auf Pushes und manuelle
  Läufe für `main` in einem privaten Repository begrenzt. Das aktuelle GitHub-Repository ist öffentlich.
  Für Pro-Build und fensterlose Tests steht der [lokale Prüfweg](Build.md#lokaler-debug-build) bereit.
  Die Job-Bedingungen wurden lokal für öffentliche und private PRs, `main` und andere Refs
  geprüft. Der Merge-Diff-Check akzeptierte einen sauberen Diff und wies einen Diff mit
  nachgestelltem Leerzeichen im temporären Testrepository zurück.
  Der Repository-Inhaber hat in GitHub unter **Settings → Actions → Runners** geprüft und
  bestätigt, dass für das öffentliche Repository kein interner Runner registriert ist.
  Die Job-Bedingung beschränkt nur diesen Workflow. Für einen späteren internen Build in
  einem privaten Repository die Runner-Gruppe an den freigegebenen Workflow auf `main` binden.
  Ein GitHub-Lauf des lokal geprüften Workflows steht bis zur Veröffentlichung aus. Die Rollback-Referenz
  für die Workflow-Änderung ist `52e92b3`. Den alten PR-Trigger für einen internen Runner nur
  bei nachgewiesener Isolation wieder aktivieren.
  [GitHub-Dokumentation zur Absicherung selbst gehosteter Runner](https://docs.github.com/en/actions/reference/security/secure-use#hardening-for-self-hosted-runners)

- ✅ **CI-02 · Mittel · Bootstrap provisioniert den SIP-Medienadapter** –
  [`WawiCallPro.Audio.csproj`](../WawiCallPro.Audio/WawiCallPro.Audio.csproj#L18) referenziert
  `SIPSorceryMedia.Windows.CSCore` im Schwesterverzeichnis. [`deps.json`](../deps.json) fixiert
  den Adapter auf `bb94ead` und verwendet das mitgelieferte Git-Bundle für die Commits über
  der veröffentlichten Basis. Der Bootstrap hat den Adapter und CSCore in einem leeren
  temporären Workspace von ihren Ursprüngen geklont, die Bundles angewendet und beide Pins
  mit `-CheckOnly -RequireClean` bestätigt. Der Pro-Debug-Build mit der bereitgestellten
  Adapterreferenz hatte 0 Warnungen und 0 Fehler. Die Referenz wurde nur für diese Prüfung
  per temporärem MSBuild-Import umgeleitet. Der lokale Arbeitsbaum des Adapters blieb erhalten.

- ✅ **CI-03 · Mittel · Jeder CI-Job erhält einen eigenen Bootstrap-Workspace** –
  [`debug.yml`](../.github/workflows/debug.yml) erzeugt pro Job einen neuen Stammordner
  für Hauptrepo, Schwester-Repositories und `src/`. Bootstrap, Build und Tests verwenden
  denselben Checkout. Der Workflow räumt den Job-Ordner nach der Ausführung auf und
  deaktiviert die Debug-COM-Registrierung für den temporären Pfad.
  Lokaler Nachweis mit den PowerShell-Schritten aus dem Workflow: Zwei aufeinanderfolgende
  Bootstrap-Läufe unter demselben Runner-Stamm verwendeten zuerst einen neueren und dann
  einen älteren Pin desselben Git-Test-Repositories. `-CheckOnly -RequireClean` bestätigte
  jeweils beide Ablageformen. Der erste Workspace war beim zweiten Lauf noch vorhanden.
  Ein Pinwechsel im selben Checkout wurde ohne Änderung von `HEAD` abgelehnt. Beim Aufräumen
  blieben der jeweils andere Job und eine Datei im Runner-Stamm erhalten. Die GitHub-Ausführung
  steht bis zur Veröffentlichung aus.

---

# Teil C – Priorisierte Abarbeitung

Stand 29.11.2026. Die Reihenfolge berücksichtigt offene Punkte. Je Punkt einen eigenen
Commit erstellen und den Punkt nach Fix und Prüfung auf ✅ setzen.

| Rang | Punkt | Kurzbeschreibung |
|---|---|---|
| 1 | ✅ CI-01 | Runner-Zuweisung für Pull Requests geprüft und isoliert |
| 2 | ✅ OF-03 | Bestehende Trennung der Nachrichtenidentität mit Regressionstests bestätigt |
| 3 | ✅ CI-02, ✅ CI-03 | Adapter-Pin und Bootstrap mit wechselnden Pins geprüft |
| 4 | ✅ DB-01, ✅ DB-02 | Geteilte Sperren und Transaktionswiederholung in Pro Debug geprüft |
| 5 | ✅ AP-01, ✅ R-16 | Zentrale UI-Absicherung und lokale Behandlung erwartbarer Fehler geprüft |
| 6 | ✅ AU-01, ✅ TS-02, ✅ TS-03 | Echtzeitpfad entkoppeln, Wettlauf beim Auflegen beheben und Aufnahmestart aus der SIP-Ereignisschleife lösen |
| 7 | ✅ OF-04, ✅ OF-05, ✅ UT-05 | Importlimit, Offline-Zugriffe und Konvertierungsdiagnose korrigiert |
| 8 | AP-02, ✅ AU-02, OF-01, LX-01, UT-01 | Rechts- und Datenschutzhinweise sowie Schutz von Zugangsdaten |
| 9 | KL-01, TL-01, AP-03 | Auslieferungsumfang, Lizenzattribute und Test-Hooks |
| 10 | übrige Mittel/Niedrig | Nach Projekt bündeln, je Punkt ein Commit |
