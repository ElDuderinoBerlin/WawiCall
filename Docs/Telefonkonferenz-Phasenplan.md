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

## Was SIP und SIPSorcery für Konferenzen liefern

**SIP standardisiert die Signalisierung für Konferenzen.** Ein Endgerät kann eine Konferenzadresse anrufen. Ein Konferenzserver verwaltet die Teilnehmerdialoge und bindet den Medienmischer an. Welche Konferenzfunktionen eine Telefonanlage anbietet, hängt von ihrer Implementierung und vom Tarif ab. [SIP-Konferenzarchitektur (RFC 4353)](https://www.rfc-editor.org/rfc/rfc4353) · [SIP-Konferenzsteuerung (RFC 4579)](https://www.rfc-editor.org/rfc/rfc4579)

**SIPSorcery liefert die Bausteine für SIP-Dialoge und RTP-Medien.** Die hier eingebundene Bibliothek bietet etwa Halten und Wiederaufnehmen sowie Blind- und Rückfragevermittlung. In der geprüften Bibliotheksversion ist keine fertige Mehrteilnehmerkonferenz mit Teilnehmerverwaltung und Live-Audiomischung als Standardfunktion dokumentiert. Einen vorhandenen Konferenzraum kann WawiCallPro wie ein normales SIP-Ziel anwählen. Für eine lokal gehostete Konferenz muss die Anwendung die einzelnen Dialoge koordinieren und für jede Gegenstelle den passenden Ton mischen. [SIPSorcery SIPUserAgent](../src/sipsorcery/src/SIPSorcery/app/SIPUserAgents/SIPUserAgent.cs) · [SIPSorcery VoIPMediaSession](../src/sipsorcery/src/SIPSorcery/app/Media/VoIPMediaSession.cs)

## Was heute vorhanden ist

- Pro Arbeitsplatz verwaltet `SipTelephonyService` eine Registrierung und einen aktiven `Agent`. Bei einem gleichzeitigen eingehenden Anruf antwortet der Dienst mit „besetzt“. Auch die Desktop-Anwendung sperrt einen zweiten Wählvorgang während eines aktiven Gesprächs. Die bestehende Blindvermittlung übergibt ein Gespräch an ein Ziel. [SIP-Laufzeit](../WawiCallPro.Telephony.Sip/Runtime/SipTelephonyService.cs) · [Desktop-Telefoniedienst](../WawiCallPro.App/Hosting/AppTelephonyService.cs)
- SIPSorcery und CSCore stellen die Medienverbindung, Aufnahme und Wiedergabe bereit. Der vorhandene `ConversationWaveRenderer` verarbeitet zeitlich ausgerichtete Aufnahmesegmente der Sende- und Empfangsseite. Eine lokale Konferenz braucht pro Teilnehmer einen Live-Mix, der dessen eigene Stimme ausspart. [Medienfabrik](../WawiCallPro.Audio/SipMedia/WindowsSipMediaSessionFactory.cs) · [WAV-Renderer](../WawiCallPro.Audio/Processing/ConversationWaveRenderer.cs)
- TLS und SRTP sind bereits pro SIP-Profil konfigurierbar. Beim Prüfen einer Konferenz muss die ausgehandelte Verschlüsselung für jede von WawiCallPro gehaltene Verbindung erfasst werden. Bei einem Anlagenraum ist die Anlage der Medienendpunkt für WawiCallPro. Die übrigen Verbindungen unterliegen der Konfiguration der Anlage und der Teilnehmer. [SIP-Einstellungen](SIP-Einstellungen.md)

## Phase 0 · Easybell und FRITZ!Box prüfen · 1–2 PT

- [ ] Tarif, Anlage und Zahl gleichzeitiger Sprachkanäle feststellen.
- [ ] Raum-Einwahl und PIN-Eingabe per DTMF mit Testanschlüssen prüfen.
- [ ] Überführung eines laufenden Gesprächs sowie Hinzufügen und Entfernen eines Teilnehmers prüfen. Verhalten beim Auflegen des Initiators festhalten.
- [ ] Zwei zeitgleiche Gespräche über dasselbe SIP-Profil mit den eingesetzten Codecs und gegebenenfalls TLS/SRTP nachweisen.
- [ ] **Ergebnis festhalten** · Raumeinwahl, Anlagenintegration oder lokaler Dreier-Mix auswählen. Bedienablauf und nachgewiesene Sprachkanäle dokumentieren.

## Phase A · Konferenz auf der Anlage · 1–3 oder 4–8 PT nach Phase 0

- [ ] Raum als Wählziel bereitstellen und mit internen sowie externen Teilnehmern prüfen. Den vorhandenen DTMF-Medienpfad für die PIN verwenden.
- [ ] Bei bestätigter Anlagenfunktion „Teilnehmer hinzufügen“, Einladungen und Rückmeldungen anbinden. Teilnehmerstatus anzeigen, soweit die Anlage ihn liefert. Die geschätzten 4–8 PT umfassen die Raumeinwahl für diese Variante.
- [ ] **Abnahme** · Drei Personen hören und sprechen in derselben Runde. Verlassen des Raums, abgelehnte Einladungen und belegte oder unerreichbare Ziele entsprechen dem in Phase 0 bestätigten Anlagenverhalten.

## Phase 1 · Mehrere SIP-Dialoge im selben Profil · 3–5 PT

- [ ] Die lokale Konferenz als Sitzung mit zwei identifizierbaren SIP-Dialogen aufbauen. Wählen, Antworten, Halten, Wiederaufnehmen und Auflegen jeweils dem richtigen Dialog zuordnen.
- [ ] Aus dem verbundenen Gespräch einen zweiten Teilnehmer anrufen, während der erste gehalten wird. Bei Ablehnung, Timeout oder Abbruch der Rückfrage zum ersten Gespräch zurückkehren.
- [ ] Einzelgespräche und SIP-Registrierung als Regression prüfen.
- [ ] **Abnahme** · Beide Dialoge funktionieren mit lokalen SIP-Gegenstellen unabhängig. Gleichzeitiges Auflegen, späte Antworten und fehlende Sprachkanäle hinterlassen keine offenen Dialoge.

## Phase 2 · Live-Audiomischung für drei Personen · 4–7 PT

- [ ] Mikrofon und Lautsprecher einmal pro Konferenz über CSCore betreiben. Empfang pro SIP-Dialog unabhängig puffern und dekodieren. Für die Mischung eine gemeinsame Abtastrate und für die Ausgabe den Codec des jeweiligen Dialogs verwenden.
- [ ] Beide externen Stimmen lokal wiedergeben. Jeder externen Gegenstelle das Mikrofon und die Stimme der jeweils anderen Gegenstelle senden.
- [ ] Pegelreserven, Jitter, Drift und Headset-Wechsel prüfen. Bei einem verlorenen Audioeingang können die verbleibenden Teilnehmer weiter sprechen.
- [ ] **Abnahme** · Synthetische Signale weisen alle sechs gerichteten Sprechwege und das Ausbleiben der eigenen Stimme im zurückgesendeten Mix nach. Zwei unterschiedliche Codecs und verschlüsselte SIP-Dialoge sind abgedeckt.

## Phase 3 · Bedienung der Dreierkonferenz · 3–5 PT

- [ ] „Teilnehmer hinzufügen“, „Zusammenführen“ und „Konferenz beenden“ im Gespräch anbieten. Den Verbindungsstatus der Gegenstellen anzeigen und ein eindeutiges DTMF-Ziel auswählbar machen.
- [ ] Einzelnes Auflegen mit Rückkehr zum verbleibenden Gespräch ermöglichen. Die lokal gehostete Konferenz endet mit der Trennung ihres Arbeitsplatzes.
- [ ] Primäre Gesprächszuordnung und Notizen prüfen. Bis Phase 6 eine laufende Einzelaufnahme beim Zusammenführen abschließen.
- [ ] **Abnahme** · Der Ablauf vom ersten Gespräch über Rückfrage und Zusammenführen bis zum Auflegen ist ohne Wechsel zwischen Fenstern bedienbar. Die Oberfläche zeigt den tatsächlichen SIP-Zustand an.

## Phase 4 · Praxisabnahme und Stabilisierung · 3–5 PT

- [ ] Mit echten Testanschlüssen und unterstützten Headsets prüfen, dass beide Gegenstellen einander und den lokalen Teilnehmer hören.
- [ ] Halten, Einladungsabbruch, Auflegen während des Aufbaus, Auflegen durch die Gegenstelle, längere Gespräche und Audio-Gerätewechsel prüfen.
- [ ] Debug-Log mit lokalen IDs für Konferenz und Dialoge prüfen. Sprachkanalgrenzen und vereinbarte Fehlerfälle mit verständlichen Meldungen abdecken.
- [ ] **Abnahme** · Dreierkonferenz auf dem bestätigten Anschluss testen. Einzelgespräch, normalen Aufnahmeablauf und Vermittlung als Regression prüfen.

Phase 0 plus Phasen 1–4 ergeben **14–24 PT**.

## Phase 5 · Optional · Lokale Teilnehmerliste und vier bis sechs Personen · 5–10 PT

- [ ] Einladen, Entfernen und Status je Dialog ergänzen.
- [ ] Gleichzeitige Zu- und Abgänge sowie Audio- und CPU-Last auf der Zielhardware bei der festgelegten Teilnehmergrenze prüfen.

## Phase 6 · Optional · Konferenzaufnahme und Verlauf · 3–6 PT

- [ ] Den gemeinsamen Mix ab Aufnahmefreigabe aufzeichnen und als Konferenzdatei speichern.
- [ ] Zustimmungsabfrage für manuelle Aufnahmen und automatischen Abschluss beim Verlassen der Konferenz übernehmen. Den Umgang mit Zustimmung bei späterem Beitritt festlegen.
- [ ] Den Konferenzbezug im Verlauf prüfen. Eine dauerhaft gespeicherte Teilnehmerhistorie inklusive Datenbankmigration und Prüfung auf den unterstützten Engines separat schätzen.
