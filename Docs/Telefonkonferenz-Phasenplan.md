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

**Gewählter Weg für „Teilnehmer hinzufügen“ ist die lokale Dreierkonferenz.** Eine SIP-Registrierung und ein gemeinsamer `SIPTransport` bedienen zwei getrennte `SIPUserAgent`-Instanzen. Jede Verbindung hat ihre eigene `VoIPMediaSession` mit eigener Codec-Aushandlung, RTP-Zeitachse und eigenem SRTP-Kontext. Medienempfang und -versand sind zwischen den Dialogen unabhängig. `OnAudioFrameReceived` liefert empfangene codierte Frames, `SendAudio` übernimmt codierte Ausgangsframes mit ihrer Dauer in RTP-Zeiteinheiten. `AudioExtrasSource.SendAudioFromStream` eignet sich für Ansagen aus einem Stream. Für die Konferenz werden die Teilnehmerströme in einem laufenden PCM-Mix verarbeitet. [SIPSorcery-Medienanbindung](https://sipsorcery-org.github.io/sipsorcery/articles/voipmediasession.html) · [RTP-Empfang und -Versand](https://sipsorcery-org.github.io/sipsorcery/api/SIPSorcery.Net.RTPSession.html)

## Was heute vorhanden ist

- Pro Arbeitsplatz verwaltet `SipTelephonyService` eine Registrierung und einen Hauptdialog. Über „Teilnehmer hinzufügen“ kommt höchstens ein Rückfragedialog hinzu. Normale Wahlversuche und weitere eingehende Gespräche bleiben während eines aktiven Gesprächs gesperrt. Die bestehende Blindvermittlung übergibt ein Gespräch an ein Ziel. [SIP-Laufzeit](../WawiCallPro.Telephony.Sip/Runtime/SipTelephonyService.cs) · [Desktop-Telefoniedienst](../WawiCallPro.App/Hosting/AppTelephonyService.cs)
- SIPSorcery und CSCore stellen die Medienverbindung, Aufnahme und Wiedergabe bereit. Der vorhandene `ConversationWaveRenderer` verarbeitet zeitlich ausgerichtete Aufnahmesegmente der Sende- und Empfangsseite. Eine lokale Konferenz braucht pro Teilnehmer einen Live-Mix, der dessen eigene Stimme ausspart. [Medienfabrik](../WawiCallPro.Audio/SipMedia/WindowsSipMediaSessionFactory.cs) · [WAV-Renderer](../WawiCallPro.Audio/Processing/ConversationWaveRenderer.cs)
- TLS und SRTP sind bereits pro SIP-Profil konfigurierbar. Beim Prüfen einer Konferenz muss die ausgehandelte Verschlüsselung für jede von WawiCallPro gehaltene Verbindung erfasst werden. Bei einem Anlagenraum ist die Anlage der Medienendpunkt für WawiCallPro. Die übrigen Verbindungen unterliegen der Konfiguration der Anlage und der Teilnehmer. [SIP-Einstellungen](SIP-Einstellungen.md)

## Phase 0 · Easybell und FRITZ!Box prüfen · 1–2 PT

- [x] ✅ Easybell-Anschlusstyp und Einzelgespräch bestätigt. Das Kundenportal zeigt die Verbindung im Modus „Trunk“. Am 09.12.2026 bestätigte der Registrar die TLS-Anmeldung. Ohne SRTP beantwortete der Testhost das SRTP-Angebot mit unverschlüsseltem RTP. Easybell sendete 126 ms nach dem SIP-`200 OK` ein `BYE`. Mit „SRTP erforderlich“ wurden zwei eingehende Einzelgespräche jeweils 25 Sekunden bis zum regulären Auflegen durch den Testhost gehalten. Die Profiloption war in der Testkopie gesetzt.
- [x] ✅ FRITZ!Box-Modell und dokumentierte Kapazität geprüft. Die lokale TR-064-Gerätebeschreibung meldet eine FRITZ!Box 6660 Cable. Der Hersteller nennt bis zu vier VoIP-Verbindungen für die Box und zwei Verbindungen je Gespräch eines LAN-/WAN-IP-Telefons, also bis zu zwei solche Gespräche. Die vorhandenen G1-Messungen belegen einzelne Gespräche über die FRITZ!Box mit PCMA, G.722 und PCMU. [FRITZ!Box-Kanalgrenzen](https://fritz.com/en/apps/knowledge-base/FRITZ-Box-6660-cable/421_Maximum-number-of-calls-over-the-FRITZ-Box) · [G1-Messungen im Neuaufbau-Plan](Neuaufbau-Plan.md)
- [ ] Konkreten Easybell-Tarif und gebuchte Sprachkanäle im Kundenportal feststellen. „Trunk“ bezeichnet den Verbindungsmodus. Die Zahl der Sprachkanäle ist tarifabhängig. [Easybell-Tarifübersicht](https://www.easybell.de/business/sip-trunks/)
- [x] ✅ Dokumentierte Raum-Einwahl bei Easybell geprüft. Easybell beschreibt einen Einwahlraum als eigenen Verbindungstyp sowie als Ressource der Cloud-Telefonanlage. Teilnehmer wählen die Raumrufnummer und geben bei aktivierter PIN die Ziffern ein. [Easybell-Verbindungstyp Konferenz](https://www.easybell.de/hilfe/fragen/fragen-zum-telefonanschluss/antwort/telefonkonferenz-einrichten/) · [Easybell-Cloud-Konferenzraum](https://www.easybell.de/hilfe/cloud-telefonanlage/antwort/konferenzraum-in-der-cloud-telefonanlage-einrichten/)
- [x] ✅ Dokumentierte Anlagensteuerung geprüft. Das Handbuch der FRITZ!Box 6660 Cable beschreibt Rückfrage, Wahl der zweiten Rufnummer und `R 3` zum Zusammenführen am Telefon. Die lokale TR-064-Dienstbeschreibung `X_VoIP` enthält Wählhilfe und Auflegen, aber keine Aktion zum Zusammenführen oder Hinzufügen. Das SIP-Tastenfeld von WawiCallPro sendet DTMF-Ziffern und hat keine Rückfragetaste. Für den direkten Easybell-Trunk ist in den geprüften Herstellerunterlagen keine aus WawiCallPro aufrufbare Aktion zum Erweitern eines laufenden Gesprächs dokumentiert. [AVM-Handbuch zur Dreierkonferenz](https://kabel.vodafone.de/static/media/Fritzbox6660_Handbuch.pdf#page=246) · [FRITZ!-Schnittstellen](https://fritz.com/de-uk/pages/schnittstellen) · [Easybell-Konferenzmodus](https://www.easybell.de/hilfe/fragen/fragen-zum-telefonanschluss/antwort/telefonkonferenz-einrichten/)
- [ ] Raum-Einwahl und PIN-Eingabe per DTMF mit Testanschlüssen prüfen.
- [ ] Dreierkonferenz am angeschlossenen FRITZ!-Telefon praktisch prüfen. Für die Anbindung aus WawiCallPro zunächst einen unterstützten SIP-Steuerweg bestätigen. Bei Easybell einen solchen Steuerweg für den konkreten Tarif und die eingesetzte Anlage beim Anbieter klären. Hinzufügen und Entfernen sowie das Verhalten beim Auflegen des Initiators im jeweiligen Ablauf prüfen.
- [x] ✅ Zwei parallele eingehende Gespräche über dasselbe Easybell-Profil mit TLS und SRTP nachgewiesen (10.12.2026, 17:23–17:24 Uhr). Der Konsolentest nahm zuerst den Festnetzanruf und dann den Mobilfunkanruf über dieselbe Registrierung an. Beide initialen `INVITE`s kamen vom registrierten Easybell-Server und waren vor dem Filter sichtbar. Beide Dialoge nutzten PCMA mit eigenem SRTP-Kontext und waren 15,1 Sekunden gleichzeitig verbunden. Der Test zählte pro Dialog empfangene Audiopakete und eingespeiste Testframes (Ruf 1: 1.584/1.592, Ruf 2: 741/760). Anschließend beendete der Test beide Dialoge.
- [x] ✅ Ein laufender eingehender Festnetzanruf und ein zweiter ausgehender Mobilfunkanruf über dasselbe Easybell-Profil mit TLS und SRTP nachgewiesen (10.12.2026, 19:58–19:59 Uhr). Der Konsolentest nahm den Festnetzanruf an und wählte über dieselbe Registrierung das Handy an. Beide PCMA-/SRTP-Dialoge waren 15,1 Sekunden gleichzeitig verbunden. Der Test zählte 1.275 beziehungsweise 758 empfangene Audiopakete sowie 1.287 beziehungsweise 762 eingespeiste Testframes. Halten, Zusammenführen und Live-Mischung bleiben Teil der Umsetzung.
- [x] ✅ Zwei zeitgleiche Gespräche über das FRITZ!Box-SIP-Profil „Standard“ bestätigt (11.12.2026). WawiCallPro hielt den eingehenden Festnetzanruf und rief das Handy an. Nach dem Zusammenführen waren beide Dialoge bis zum gemeinsamen Auflegen rund zwölf Sekunden gleichzeitig verbunden. Der erste Dialog empfing RTP mit G.722.
- [ ] **Ergebnis festhalten** · Raumeinwahl, Anlagenintegration oder lokaler Dreier-Mix auswählen. Bedienablauf und nachgewiesene Sprachkanäle dokumentieren.

## Phase A · Konferenz auf der Anlage · 1–3 oder 4–8 PT nach Phase 0

- [ ] Raum als Wählziel bereitstellen und mit internen sowie externen Teilnehmern prüfen. Den vorhandenen DTMF-Medienpfad für die PIN verwenden.
- [ ] Bei bestätigter Anlagenfunktion „Teilnehmer hinzufügen“, Einladungen und Rückmeldungen anbinden. Teilnehmerstatus anzeigen, soweit die Anlage ihn liefert. Die geschätzten 4–8 PT umfassen die Raumeinwahl für diese Variante.
- [ ] **Abnahme** · Drei Personen hören und sprechen in derselben Runde. Verlassen des Raums, abgelehnte Einladungen und belegte oder unerreichbare Ziele entsprechen dem in Phase 0 bestätigten Anlagenverhalten.

## Phase 1 · Mehrere SIP-Dialoge im selben Profil · 3–5 PT ✅

- [x] ✅ Hauptgespräch und Rückfrage führen getrennte SIP-Dialoge samt eigener Medienverbindung über dieselbe Registrierung. Der Gesprächsverlauf behält die beiden Gesprächs-IDs.
- [x] ✅ „Teilnehmer hinzufügen“ hält das Hauptgespräch, isoliert dessen lokale Audioein- und -ausgabe und wählt die zweite Rufnummer. „Zum ersten Gespräch“ beendet die Rückfrage. Ablehnung, Zeitüberschreitung und Auflegen der zweiten Gegenstelle führen ebenfalls zur Rückkehr. Endet das Hauptgespräch zuerst, beendet WawiCallPro die Rückfrage.
- [x] ✅ Einzelgespräche und SIP-Registrierung mit der SIP-Laufzeittestsuite geprüft. Die Anrufzuordnung wurde mit dunklem Skin, größerer Schrift und simulierter Skalierung im Hintergrund gerendert.
- [x] ✅ **Isolierte Abnahme** · Zwei lokale SIP-Gegenstellen mit getrennten Call-IDs und dem gleichen lokalen SIP-Transport geprüft. Erfolgreicher Rückruf, Abbruch beim Klingeln und nach Annahme, Besetzt, Zeitüberschreitung sowie Auflegen beider Gegenstellen sind abgedeckt. Der Produktablauf über Easybell oder FRITZ!Box wird in der Praxisabnahme geprüft.

## Phase 2 · Live-Audiomischung für drei Personen · 4–7 PT ✅

- [x] ✅ „Zusammenführen“ hebt das Halten des ersten Dialogs auf und schaltet die verbundenen Gespräche lokal zusammen. Die Konferenz nutzt das Mikrofon und den Lautsprecher des ersten Gesprächs über CSCore. Bei der Rückkehr zum ersten Gespräch übernimmt dessen normaler Audiopfad wieder.
- [x] ✅ Der Lautsprecher erhält beide externen Stimmen. Jede Gegenstelle erhält das Mikrofon und die Stimme der anderen Gegenstelle. Die eigene Stimme ist aus dem jeweiligen Ausgangsmix ausgespart.
- [x] ✅ Vorhandene RTP-Puffer und PCM-Empfangsverarbeitung pro Dialog angebunden. Ein gemeinsamer Takt verarbeitet 20-ms-Blöcke mit 16 kHz. Jeder SIP-Ausgang verwendet seinen ausgehandelten Codec und dessen RTP-Taktrate. [RTP/PCM-Empfang](../WawiCallPro.Audio/SipMedia/SipRtpPcmBridge.cs) · [Konferenzmedien](../WawiCallPro.Audio/SipMedia/WindowsConferenceMedia.cs)
- [x] ✅ Begrenzte PCM-Puffer überbrücken Schwankungen der Ankunftszeiten und verwerfen bei Überlauf alte Samples. Fehlende Samples werden durch Stille ersetzt. Feste Pegelreserve verhindert Übersteuerung beim Addieren. Gerätewechsel, fehlende Eingänge und stummgeschaltetes Mikrofon mit isolierten Geräten und Testsignalen geprüft.
- [x] ✅ **Isolierte Abnahme** · Drei getrennte Testtöne weisen alle sechs Sprechwege und das Ausbleiben des Eigensignals nach. Zwei gleichzeitig verschlüsselte Loopback-Medienverbindungen mit PCMA und G.722 geprüft. Akustische Abnahme mit echten Anschlüssen und Headsets bleibt Phase 4.

## Phase 3 · Bedienung der Dreierkonferenz · 3–5 PT

- [x] ✅ „Teilnehmer hinzufügen“, „Zusammenführen“ und „Konferenz beenden“ stehen im Gespräch zur Verfügung. Jede Gegenstelle hat eine Statuszeile. Der ausgewählte Teilnehmer empfängt die Tonwahl über seinen SIP-Dialog.
- [x] ✅ Jede Gegenstelle kann einzeln getrennt werden. Der verbleibende Dialog läuft mit lokalem Audio weiter. „Konferenz beenden“ und das Trennen des Arbeitsplatzes beenden beide Dialoge.
- [x] ✅ Gesprächszuordnung und Notizen bleiben an ihre Gesprächs-ID gebunden. WawiCallPro schließt die laufende Einzelaufnahme ab, bevor es das erste Gespräch für den Rückruf hält. Das schützt die Aufnahme vor einem Abbruch des WASAPI-Loopbacks beim Anhalten der Wiedergabe. Die Anrufzuordnung zeigt den verbleibenden Dialog im selben Fenster mit dessen eigenen Notizen.
- [x] ✅ **Isolierte Abnahme** · SIP-Loopback prüft gezielte Tonwahl, lokales Trennen und Auflegen durch beide Gegenstellen. Der SRTP-Medientest prüft das weiterlaufende Zweiergespräch. Der UI-Test prüft den Fensterwechsel der Gesprächsbindung und rendert die Statuszeilen bei großer Schrift und 150 % Skalierung.

## Phase 4 · Praxisabnahme und Stabilisierung · 3–5 PT

- [ ] Mit echten Testanschlüssen und unterstützten Headsets prüfen, dass beide Gegenstellen einander und den lokalen Teilnehmer hören.
  - [x] ✅ FRITZ!Box 6660 Cable · Festnetz, Handy und PC hörten einander im Praxislauf am 11.12.2026. „Konferenz beenden“ beendete beide Dialoge. Das gezielte Trennen eines einzelnen Teilnehmers bleibt praktisch zu prüfen.
  - [x] ✅ Nachtest der Einzelaufnahme am 11.12.2026 um 19:22 Uhr · Die automatische WASAPI-Aufnahme wurde nach 24,1 Sekunden abgeschlossen, bevor WawiCallPro den Festnetzanruf hielt und das Handy anwählte. Die MP3 lag anschließend im Aufnahmeordner.
  - [ ] Beim Nachtest wurden Audioaussetzer gemeldet. Das Festnetz wurde zuerst getrennt und der Handydialog blieb weitere 23 Sekunden verbunden. Der Gegenversuch mit getrenntem Handy und fortgesetztem Festnetz bleibt offen.
- [ ] Halten, Einladungsabbruch, Auflegen während des Aufbaus, Auflegen durch die Gegenstelle, längere Gespräche und Audio-Gerätewechsel prüfen.
- [ ] Debug-Log mit lokalen IDs für Konferenz und Dialoge prüfen. Sprachkanalgrenzen und vereinbarte Fehlerfälle mit verständlichen Meldungen abdecken.
- [ ] **Abnahme** · Dreierkonferenz auf dem bestätigten Anschluss testen. Einzelgespräch, normalen Aufnahmeablauf und Vermittlung als Regression prüfen.
  - [x] ✅ FRITZ!Box-Einzelgespräch am 12.12.2026 um 01:43 Uhr · Die automatische WASAPI-Aufnahme lief bis zum Auflegen. Die gespeicherte MP3 wurde vollständig dekodiert und enthielt ein Audiosignal (22,9 Sekunden).
  - [x] ✅ Wiedergabe der FRITZ!Box-Aufnahme von 01:48 Uhr am 12.12.2026 · Im Pro-Debug-Build 0.1.993 erreichte der Regler beim natürlichen Wiedergabeende den rechten Rand. Ein weiterer Klick auf Play startete die Aufnahme von vorn. Fix `29322bc`.

Phase 0 plus Phasen 1–4 ergeben **14–24 PT**.

## Phase 5 · Optional · Lokale Teilnehmerliste und vier bis sechs Personen · 5–10 PT

WawiCallPro unterstützt derzeit eine lokale Dreierkonferenz mit dem Arbeitsplatz und zwei externen Gegenstellen. Vier bis sechs Personen erfordern drei bis fünf gleichzeitige SIP-Gespräche, eine erweiterte Teilnehmerverwaltung und einen Audiomix für jede Gegenstelle.

Die FRITZ!Box 6660 Cable erlaubt laut Hersteller bis zu vier gleichzeitige VoIP-Verbindungen. Ein Gespräch mit einem IP-Telefon am LAN/WAN belegt zwei davon. Für einen vierten Teilnehmer braucht die lokale Konferenz deshalb einen SIP-Anschluss mit mindestens drei gleichzeitigen Gesprächen. Bei einem Konferenzraum führt WawiCallPro ein Gespräch zum Raum. Die Teilnehmenden wählen sich separat ein und der Konferenzdienst übernimmt die Mischung. [FRITZ!Box-Kanalgrenzen](https://fritz.com/en/apps/knowledge-base/FRITZ-Box-6660-cable/421_Maximum-number-of-calls-over-the-FRITZ-Box)

- [ ] Einladen, Entfernen und Status je Dialog ergänzen.
- [ ] Gleichzeitige Zu- und Abgänge sowie Audio- und CPU-Last auf der Zielhardware bei der festgelegten Teilnehmergrenze prüfen.

## Phase 6 · Optional · Konferenzaufnahme und Verlauf · 3–6 PT

- [ ] Den gemeinsamen Mix ab Aufnahmefreigabe aufzeichnen und als Konferenzdatei speichern.
- [ ] Zustimmungsabfrage für manuelle Aufnahmen und automatischen Abschluss beim Verlassen der Konferenz übernehmen. Den Umgang mit Zustimmung bei späterem Beitritt festlegen.
- [ ] Den Konferenzbezug im Verlauf prüfen. Eine dauerhaft gespeicherte Teilnehmerhistorie inklusive Datenbankmigration und Prüfung auf den unterstützten Engines separat schätzen.
