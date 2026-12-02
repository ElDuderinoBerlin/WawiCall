# Phasenplan für die Codeordner der WawiCallPro-Projekte

**Bestandsaufnahme vom 02.12.2026** · 31 Projekte, davon elf `*.Tests` und ein Test-Worker. Grundlage sind die eingecheckten Projekt- und Quelldateien sowie die Hauptsolution. Projekte außerhalb der Solution zählen mit. Die drei eingebetteten Fixture-Projekte unter `WawiCallPro.Utilities.Tests/Fixtures` sind beim zugehörigen Testprojekt berücksichtigt.

Unterordner sollen zusammengehörige Dateien leichter auffindbar machen. Ein kompakter Projektstamm ist sinnvoll, wenn das Projekt nur wenige Dateien für eine gemeinsame Aufgabe enthält. Bereits brauchbare Strukturen wie in `WawiCallPro.Core` und `WawiCallPro.Interfaces` dienen als Orientierung. Die folgenden Ordnernamen sind Vorschläge für spätere Dateiverschiebungen innerhalb der Projekte. Namespace-, Typ- und Verhaltensänderungen sind für die Ordnerphasen nicht erforderlich.

## ✅ Phase 0 – Bestand erfassen und Bedarf bewerten

17 Projekte für eine Gruppierung vormerken. Bei 14 Projekten die bestehende Struktur beibehalten. Alle fünf Umsetzungsphasen sind abgeschlossen. Jede Tabellenzeile mit einer Änderung bildet einen eigenen Arbeitsschritt mit Prüfung und Commit.

## ✅ Phase 1 – Audio als Pilot

- ✅ Alle 70 C#-Dateien aus dem Projektstamm von `WawiCallPro.Audio` nach Aufgaben verschoben. Git weist jede Verschiebung mit 100 Prozent Dateiübereinstimmung aus. Die Namespaces sind unverändert.

| Zielordner | Inhalt und Beispiele |
| --- | --- |
| `Announcements/` | Ansagen und Sprachsynthese, etwa `CloudAnnouncementSpeech.cs`, `AzureAnnouncementSpeech.cs`, `GoogleAnnouncementSpeech.cs`, `WindowsAnnouncementAudio.cs` und `WindowsAnnouncementSpeech.cs`. |
| `Devices/` | Geräteauswahl, Pegel, Spektrum und Selbsttest, etwa `WindowsAudioDeviceCatalog.cs`, `WindowsAudioEndpointMeter.cs` und `CscoreSpectrumAnalyzer.cs`. |
| `Playback/` | Wiedergabe aus der Historie, Klingeltöne und Quellenwiedergabe, etwa `HistoryRecordingPlayback.cs`, `RingtoneEndpointPlayback.cs` und `WaveSourcePlayer.cs`. |
| `Recording/` | PCM-Aufnahme und Aufnahmesitzungen, etwa `PcmRecordingSession.cs`, `RecordingSipMediaSession.cs` sowie Journal- und Wiederherstellungscode. Bei Bedarf `Recording/Recovery/` für die zusammengehörigen Journal- und Wiederherstellungsdateien nutzen. |
| `Processing/` | Konvertierung, Encoder, Mischer und Tonerzeugung, etwa `AudioFileConversion.cs`, beide `WavMixer`-Dateien, `MediaFoundationMp3Backend.cs` und `DtmfToneGenerator.cs`. |
| `SipMedia/` | RTP-Transport und allgemeine Mediensitzungen, etwa `SipRtpPcmBridge.cs` samt Factory und Interface, `SipRtpAudioReceiver.cs`, `SipRtpPcmSender.cs` und `WindowsSipMediaSessionFactory.cs`. |

Aufnahmespezifische SIP-Typen liegen unter `Recording/`. Die sechs Dateien für Aufnahmejournal und Wiederherstellung liegen unter `Recording/Recovery/`. Kleine Interfaces und Factories liegen beim zugehörigen Dienst.

Der Debug-Build für Audio, beide Anwendungshosts und die getesteten Projekte lief in Pro/Any CPU mit 0 Warnungen und 0 Fehlern. Bestanden haben 414 Konsolentests, 104 Telefonietests und 85 ausgewählte fensterlose App-Tests. Fünf App-Tests für native Audiogeräte wurden gemäß ihren Opt-in-Bedingungen übersprungen.

## ✅ Phase 2 – Telefonie und zugehörige Tests

