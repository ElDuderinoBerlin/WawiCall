# Tastenkürzel – Phasenplan

Stand: 01.12.2026

Erledigte und geprüfte Punkte mit `- [x] ✅` markieren. Die Tastenbelegungen in diesem Plan sind Vorschläge.
Die Phasen 1 bis 4 wurden im Hintergrund geprüft. Die sichtbaren Tests folgen gemeinsam in der Abschlussabnahme.

## Phase 1 – Globale Kürzel für Fenster

- [x] ✅ Die vorhandenen Einstellungen für Hauptfenster und Wähldialog erhalten. Eine bestehende Belegung wie `F2` für den Wähldialog bleibt erhalten.
- [x] ✅ Hauptfenster per Minimieren-Schaltfläche oder Kürzel standardmäßig in die Taskleiste minimieren. Der Infobereich lässt sich unter **Einstellungen → Allgemein** wählen.
- [x] ✅ **Anrufzuordnung anzeigen** (`Strg+Umschalt+F2`). Bei einem klingelnden oder laufenden Anruf den zugehörigen Dialog in den Vordergrund holen. Ein weiterer Druck blendet den aktiven Dialog aus. Ohne passenden Anruf bleibt das aktuelle Fenster aktiv.
- [x] ✅ **Gesprächshistorie öffnen** (`Strg+Umschalt+F3`). Das Hauptfenster bei Bedarf wiederherstellen und zur Historie wechseln. Ist sie bereits im Vordergrund, zur vorherigen Ansicht oder zur Startseite zurückkehren.
- [x] ✅ Neue globale Aktionen unter **Einstellungen → Tastenkürzel** einzeln belegbar machen und zunächst deaktiviert lassen. Belegte Kürzel verständlich im Log melden. Offene modale Dialoge haben Vorrang.

## Phase 2 – Telefonie und Notizen

- [x] ✅ **Mikrofon stummschalten oder wieder einschalten** (`Strg+Umschalt+F4`, global und zunächst deaktiviert). Nur im verbundenen Gespräch ausführen und den Zustand im Anrufdialog anzeigen.
- [x] ✅ **Wählen** (`Enter`, Wähldialog). Die gültige Nummer wählen, wenn das Rufnummernfeld den Fokus hat.
- [x] ✅ **Annehmen** (`Alt+A`, Anrufzuordnung). Nur bei einem klingelnden Anruf ausführen.
- [x] ✅ **Gesprächsnotizen öffnen** (`Alt+N`, Anrufzuordnung). Den Notiz-Tab wählen und den Cursor ins Notizfeld setzen.
- [x] ✅ **Halten oder fortsetzen** (`Alt+H`, Anrufzuordnung). Bei einem verbundenen oder gehaltenen Gespräch die jeweils mögliche Aktion ausführen.

## Phase 3 – Gesprächshistorie, Logfenster und Hilfe

- [x] ✅ **Historie durchsuchen** (`Strg+F`, Gesprächshistorie). Die vorhandene Suche öffnen und den Fokus ins Suchfeld setzen.
- [x] ✅ **Gesprächsdetails öffnen** (`Enter`, Gesprächshistorie). Den ausgewählten Eintrag öffnen, wenn die Liste den Fokus hat.
- [x] ✅ **Logfenster ein- und ausblenden** (`Strg+Umschalt+L`, Hauptfenster).
- [x] ✅ **Hilfe-Panel ein- und ausblenden** (`F1`, Hauptfenster). Das Kürzel steht unter **Einstellungen → Tastenkürzel**. Eine globale Belegung mit `F1` hat Vorrang.

## Phase 4 – Weitere Gesprächsaktionen

- [x] ✅ **Ablehnen** (`Alt+B`) und **Auflegen** (`Alt+L`) getrennt belegen. Ablehnen gilt während des Klingelns, Auflegen während eines laufenden Gesprächs.
- [x] ✅ **Rückruf vorbereiten** (`Strg+R`, Historienliste). Die Nummer des ausgewählten Historieneintrags im Wähldialog vorbelegen. Der Anruf startet mit der üblichen Wählaktion.
- [x] ✅ **Aufnahme starten oder stoppen** (`Alt+R`, Anrufzuordnung). Nur im passenden Gesprächszustand und mit den vorhandenen Aufnahmefreigaben ausführen.
- [x] ✅ Konkrete Belegungen für diese Aktionen festlegen und auf Konflikte mit vorhandenen Tasten prüfen. Die Kürzel gelten im jeweiligen Fenster.

Ablehnen, Auflegen und Aufnahme sind bei aktivem Notiz- oder Rufnummernfeld gesperrt.

## Abschlussabnahme – Sichtbare Tests in der normalen App

Nach Abschluss aller vier Phasen gemeinsam im regulären Pro-Debug-Build prüfen, ohne COM.

- [ ] **Globale Kürzel.** Aus einem anderen Programm und bei minimiertem Hauptfenster testen. Gespeicherte Belegungen nach dem Neustart, Doppelbelegungen und deaktivierte Kürzel prüfen.
- [ ] **Telefonie und Notizen.** Gesprächszustände, sichtbare Stummschaltung, Notizfokus und Bedienung bei geöffnetem modalen Dialog prüfen.
- [ ] **Historie, Logfenster und Hilfe.** Fokusübergabe und Verhalten bei leerer Historie, ausgewähltem Eintrag und aktiver Suche prüfen. Das Hilfe-Panel mit `F1` ein- und ausblenden.
- [ ] **Weitere Gesprächsaktionen.** Rufzustände, wiederholte Tastendrücke und Bedienung bei aktivem Eingabefeld prüfen.

## Lokaler Selbsttest

- [x] ✅ Selbsttest im regulären Pro-Debug-Build mit 49 bestandenen Einzelprüfungen ausgeführt.

```powershell
$app = '.\WawiCallPro.App\bin\Debug\net11.0-windows10.0.19041.0\WawiCallPro.App.Pro.exe'
$audit = Start-Process -FilePath $app -ArgumentList '--ui-audit ".\artifacts\hotkey-audit" Hotkeys' -Wait -PassThru
$audit.ExitCode
```

`hotkey-audit.json` enthält den gestarteten Build und je Prüfschritt Sollwert, Istwert und Ergebnis. Exitcode 0 steht für einen bestandenen Lauf, Exitcode 1 für einen fehlgeschlagenen Lauf. Der Selbsttest verwendet ein temporäres Profil, eine lokale Testdatenbank und simulierte Telefonie. Er arbeitet ohne COM-Automation.

Die sichtbare Abschlussabnahme umfasst weiterhin die native Windows-Zustellung der Tastenkürzel und den Vordergrundwechsel zwischen Programmen. Der Selbsttest übergibt die Tastennachrichten innerhalb der App und prüft das Verhalten ihrer Fenster und Steuerelemente.
