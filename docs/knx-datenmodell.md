# Zentrales KNX-Datenmodell für SHES

**Status** Entwurf für Phase 2 · Stand 21.12.2026

## 1. Leitentscheidung

SHES führt pro Projekt ein gemeinsames Verzeichnis von Geräten, Orten und Funktionen. Die ETS liefert die KNX-Konfiguration. Der Integrator ergänzt die fachliche Bedeutung, die Montage und die Exportvorgaben. Jede Ansicht greift über stabile IDs auf dieselben Objekte zu.

Die zentrale Frage lautet „Welcher Ausgang schaltet diese Leuchte und wie erreiche ich sie auf dem Bus?“ Die Antwort braucht zwei voneinander unabhängige Verbindungen. Die Raumfunktion verweist auf den physischen Ausgang und auf ihre KNX-Signale. Eine gemessene Temperatur braucht beispielsweise keinen Schaltkontakt. Ein Reserveausgang hat noch keine Funktion.

### Durchgängiges Beispiel

Ein Taster und ein Schaltaktor bedienen die Deckenleuchte im Wohnzimmer. Derselbe Aktor versorgt auch die Küche.

| Sicht | Daten im Beispiel |
|---|---|
| Montage | Technikraum → UV01 → Schiene 3 → ab TE 7, Breite 8 TE → Gerät A12 |
| KNX | A12 → Teilnehmer 1.1.23 → Applikationskanal A → Objekte 10 und 11 |
| Ausgang | A12 → physischer Ausgang A → Deckenleuchte Wohnzimmer |
| Bedienung | Taster 1.1.5, Objekt 3 sendet auf 1/1/1. Aktorobjekt 10 empfängt auf 1/1/1 und zusätzlich auf 0/0/1 für Zentral-Aus. |
| Rückmeldung | Aktorobjekt 11 sendet auf 1/1/2. Der Taster kann die Adresse für seine LED nutzen. |
| Funktion | Wohnzimmer → Deckenlicht → Schaltbefehl 1/1/1 und Schaltstatus 1/1/2, beide DPT 1.001 |
| openHAB | Ein Switch-Item mit stabiler Kennung `EG_Wohnen_Licht_Decke` und einem verknüpften KNX-Channel |
| Weiterer Ausgang | Ausgang B desselben A12 → Küchenlicht mit eigenen Gruppenadressen und eigenem Item |

Die Zentraladresse bleibt am Kommunikationsobjekt erhalten. Sie wird nicht automatisch zum Einzelbefehl oder zur Rückmeldung der Leuchte. Aus der KNX-Verknüpfung allein lässt sich auch keine reale Verdrahtung ableiten.

## 2. Beziehungen

Das Diagramm zeigt den Kern. Jede Verbindung mit einer eigenen fachlichen Bedeutung bekommt eine Zuordnungstabelle. Die Pfeile sind über die angegebenen Kardinalitäten lesbar.

```mermaid
erDiagram
    Project ||--o{ ProjectItem : umfasst
    Project ||--o{ KnxInstallation : hat
    ProjectItem ||--o| Device : Spezialisierung
    ProjectItem ||--o| Cabinet : Spezialisierung
    Cabinet ||--o{ Rail : enthaelt
    Rail ||--o{ Placement : belegt
    Device ||--o| Placement : Montage
    Device ||--o{ DevicePort : Anschluesse
    Device ||--o{ KnxParticipant : Teilnehmer
    KnxInstallation ||--o{ KnxParticipant : umfasst
    KnxInstallation ||--o{ KnxGroupAddress : definiert
    KnxParticipant ||--o{ KnxComObject : besitzt
    KnxComObject ||--o{ KnxAssociation : verknuepft
    KnxGroupAddress ||--o{ KnxAssociation : verknuepft
    Project ||--o{ BuildingFunction : verwaltet
    BuildingFunction ||--o{ FunctionSignal : benoetigt
    FunctionSignal ||--o{ KnxSignalBinding : nutzt
    KnxGroupAddress ||--o{ KnxSignalBinding : transportiert
    DevicePort ||--o{ FunctionPort : beteiligt
    BuildingFunction ||--o{ FunctionPort : realisiert
    BuildingFunction ||--o{ OpenHabMapping : exportiert
```

## 3. Entitäten und Regeln