| Status | Projekt | Empfehlung |
| --- | --- | --- |
| ✅ | `WawiCallPro.Telephony.Sip` | `Runtime/` für alle Teile von `SipTelephonyService`, `Media/` für Medien- und Klingeltonverträge, `Persistence/` für Outbox und Gesprächspersistenz. Registrierung und Abhängigkeiten bleiben am Projekteinstieg sichtbar. Debug Pro/Any CPU erfolgreich. Bestanden sind 104 Telefonie-, 414 Konsolen- und 90 fensterlose App-Tests. Vier optionale Audiogerätetests wurden übersprungen. |
| ✅ | `WawiCallPro.Telephony.Tests` | `Sip/Runtime/` für sämtliche `SipRuntimeTests*`, `Sip/Persistence/` für Outbox und Persistenz. Den einzelnen Test des Zustandsautomaten im Projektstamm lassen. Debug Pro/Any CPU erfolgreich. Alle 104 Telefonietests bestanden. |
| ✅ | `WawiCallPro.Console.Tests` | `Commands/` für Kommando- und Diagnosetests und `Audio/` mit `Rtp/` für die Audio-, Aufnahme- und RTP-Tests. Jede Partial-Testklasse einschließlich ihrer Hilfsdateien als Gruppe verschieben. `TablePagerTests.cs` ist einzeln im Stamm auffindbar. Debug Pro/Any CPU erfolgreich. Alle 414 Konsolentests bestanden. |
| ✅ | `WawiCallPro.Core.Tests` | `Audio/`, `Companies/` und `PhoneNumbers/` an den Fachbereichen in Core ausrichten. `DispatcherTests.cs` und `QueuedSynchronizationContext.cs` gemeinsam unter `Threading/` ablegen. Einzelne Tests wie `PartySearchTests.cs` können im Stamm bleiben. Debug Pro/Any CPU erfolgreich. Alle 307 Core-Tests bestanden. Der einzelne Kontaktindextest bleibt wie der Verzeichnistest im Stamm. |

## ✅ Phase 3 – Datenbank, Mail und Utilities

| Status | Projekt | Empfehlung |
| --- | --- | --- |
| ✅ | `WawiCallPro.Database` | Die vorhandenen `Contracts/`, `Migrations/`, `Repositories/`, `Schema/` und `Cache/` verwenden. Die 19 C#-Dateien im Stamm nach `Connections/` (Factory, Ziel, Typ und Verbindungsoptionen), `MigrationRuntime/` (Runner, Sperre, Versionsverwaltung) und `Maintenance/` (Provisionierung und Sicherungen) sichten. SQL-Dialekthilfen bei `Schema/` einordnen. Debug Pro/Any CPU erfolgreich. 171 Datenbanktests sowie 576 Tests in Utilities, Office, Konsole und App bestanden. Providerabnahme auf SQLite, SQL Server, PostgreSQL, MySQL und MariaDB bestanden. |
| ✅ | `WawiCallPro.Database.Tests` | `Migrations/` mit den zugehörigen Fixtures, `Providers/` für Engine-Kompatibilität, `Recordings/` für Journale, Abfragen und Artefakte sowie `Backup/` für SQLite- und Server-Sicherungen. Allgemeine Repository- und Vertragstests bei Bedarf unter `Repositories/` bündeln. Debug Pro/Any CPU erfolgreich. Alle 171 Datenbanktests und die Providerabnahme auf SQLite, SQL Server, PostgreSQL, MySQL und MariaDB bestanden. |
| ✅ | `WawiCallPro.Office` | `Connectors/` für Gmail, Graph und Outlook; `Accounts/` für Konten und Anmeldung; `Import/` für Import, MIME und Anhangsdateien; `Cache/` für Cache und dessen geschützte Daten. Die Zuordnung der verlinkten Outlook-Quellen in der Projektdatei berücksichtigen. Verlinkte Outlook-Quellen erscheinen unter Connectors/Outlook/Reference. Debug Pro/Any CPU erfolgreich. Alle 96 Office-Tests und der Datenbank-Mailimporttest bestanden. |
| ✅ | `WawiCallPro.Office.Tests` | `Cache/` für die beiden Teile von `MailCacheTests`, `Import/` für Import und temporäre Outlook-Anhänge. Konfigurations- und Connectortests sind im Stamm gut auffindbar. Debug Pro/Any CPU erfolgreich. Alle 96 Office-Tests bestanden. |
| ✅ | `WawiCallPro.Utilities` | Die vorhandene Gliederung vertiefen. Unter `Persistence/` gruppieren sich 43 Dateien um `Recordings/`, `PhoneMatching/` und `Database/`. In `Operations/` gehören Logger und Log-Diagnose zusammen. Weitere Unterordner dort erst ableiten, wenn ihre Zuständigkeit eindeutig ist. Arbeitsplatzkennung und Gesprächsherkunft bleiben direkt unter Persistence. Debug Pro/Any CPU erfolgreich. Bestanden sind 476 Utilities-, 96 Office-, 414 Konsolen-, 104 Telefonie- und 75 fensterlose App-Tests. |
| ✅ | `WawiCallPro.Utilities.Tests` | Die 45 C#-Dateien im Stamm nach `Configuration/`, `Recordings/`, `PhoneMatching/`, `Database/`, `Plugins/` sowie bei Bedarf `Hosting/` und `Operations/` gruppieren. Die eigenständigen Projekte `RuntimePlugin`, `SignedRuntimePlugin` und `PrivateDependency` behalten ihren Platz unter `Fixtures/` samt bestehendem Kompilierausschluss. Die beiden Plugin-Testhelfer verwenden die neuen relativen Pfade zu Fixtures. Debug Pro/Any CPU erfolgreich. Alle 476 Utilities- und 171 Datenbanktests sowie die Providerabnahme auf SQLite, SQL Server, PostgreSQL, MySQL und MariaDB bestanden. |

