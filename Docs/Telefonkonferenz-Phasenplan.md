# Telefonkonferenzen in WawiCallPro

Stand 10. Dezember 2026. Aufwandsschätzung in Personentagen (PT) für Entwicklung, automatisierte Tests und die beschriebene Praxisabnahme. Wartezeit beim Anbieter, Lizenzkosten und Betrieb zusätzlicher Infrastruktur sind separat zu kalkulieren.

## Machbarkeit und Aufwand

Eine Telefonkonferenz ist möglich. Der kürzeste Weg ist ein **Konferenzraum des Telefonieanbieters oder der Telefonanlage**. Wenn dessen Nummer schon erreichbar ist, lässt sich die Einwahl mit der vorhandenen Wählfunktion und DTMF für die PIN ausprobieren. Die Anlage nimmt die weiteren Teilnehmer an und mischt den Ton. Für **„Teilnehmer hinzufügen“ mitten im Gespräch** braucht WawiCallPro eine passende Anlagenfunktion oder zwei parallele SIP-Dialoge und einen eigenen Live-Mischer.

| Ziel | Aufwand | Voraussetzung |
| --- | ---: | --- |
| Konferenzraum als Wählziel bereitstellen und die Nutzung erproben | **2–5 PT** | Ein erreichbarer Raum mit Einwahlnummer oder SIP-Adresse ist verfügbar. Die Teilnehmer wählen sich selbst ein. |
| Laufendes Gespräch über die Anlage in eine Konferenz überführen und weitere Personen einladen | **5–10 PT** | Anbieter oder Anlage stellen für das verwendete Profil eine geeignete steuerbare Funktion bereit. |
| Dreierkonferenz direkt in WawiCallPro, lokal plus zwei externe Teilnehmer | **14–24 PT** | Das SIP-Konto erlaubt zwei gleichzeitige Gespräche. Der Arbeitsplatz übernimmt die Audiomischung. |
| Lokale Konferenz mit insgesamt vier bis sechs Personen und Teilnehmerliste | **weitere 5–10 PT** | Aufbauend auf der Dreierkonferenz. Die zusätzlichen SIP-Kanäle stehen zur Verfügung. |
| Gemeinsame Aufnahme und Verlauf für die lokale Konferenz | **weitere 3–6 PT** | Aufbauend auf der Dreierkonferenz. Eine gemeinsame Audiodatei genügt. Einzelspuren sind separat zu schätzen. |

Für regelmäßige Konferenzen mit vier oder mehr Personen ist der Raum auf der Telefonanlage der sinnvollste erste Schritt. Für eine spontane Dreierkonferenz aus einem laufenden Kundengespräch bestimmt Phase 0, welcher Weg mit dem konkreten Easybell-Tarif oder der eingesetzten FRITZ!Box möglich ist. Die Schätzungen für die ersten beiden Zeilen enthalten Phase 0. Die Funktionsumfänge sind Alternativen.

## Was heute vorhanden ist

- Pro Arbeitsplatz verwaltet `SipTelephonyService` eine Registrierung und einen aktiven `Agent`. Bei einem gleichzeitigen eingehenden Anruf antwortet der Dienst mit „besetzt“. Auch die Desktop-Anwendung sperrt einen zweiten Wählvorgang während eines aktiven Gesprächs. Die bestehende Blindvermittlung übergibt ein Gespräch an ein Ziel. [SIP-Laufzeit](../WawiCallPro.Telephony.Sip/Runtime/SipTelephonyService.cs) · [Desktop-Telefoniedienst](../WawiCallPro.App/Hosting/AppTelephonyService.cs)
- SIPSorcery und CSCore stellen die Medienverbindung, Aufnahme und Wiedergabe bereit. Der vorhandene `ConversationWaveRenderer` verarbeitet zeitlich ausgerichtete Aufnahmesegmente der Sende- und Empfangsseite. Eine lokale Konferenz braucht pro Teilnehmer einen Live-Mix, der dessen eigene Stimme ausspart. [Medienfabrik](../WawiCallPro.Audio/SipMedia/WindowsSipMediaSessionFactory.cs) · [WAV-Renderer](../WawiCallPro.Audio/Processing/ConversationWaveRenderer.cs)
- TLS und SRTP sind bereits pro SIP-Profil konfigurierbar. Beim Prüfen einer Konferenz muss die ausgehandelte Verschlüsselung für jede von WawiCallPro gehaltene Verbindung erfasst werden. Bei einem Anlagenraum ist die Anlage der Medienendpunkt für WawiCallPro. Die übrigen Verbindungen unterliegen der Konfiguration der Anlage und der Teilnehmer. [SIP-Einstellungen](SIP-Einstellungen.md)