Alle dauerhaft referenzierten Entitäten erhalten die vorhandene `EntityBase.Id` als lokale GUID. Für reine Zuordnungen genügt ein zusammengesetzter Schlüssel. Jede Zuordnung bleibt im selben Projekt, KNX-Objekt und Gruppenadresse zusätzlich in derselben Installation. Diese Grenzen über zusammengesetzte Fremdschlüssel absichern, wo nötig mit alternativen Schlüsseln wie `(ProjectId, Id)`. Für SQLite Löschregeln explizit setzen.

### Projekt und Orte

- `Project` bleibt die Kunden- und Datengrenze. Ein Projekt kann mehrere KNX-Installationen enthalten. Standardmäßig gibt es beim ersten ETS-Import eine.
- `ProjectItem` bleibt Basis des Ortsbaums. `ProjectId` künftig an der Basis führen, damit auch Geräte ohne Raumzuordnung abrufbar sind. `ParentId` ist optional. Zyklen und projektfremde Eltern verhindern.
- `Device` ist eine konkrete Geräteinstanz. Hersteller und Bestellnummer beschreiben das Produkt, das Betriebsmittelkennzeichen die Projektinstanz. Mehrere identische Aktoren bleiben unterscheidbar. Ein Produktkatalog kann später über `ProductId` ergänzt werden.
- Der ETS-Ort wird als Quellzuordnung erhalten. Die manuell bestätigte Montage bestimmt den tatsächlichen Einbauort. Weichen beide ab, zeigt SHES die Differenz. Der Projektbaum darf beim Verschieben oder Löschen eines Raums keine Gerätedokumentation über eine Löschkaskade verlieren.

### KNX und ETS

| Entität | Wesentliche Felder und Regeln |
|---|---|
| `KnxInstallation` | `ProjectId`, Name, Adressdarstellung, externe Installationsreferenz. Grenze für Adressvergleiche. |
| `KnxArea`, `KnxLine` | Bereich je Installation und Linie je Bereich, jeweils Nummer und Name. Medium an der Linie. Segmente bei Bedarf gesondert erhalten. |
| `KnxParticipant` | `InstallationId`, `DeviceId`, optionale `LineId`, Teilnehmernummer, Produkt- und Applikationsreferenz. Physikalische Adresse aus Bereich, Linie und Nummer ableiten. Unadressierte Geräte zulassen. |
| `KnxChannel` | Optionaler logischer Kanal der Geräteapplikation mit Quellreferenz und Bezeichnung. Keine feste Zuordnung zu einem Relais voraussetzen. |
| `KnxComObject` | Instanz am Teilnehmer, optionale Kanalzuordnung, Objektnummer, Name, Funktionstext, Bitlänge, Flags für Kommunikation, Lesen, Schreiben, Übertragen, Aktualisieren und Initiallesen. Unbekannte Werte bleiben offen. |
| `KnxGroupRange` | Rekursiver Gruppenbereich mit Name, Elternbereich, Reihenfolge und optionalen Bereichsgrenzen. |
| `KnxGroupAddress` | `InstallationId`, optionaler Gruppenbereich, numerischer 16-Bit-Wert als SQLite-Integer, Name, Beschreibung. Eindeutig je Installation und Wert. 0 als reserviert melden. |
| `KnxAssociation` | Paar aus Objekt und Gruppenadresse, Reihenfolge und Kennzeichnung der sendenden Adresse. Ein Paar nur einmal, pro Objekt höchstens eine bestätigte Sendeadresse. Objektflags und Sendeadresse getrennt interpretieren. |
| `KnxDpt` | Haupttyp und optionaler Untertyp, z. B. 1 bzw. 1.001. Quellangaben an Objekt und Adresse getrennt erhalten, mehrere Kandidaten über Zuordnungen ermöglichen. Unbekannte Originalwerte im Importbericht erhalten. |

**Adressdarstellung.** Für eine dreistufige Adresse gilt `(Hauptgruppe << 11) | (Mittelgruppe << 8) | Untergruppe`. Damit bezeichnen `1/1/1`, `1/257` und `2305` denselben Wert. Die Darstellung gehört zur Installation. Auch freie Gruppenstrukturen bestehender Projekte müssen importierbar bleiben. Die numerische Adresse ist veränderlich und damit ungeeignet als dauerhafte Identität.