## ✅ Phase 4 – COM-Automation und Plugin-Oberflächen

| Status | Projekt | Empfehlung |
| --- | --- | --- |
| ✅ | `WawiCallPro.Automation` | `Registration/` für Klassenregistrierung und COM-Optionen, `Dispatch/` für Dispatch und Eingabeverarbeitung, `Operations/` für Router und fachliche Aufrufe. Anwendungseinstieg und Dienstregistrierung bleiben im Stamm. Debug Pro/Any CPU erfolgreich. Alle 24 Automationstests einschließlich x86- und x64-Typbibliothek sowie 66 fensterlose App-COM-Tests bestanden. |
| ✅ | `WawiCallPro.Plugin.Windows` | `Parties/` für Suche, Aufträge und fachliche Listen, `Settings/` für Mandantenauswahl und Einstellungsregistrierung. Allgemeine UI-Verträge und gemeinsam genutzte Hilfen im Stamm lassen, solange sie dort übersichtlich bleiben. Debug Pro/Any CPU erfolgreich. Alle fünf verschobenen Designer-Dateitripel und ihre eingebetteten Ressourcennamen geprüft. 98 Pro-Adaptertests, 37 Utilities-Plugin-Tests und 34 fensterlose App-Tests bestanden. |
| ✅ | `WawiCallPro.Plugins.Lexware.Pro` | `Directory/` für Verzeichnis, Adressen, Aufträge, Projekte und Einkäufe, `Connection/` für API-Verbindung und Sitzung, `Settings/` für die beiden Designer-Seiten und Einstellungslogik. Der Plugin-Einstieg bleibt im Stamm. Debug Pro/Any CPU erfolgreich. Beide Designer-Dateitripel und ihre eingebetteten Ressourcennamen geprüft. 98 Adaptertests und sechs fensterlose App-Tests bestanden. Plugin- und Editionsausgabe beider Hosts geprüft. |
| ✅ | `WawiCallPro.Plugins.Lexware.FinOffice` | `Directory/` und `Connection/` analog nach Zuständigkeit einführen. Plugin-Einstieg, Dienstregistrierung und Fähigkeiten im Stamm belassen. Diesen Schritt durchführen, sobald die benötigte FinOffice-Build- und Testfreigabe vorliegt. Debug FinOffice/Any CPU erfolgreich. 54 Adaptertests und 36 fensterlose App-Tests bestanden. Plugin- und Editionsausgabe beider Hosts einschließlich eigener SQLite.Interop für x86 und x64 geprüft. Reguläre Debug-Hostausgaben anschließend wieder als Pro gebaut und geprüft. |

## ✅ Phase 5 – Desktop-Anwendung und Tests

