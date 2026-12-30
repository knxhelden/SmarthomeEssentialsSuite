# Gerätetypen zuordnen – Abnahme #75

Stand 27.12.2026 · develop · Basis `89d3cac` mit lokalen Änderungen · Debug x64 · .NET SDK 10.0.405

## Automatisierte Prüfung

`dotnet build KnxHelden.SHES.App --no-restore -p:Platform=x64 -m:1` war erfolgreich.
`dotnet test KnxHelden.SHES.Tests --no-restore -m:1` ergab 136 bestandene Tests, keine Fehler und keine übersprungenen Tests.

Der neue Test `WizardCorrectionsSurviveReimportAndRepeatedDetection` verwendet zwei synthetische ETS-Teilnehmer und SQLite. Nach dem Import liest der Assistent die Daten aus der Datenbank. Die Erkennung verwendet den Produktnamen „Dimmaktor“ ohne zusätzlichen Produktkatalog.

- Ohne die Option für bestehende Zuordnungen erscheint nur das offene Gerät. Mit der Option sind beide Geräte verfügbar.
- Die Korrektur auf Rauchwarnmelder und die Änderung von Schalter / Taster auf Unbekannt oder Binäreingang ergeben zwei Änderungen. Vor dem Übernehmen bleiben die gespeicherten Werte erhalten.
- Ein SQLite-Fehler beim zweiten Update lässt beide ursprünglichen Werte in der Datenbank und in den angezeigten Datenmodellen bestehen. Der erneute Speicherversuch gelingt.
- Nach Reimport mit geändertem Produktnamen „Jalousieaktor“ bleibt die Standardauswahl leer. Mit aktivierter Option stehen beide manuellen Werte in Schritt 3, ohne ausstehende Änderungen.

Die vorhandenen Tests prüfen unter anderem Teilbaumauswahl, Rückkehr zum Ausgangswert und Sortierung. Der separate Ressourcenabgleich fand in beiden Sprachen alle im Dialog und in der Schrittanzeige verwendeten XAML-IDs und alle 24 Gerätetypen.

## Ergänzung zu #56

Seit #56 hat die manuelle Zuordnung des zweiten Geräts im obigen Test Vorrang vor dem Produktnamen „Dimmaktor“. Das erste Gerät erhält deshalb beim nächsten Start den Vorschlag „Schalter / Taster“ aus dem persönlichen Katalog. Bei Abbruch oder Speicherfehler bleibt diese Regel bestehen. Nach erfolgreicher Übernahme der abweichenden Zuordnung erkennt SHES einen Konflikt und setzt die automatische Zuordnung für diese Kombination aus Hersteller und Artikelnummer aus.

Für einen projektübergreifenden Test in einem separaten Testprofil zwei Produkte mit demselben Hersteller und derselben Artikelnummer, aber unterschiedlichen Hardware- oder Applikationsversionen in getrennte Projekte importieren. In Projekt A den Typ manuell ändern, speichern und SHES neu starten. In Projekt B den Wizard starten, den Vorschlag prüfen und abbrechen. Das Gerät in B muss unverändert bleiben. Erst nach erneutem Start und Übernehmen darf sich sein Typ ändern.

## Manuelle WinUI-Abnahme

| Sprache | Build | Ergebnis |
| --- | --- | --- |
| de-DE | Debug x64, Basis 89d3cac | Offen. Isoliertes Testfenster gestartet, Freigabe zur Bedienung abgelaufen. |
| en-US | Debug x64, Basis 89d3cac | Offen. Kein interaktiver Durchlauf. |

Für beide Sprachen mit einem Testprojekt und je einem offenen und einem manuell zugeordneten Gerät im selben Raum prüfen. Ein weiteres Gerät außerhalb des Raums dient zur Kontrolle.

1. Projekt ohne ETS-Datei erneut öffnen. Raum auswählen. In Schritt 1 muss die Auswahl beim Einbeziehen bestehender Zuordnungen von eins auf zwei steigen. Das dritte Gerät bleibt ausgeschlossen.
2. In Schritt 2 den Vorschlag Dimmaktor auf Rauchwarnmelder ändern und abbrechen. Erneut öffnen und die ursprünglichen Werte prüfen.
3. Korrektur wiederholen. In Schritt 3 die Vorauswahl Schalter / Taster prüfen, auf Unbekannt ändern, zurücksetzen und nochmals ändern. Der Zähler am Button „Übernehmen“ bzw. „Apply“ muss von 1 auf 2, zurück auf 1 und wieder auf 2 wechseln. Abbrechen und beide ursprünglichen Werte kontrollieren.
4. Wiederholen und übernehmen. Geräteliste und Details sofort und nach erneutem Öffnen vergleichen. Nach Reimport beide Geräte erneut einbeziehen. Die Werte müssen erhalten bleiben und der Button muss „Fertig“ bzw. „Finish“ anzeigen.
5. In allen drei Schritten die Beschriftungen und in beiden Dropdowns die alphabetische Reihenfolge der lokalisierten Namen prüfen. Ergebnis und tatsächlich getesteten Build oben nachtragen.