**Datenpunkttypen.** Ist nur die Bitlänge bekannt, bleibt die Bedeutung offen. Zwei 1-Bit-Objekte können Schalten und Auf/Ab bedeuten. SHES prüft Länge, DPT und Rolle auf Vereinbarkeit. Widersprüche zwischen ETS-Angaben werden angezeigt. Eine manuelle Exportentscheidung überschreibt keine ETS-Rohdaten.

### Funktionen und Signale

| Entität | Zweck |
|---|---|
| `BuildingFunction` | Fachliche Einheit mit `ProjectId`, Name, Typ, optionalem Hauptort und Freigabestatus. Weitere Räume oder Zonen über `FunctionLocation`. Auch Zentralfunktionen ohne Raum sind zulässig. |
| `FunctionSignal` | Eine Rolle an der Funktion, z. B. `SwitchCommand`, `SwitchState`, `BrightnessCommand`, `BrightnessState`, `RelativeDim` oder `Temperature`. Rolle und Instanzschlüssel je Funktion eindeutig. |
| `KnxSignalBinding` | Signal, Gruppenadresse, Verwendung als Befehlsziel oder Empfangsadresse, optionales belegendes Kommunikationsobjekt, DPT-Entscheidung und Lesefreigabe. Bei explizitem Objekt muss die entsprechende Assoziation existieren. |
| `FunctionPort` | Verknüpft Funktion und Geräteanschluss samt Rolle wie Ausgang, Eingang oder Sensor. Mehrere Funktionen pro Anschluss und mehrere Anschlüsse pro Funktion sind möglich. |

Für einen einfachen Schaltbefehl ist genau ein freigegebenes Ziel erforderlich. Status darf fehlen. Eine Funktion kann mehrere Empfangsadressen haben. Wenn Befehl und Status dieselbe Adresse verwenden, bleiben beide Rollen getrennt. Für Szenen lässt sich später ein Parameter wie die Szenennummer ergänzen.

Die Erkennung liefert Vorschläge mit Begründung, etwa „gleicher Applikationskanal, kompatible DPTs, passende Objekttexte“. Der Integrator bestätigt, korrigiert oder verwirft sie. Ähnliche Namen oder benachbarte Adressen reichen allein nicht aus. Bestätigte Zuordnungen bleiben bei einer erneuten Erkennung erhalten.

## 4. Nutzung durch openHAB und Schrankplanung

### openHAB

Ein späterer Generator liest einen freigegebenen Projektstand über eine eigene Abfrage. Er erhält Funktion, Ort, Signalrollen, konkrete DPTs und Gruppenadressen. Die Zuordnung zu Bridge, Thing, Channel und Item liegt im Exportprofil. Weder der ETS-Importer noch der Gerätekatalog erzeugen openHAB-Text.

- `OpenHabProfile` speichert Zielversion, Bridge-Referenz und Namensregeln pro Projekt. Zugangsdaten gehören nicht ins Datenmodell.
- `OpenHabMapping` speichert pro Profil, Funktion und Ausgabezweck stabile Item- und Channel-Kennungen. Labels können sich ändern. Kennungen werden nur auf ausdrückliche Umbenennung neu vergeben. Eindeutigkeit im jeweiligen Zielbereich prüfen.
- Aus dem Beispiel entsteht für das Binding ein Switch mit Befehlsadresse `1/1/1` und Statusadresse `1/1/2`. Eine Startabfrage wird nur bei belegter Lesbarkeit und Freigabe aktiviert. Die sendende Adresse eines ETS-Objekts bestimmt für sich allein kein openHAB-Befehlsziel.
- Fehlt ein Pflichtsignal, ist ein Ziel mehrdeutig oder der DPT ungeklärt, wird die betroffene Ausgabe mit Ursache zurückgestellt. Andere Funktionen bleiben exportierbar. Der Exportbericht zeigt ausgelassene Einträge und Änderungen gegenüber dem letzten Stand.

### Schaltschrank