| Status | Projekt | Empfehlung |
| --- | --- | --- |
| ✅ | `WawiCallPro.App` | `Views/` nach `Calls/`, `History/`, `Settings/`, `Audio/`, `Mail/` und `Database/` gliedern. Die vorhandenen `DbConnection/`-Controls mit dem Datenbankassistenten abstimmen. In `Hosting/` zunächst die gut abgrenzbaren Gruppen `Startup/`, `Automation/` und `Logging/` bilden. `Program.cs` und die `MainForm`-Familie im Stamm lassen. Die Verbindungscontrols liegen unter Views/Database/DbConnection. Debug Pro/Any CPU und Plugin-Ausgabe beider Hosts geprüft. 273 fensterlose App-Tests bestanden, fünf optionale Audiogerätetests übersprungen. 28 Designer-Dateitripel und die Namen und Inhalte der statischen Assembly-Ressourcen geprüft. |
| ✅ | `WawiCallPro.App.Tests` | Die umfangreiche Partial-Klasse `AppShellTests` zunächst vollständig unter `Shell/` bündeln. Dort lassen sich die Partial-Dateien bei Bedarf nach Feature weiter ordnen. Separate Tests unter `Automation/`, `Startup/`, `Audio/` und `Plugins/` ablegen. Gemeinsam genutzte Fixtures beim jeweiligen Testbereich halten. Vier quellpfadbezogene Testhelfer auf die neuen Ordner angepasst und bisherige Profil- und Artefaktziele geprüft. Debug Pro/Any CPU erfolgreich. Alle 710 Testfälle weiterhin auffindbar. 273 fensterlose App-Tests bestanden, fünf optionale Audiogerätetests übersprungen. |

## Projekte mit passender bestehender Struktur

| Projekt | Begründung |
| --- | --- |
| `WawiCallPro.Automation.Contracts` | `Contract/` bündelt die IDL. Der einzelne C#-Vertrag ist im Stamm direkt auffindbar. |
| `WawiCallPro.Automation.Tests` | Drei Dateien decken Automation, Dispatch und Typbibliothek ab. |
| `WawiCallPro.Console` | `Diagnostics/` und `Presentation/` trennen Befehle und Ausgabe bereits nachvollziehbar. |
| `WawiCallPro.Core` | Die vorhandenen Fachordner für Audio, Mandanten, Verzeichnis, Kontakte, Rufnummern und Threading sind gut navigierbar. |
| `WawiCallPro.Database.TestWorker` | Der Einstieg `Program.cs` bildet den gesamten Worker. |
| `WawiCallPro.Functions.DummyClock` | Eine Datei enthält die Funktion. |
| `WawiCallPro.Functions.DummyStatus` | Eine Datei enthält die Funktion. |
| `WawiCallPro.Interfaces` | Die Fachverträge liegen bereits in den passenden Themenordnern. |
| `WawiCallPro.Interfaces.Tests` | `ContractTests.cs` ist die einzige C#-Datei. |
| `WawiCallPro.PhoneMenu` | Außerhalb der Hauptsolution. Derzeit enthält das Projekt nur die Projektdatei. |
| `WawiCallPro.Plugins.JtlWawi` | Der einzelne Plugin-Einstieg ist direkt auffindbar. |
| `WawiCallPro.Plugins.Lexware.FinOffice.Tests` | Alle Adaptertests stehen in einer Datei. |
| `WawiCallPro.Plugins.Lexware.Pro.Tests` | Adapter- und Nachladetests sind in zwei Dateien klar erkennbar. |
| `WawiCallPro.Telephony` | Zustandsautomat und Factory-Vertrag bilden eine kompakte Einheit. |

## Prüfung bei der Umsetzung

- Dateipfade in Projektdateien, MSBuild-Targets, Skripten und Test-Fixtures vor dem Verschieben ermitteln. Die Pfade zum eingebundenen `Diagnostics/UiAudit.cs`, zu den Outlook-Quellen, zur IDL und zu den Fixture-Projekten sind konkrete Prüfpunkte, sobald die jeweiligen Bereiche betroffen sind.
- WinForms-Dateien in zusammengehörigen Gruppen verschieben, einschließlich `.Designer.cs`, `.resx` und Partial-Dateien. MSBuild-Metadaten, Ressourcennamen und Designerfähigkeit gezielt prüfen. Sichtbare Prüfungen betroffener Ansichten vorher absprechen.
- Betroffene Projekte und Hosts in Debug mit der gewählten Plattform bauen und die passenden vorhandenen Tests ausführen. Für editionsbezogene Prüfungen standardmäßig Pro verwenden. Bei betroffenen Migrations- oder SQL-Pfaden die erforderlichen Providerprüfungen gemäß Repository-Regeln berücksichtigen. Bei Testverschiebungen die Testentdeckung und die Fixture-Pfade mitprüfen.
- Jede Tabellenzeile nach erfolgreicher Prüfung mit ✅ markieren und die Ordneränderung mit dem Planstand gemeinsam auf `main` committen.