## Phase 0 · Easybell und FRITZ!Box prüfen · 1–2 PT

- Tarif, Anlage und Zahl gleichzeitiger Sprachkanäle feststellen. Mit Testanschlüssen Raum-Einwahl, PIN per DTMF, die Überführung eines laufenden Gesprächs sowie Hinzufügen und Entfernen eines Teilnehmers prüfen. Welche Funktionen WawiCallPro steuern kann, hängt vom konkreten Anschluss und der Anlage ab.
- Zwei zeitgleiche Gespräche über dasselbe SIP-Profil mit den eingesetzten Codecs und gegebenenfalls TLS/SRTP nachweisen. Auch prüfen, was beim Auflegen des Initiators passiert.
- **Ergebnis** ist eine Entscheidung für Raumeinwahl, Anlagenintegration oder lokalen Dreier-Mix. Für jede unterstützte Konstellation stehen Bedienablauf und nachgewiesene Sprachkanäle fest.

## Phase A · Konferenz auf der Anlage · 1–3 oder 4–8 PT nach Phase 0

- **Raumeinwahl** · Raum als Wählziel bereitstellen und mit internen sowie externen Teilnehmern prüfen. PIN und DTMF nutzen den vorhandenen Medienpfad. Teilnehmerstatus in der App anzeigen, soweit die Anlage ihn liefert.
- **Integration aus dem Gespräch** · Bei bestätigter Anlagenfunktion die Aktion „Teilnehmer hinzufügen“, Einladungen und Rückmeldungen anbinden. Bei abgelehnter Einladung oder nicht erreichbarem Ziel bleibt das laufende Gespräch bedienbar. Die geschätzten 4–8 PT umfassen die Raumeinwahl für diese Variante.
- **Abnahme** · Drei Personen hören und sprechen in derselben Runde. Das Verlassen des Raums und der Umgang mit einem belegten oder unerreichbaren Ziel entsprechen dem in Phase 0 bestätigten Anlagenverhalten.

## Phase 1 · Mehrere SIP-Dialoge im selben Profil · 3–5 PT

- Für den lokalen Weg eine Konferenz als Sitzung mit zwei separat identifizierbaren SIP-Dialogen aufbauen. Aussenden, Antworten, Halten, Wiederaufnehmen und Auflegen jeweils dem richtigen Teilnehmer zuordnen. Bestehende Einzelgespräche und SIP-Registrierung als Regression prüfen.
- Aus dem verbundenen Gespräch einen zweiten Teilnehmer anrufen. Während der Rückfrage bleibt der erste Teilnehmer gehalten. Ablehnung, Timeout oder Abbruch der Rückfrage führen zurück zum ersten Gespräch.
- **Abnahme** · Beide Dialoge funktionieren mit lokalen SIP-Gegenstellen unabhängig. Gleichzeitiges Auflegen, späte Antworten und fehlende Sprachkanäle hinterlassen keine offenen Dialoge.

## Phase 2 · Live-Audiomischung für drei Personen · 4–7 PT

