# Nummerndialog und DTMF

Im Ribbon öffnet **Anrufen** das Wählfenster im Reiter **Suche**. Dort lassen sich
Telefonnummern und Namen der Kunden, Lieferanten und Kontakte im gewählten Mandanten
suchen. **Nummer übernehmen** wechselt zum Reiter **Wählen**. Dort können auch eine
Rufnummer oder SIP-Adresse direkt eingegeben werden.

Der Reiter **Wählen** bleibt beim Rufaufbau offen. **Tonwahl an/aus** ist oberhalb der
Reiter erreichbar. Die Zifferntasten bearbeiten vor dem Anruf weiterhin die Rufnummer. Sobald das
Gespräch verbunden ist, werden sie bei eingeschalteter Tonwahl in Eingabereihenfolge als
RTP-`telephone-event` über SIPSorcery gesendet. Beim Halten oder Gesprächsende
verfallen noch nicht gesendete Tasten. Die Gesprächsansicht bietet ebenfalls **Tonwahl**.
DTMF-Zeichen erscheinen nicht im App-Log.

## Projekte aus der alten Solution

| Projekt | Herkunft | Einsatz |
| --- | --- | --- |
| `DtmfDetection` | `3rd/DtmfDetection-master/DtmfDetection` | Frequenzpaare für die lokale Tonerzeugung im Produkt und Goertzel-Erkennung in den Analysewerkzeugen |
| `DtmfDetection.CSCore` | `3rd/DtmfDetection-master/DtmfDetection.CSCore` | Analyse von PCM-Dateien und Windows-Aufnahmequellen in den App-Tests und im separaten Werkzeug |
| `DtmfDetector` | `3rd/DtmfDetection-master2/DtmfDetector` | Separates Konsolentool für WAV, Mikrofon und Loopback |

Die Projekte liegen unter `ThirdParty/DtmfDetection` und bauen mit .NET 11.
`WawiCallPro.Audio` verwendet die Frequenzpaare von `DtmfDetection.DtmfTone` und erzeugt
das lokale Audiosignal mit CSCore. Der SIP-Pfad verarbeitet eingehende RTP-Ereignisse in
SIPSorcery über `OnDtmfTone` und behandelt SIP INFO separat.

App und Konsole beziehen über `WawiCallPro.Audio` die Kernbibliothek. Das Pro-Debug-Testpaket
enthielt `DtmfDetection.dll` und `DtmfDetection-LICENSE.txt`. Die CSCore-Analysebibliothek und
das Konsolentool werden separat gebaut. Der Lizenztext im Paket stimmt bytegenau mit der
beiliegenden [LGPL-3.0-Lizenzdatei](../ThirdParty/DtmfDetection/LICENSE) überein.
Die ursprüngliche Bibliothek stammt aus [bert2/DtmfDetection](https://github.com/bert2/DtmfDetection).

## Befunde und Korrekturen

| Befund | Korrektur |
| --- | --- |
| Leeres Live-Signal führte zur Dauerschleife. `Thread.Abort` funktioniert unter .NET 11 nicht. | Die Analyse wartet auf Audio oder Abbruch. Stoppen beendet den Worker und gibt seine Ressourcen frei. |
| Zwei Puffer hielten gleichzeitig Capture-Daten. Ereignishandler und Worker überlebten den Neustart. | Pro Start gibt es einen Capture-Puffer und einen Worker. Stoppen entfernt die Ereignishandler. |
| WAV-Zeitwerte kamen aus einer konstanten Position. Kurze Lesevorgänge konnten das Ende zu früh markieren. | Positionsberechnung aus gelesenen Frames, vollständige Blöcke und Abschluss eines Tons am Dateiende. |
| Der Mono-Adapter meldete keine sinnvolle Position und konnte bei einem unvollständigen Frame über das gültige Ende lesen. | Kanalbezogene Seek-Werte, vollständige Frames und korrektes Float-Format. |
| Die Erkennung wertete gerundete Frequenzbins und ein inkonsistentes Sonderfrequenzpaar aus. | Goertzel mit den exakten Frequenzen der 16 Standardtasten. |
| Das Konsolentool versprach Mikrofonaufnahme, führte sie aber nicht aus. | Explizite Quellenwahl und geordnetes Beenden mit Strg+C. |

```powershell
dotnet run --project ThirdParty/DtmfDetection/DtmfDetector -- --file beispiel.wav
dotnet run --project ThirdParty/DtmfDetection/DtmfDetector -- --mic
dotnet run --project ThirdParty/DtmfDetection/DtmfDetector -- --render
```