- `DevicePort` ist ein realer Anschluss oder Ausgang mit geräteweit stabilem Schlüssel, Bezeichnung und Typ. Eventuelle Klemmenbezeichnungen separat führen. Der physische Ausgang kann über `PortChannel` mehreren logischen Applikationskanälen entsprechen.
- `Cabinet → Rail → Placement` beschreibt die Montage. Für den ersten Editor gilt eine aktive Platzierung pro Gerät. Schienenkapazität, Startposition und Breite in ganzzahligen Teilrastern führen, z. B. 100 Einheiten pro TE. Unbekannte Breiten nicht runden oder als 0 einplanen. Überschneidungen und Überstand vor dem Speichern prüfen.
- `Circuit`, `Terminal` und `Connection` ergänzen später Stromkreis, Klemme und physische Verbindungen. Ein KNX-Befehl ist kein Nachweis für eine Leitungsverbindung. Einbau, Stromkreis und Verdrahtung bleiben bei einer Änderung der Gruppenadresse erhalten.
- Netzwerkschränke können Geräte und Anschlüsse wiederverwenden. Höheneinheiten und Patchverbindungen erhalten eigene Regeln. In Phase 2 wird dafür kein Editor gebaut.

## 5. Wiederholbarer Import ohne Verlust manueller Arbeit

### Herkunft und Zuständigkeit

| Daten | Verantwortlich | Verhalten beim Folgeimport |
|---|---|---|
| Topologie, Objektflags, KNX-Adressen, ETS-Texte | ETS | Änderungen als Differenz anbieten und nach Freigabe übernehmen |
| Funktionsvorschläge | SHES | Neu berechnen, bestätigte oder verworfene Entscheidungen respektieren |
| Anzeigename, Verwendungsort, Betriebsmittelkennzeichen, Montage, Verdrahtung | Integrator | Beibehalten, Abweichungen zur Quelle anzeigen |
| Exportkennungen und manuelle Signalbindungen | Integrator / Exportprofil | Beibehalten und gegen geänderte ETS-Daten validieren |

Für bearbeitbare ETS-Namen getrennte Werte wie `SourceName` und `DisplayNameOverride` verwenden. Der wirksame Name ist der manuelle Wert oder ersatzweise der Quellname. Eine manuelle Abweichung kann gezielt zurückgenommen werden.

### Ablauf

1. **Einlesen.** Archiv in einen frischen, isolierten Importstand lesen. Keine Datenbankänderungen beim Parsen. Keine Passwörter oder Schlüssel in Berichten oder Logs speichern.
2. **Identifizieren.** `ImportSource` bindet eine vom Benutzer bestätigte ETS-Quelle an ein SHES-Projekt. `ImportRun` dokumentiert Schema, Zeitpunkt, Dateiprüfsumme, ausgewählte Bereiche und Ergebnis. Die Prüfsumme erkennt identische Dateien, keine fachliche Identität.
3. **Zuordnen.** Pro Quelltyp eine eindeutige Referenz aus Quelle, Installation, Objekttyp, nötigem Elternkontext und externer ID pflegen. Lokale GUIDs bleiben erhalten. Bei neu erzeugten oder wiederverwendeten ETS-IDs nur Kandidaten anbieten. Weder Projektname noch physikalische Adresse oder Produktnummer allein entscheiden über eine Übernahme.
4. **Vergleichen.** Letzten akzeptierten Quellstand, neuen Import und lokale Entscheidungen vergleichen. Vorschau mit `neu`, `geändert`, `unverändert`, `fehlt`, `Konflikt`. Ein ausgelassener oder fehlerhaft gelesener Teilbereich darf keine Löschung auslösen.
5. **Übernehmen.** Nach Freigabe Änderungen und Referenzen in einer SQLite-Transaktion schreiben. Bei Fehler vollständig zurückrollen. Vor dem Schreiben prüfen, ob der Vorschau noch derselbe Projektstand zugrunde liegt. Fehlende Objekte zunächst als inaktiv markieren und betroffene Bindungen zur Prüfung vorlegen.
6. **Prüfen.** Importbericht mit Anzahl pro Typ, ungelösten Referenzen und betroffenen Funktionen ausgeben. Ein abgebrochener Import ändert weder aktive Daten noch den letzten akzeptierten Quellstand.

**Beispiel für einen Folgeimport.** ETS ändert bei gleicher bestätigter Quellidentität die Statusadresse von `1/1/2` auf `1/1/12`. Die lokale Gruppenadress-ID bleibt bestehen. Der Exportvergleich zeigt genau die geänderte Empfangsadresse. Item-Name, A12, Ausgang A und Montage bleiben gleich. Bei einem Geräteaustausch unter gleicher physikalischer Adresse muss der Integrator die Übernahme der Anschlussbelegung prüfen.