- Mikrofon und Lautsprecher einmal pro Konferenz über CSCore betreiben. Pro SIP-Dialog eingehendes Audio unabhängig puffern und dekodieren. Für den Mix auf eine gemeinsame Abtastrate bringen und anschließend passend zum Codec jedes Dialogs kodieren.
- Lokal erklingen beide externen Stimmen. Jede externe Gegenstelle erhält das Mikrofon und die Stimme der jeweils anderen Gegenstelle. Im RTP-Sendeweg bricht der Beitrag eines verlorenen Audioeingangs weg, während die verbleibenden Teilnehmer weiter sprechen können. Pegelreserven, Jitter, Drift und Headset-Wechsel prüfen.
- **Abnahme** · Synthetische Signale weisen alle sechs gerichteten Sprechwege und das Ausbleiben der eigenen Stimme im zurückgesendeten Mix nach. Zwei unterschiedliche Codecs und verschlüsselte SIP-Dialoge sind abgedeckt.

## Phase 3 · Bedienung der Dreierkonferenz · 3–5 PT

- „Teilnehmer hinzufügen“, „Zusammenführen“ und „Konferenz beenden“ im Gespräch anbieten. Verbindungsstatus der beiden Gegenstellen anzeigen. Einzeln auflegen und auf das verbleibende Gespräch zurückfallen können. DTMF hat ein eindeutig ausgewähltes Ziel.
- Für die erste Version bleibt der Konferenzbezug der primären Gesprächszuordnung erhalten. Die Konferenz läuft auf dem Arbeitsplatz und endet mit dessen Trennung. Gesprächszuordnung, Notizen und gewöhnliches Auflegen separat prüfen. Bis Phase 6 wird eine laufende Einzelaufnahme beim Zusammenführen abgeschlossen.
- **Abnahme** · Der Ablauf vom ersten Gespräch über Rückfrage und Zusammenführen bis zum Auflegen ist ohne Wechsel zwischen Fenstern bedienbar. Die Oberfläche zeigt den tatsächlichen SIP-Zustand an.

## Phase 4 · Praxisabnahme und Stabilisierung · 3–5 PT

- Mit echten Testanschlüssen den ausgewählten Anbieter und unterstützte Headsets prüfen. Beide Gegenstellen hören einander und den lokalen Teilnehmer. Tests umfassen Halten, Abbruch der Einladung, Auflegen während des Aufbaus, Auflegen durch die Gegenstelle sowie längere Gespräche und Audio-Gerätewechsel.
- Debug-Log mit lokalen IDs für Konferenz und Dialoge prüfen. Sprachkanalgrenzen und die vereinbarten Fehlerfälle mit verständlichen Meldungen abdecken.
- **Abnahme** · Dreierkonferenz auf dem bestätigten Anschluss bestanden. Einzelgespräch, normaler Aufnahmeablauf und Vermittlung bestehen die Regression. Phase 0 plus Phasen 1–4 ergeben **14–24 PT**.

## Optionale Ausbauphasen

- **Phase 5 · Lokale Teilnehmerliste und vier bis sechs Personen · 5–10 PT.** Einladen, Entfernen und Status je Dialog ergänzen. Gleichzeitige Zu- und Abgänge sowie Audio- und CPU-Last auf der Zielhardware mit der festgelegten Teilnehmergrenze prüfen.
- **Phase 6 · Konferenzaufnahme und Verlauf · 3–6 PT.** Den gemeinsamen Mix ab Freigabe der Aufnahme aufzeichnen und als eine Konferenzdatei speichern. Die bestehende Zustimmungsabfrage für manuelle Aufnahmen und den automatischen Abschluss beim Verlassen der Konferenz übernehmen. Bei späterem Teilnehmerbeitritt den Umgang mit der Zustimmung festlegen. Für eine dauerhaft gespeicherte Teilnehmerhistorie mit Datenbankmigration und engineübergreifender Abnahme ist eine Zusatzschätzung erforderlich.