## 6. Übergang vom aktuellen Code

1. In `KnxHelden.SHES.Models` die neuen Typen ergänzen. `Project`, `Device`, `Cabinet` und die vorhandenen Gerätetypen bleiben erhalten. `Channels` und `ChannelNames` liefern allenfalls Vorschläge für Ports. Ein Kanalzähler ersetzt keine bestätigte Belegung.
2. In `KnxHelden.SHES.Data` additive EF-Migrationen erstellen. Projektbezug über die vorhandenen Gebäude und Elternketten ermitteln. Bei verwaisten Elementen oder Zyklen die Migration mit Diagnose stoppen, bevor ein Pflichtfeld erzwungen wird. Beim Verschieben von `Building.ProjectId` zu `ProjectItem` zuerst Werte kopieren und prüfen.
3. Bestehende KNX-Geräte mit eindeutiger Topologie in eine Standardinstallation je Projekt übernehmen. Unvollständige Adressen bleiben offen. Doppelte Adressen vor dem eindeutigen Index klären. `KnxTopologyArea/Line/Address` während des Übergangs nur als Altbestand lesen und erst nach geprüfter Umstellung der UI entfernen. Keine zwei unabhängig editierbaren Adressquellen.
4. Die bisherige Methode `KnxImportService.ImportProjectAsync` in Archivleser, Referenzauflösung, Vergleich und Übernahme trennen. Reine Parser- und Vergleichslogik in einem neuen .NET-10-Projekt `KnxHelden.SHES.Knx` ohne WinUI, EF oder lokalisierte Meldungstexte testen. Der bestehende Service koordiniert UI und Speicherung.
5. Zuerst eine lesbare Ansicht „Gruppenadresse → Kommunikationsobjekte → Teilnehmer“ bauen. Danach Vorschläge für Schalten mit optionaler Rückmeldung und die manuelle Anschlusszuordnung ergänzen. Export und grafischer Editor bleiben eigenständige Folgephasen.

## 7. Abnahmekriterien für den ersten durchgängigen Stand

| Testfall | Erwartung |
|---|---|
| Derselbe Import zweimal, danach ein weiteres Kundenprojekt | Keine Duplikate oder projektübergreifenden Verknüpfungen |
| Ein Aktor, zwei Räume, zwei Ausgänge | Ein Geräte- und Montageeintrag, zwei getrennte Funktionen |
| Ein Objekt mit Einzel- und Zentraladresse | Beide Links und Sendezuordnung bleiben erhalten |
| Wechsel der Adressdarstellung | Numerischer Wert und bestehende Bindungen bleiben gleich |
| Unbekannter DPT, mehrdeutiger Status oder fehlende Referenz | Diagnose mit Quellbezug, keine stillschweigende Exportfreigabe |
| Umbenennung, Umadressierung, Geräteaustausch | Stabile lokale Identität bei eindeutiger Quelle, Konflikt bei unsicherer Wiederverwendung |
| Teilimport, Abbruch oder Schreibfehler | Keine unbeabsichtigte Deaktivierung und kein halber Projektstand |
| Migration eines bestehenden SHES-Projekts | Projektbaum, IDs, Geräte, Bestellnummern und Einbauangaben bleiben erhalten |

Für die Tests zuerst kleine synthetische XML-Beispiele und SQLite im Arbeitsspeicher verwenden. Vor der Freigabe anonymisierte reale ETS-Exporte verschiedener Schemaversionen und zwei aufeinanderfolgende Stände desselben Projekts vergleichen. Insbesondere die Stabilität der ETS-Referenzen und die Verfügbarkeit von Kanalinformationen sind am Export zu verifizieren.

## Fachliche Referenzen

- [KNX Association – Group Address & Style](https://support.knx.org/hc/en-us/articles/115001825344-Group-Address-Style) beschreibt die Darstellungsformen der Gruppenadresse.
- [KNX Association – Group Object](https://support.knx.org/hc/en-us/articles/360008521939-Group-Object) dokumentiert Objektflags, Adressverknüpfungen und die sendende Adresse.
- [openHAB – KNX Binding](https://www.openhab.org/addons/bindings/knx/) beschreibt Hauptadresse, zusätzliche Empfangsadressen, Leseverhalten und DPT-Zuordnung.
