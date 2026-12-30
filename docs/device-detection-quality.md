# Qualität der ETS-Geräteerkennung

Der Test `CompareDetectionQuality` misst Vorschläge aus dem Assistenten vor jeder Korrektur. Er verwendet zehn synthetische Fälle mit vorab festgelegten Solltypen und dieselbe schreibgeschützte SQLite-Datenbank für beide Durchläufe. Er speichert keine Zuordnungen. Ergebnisse der manuellen Übernahme sind in [der Abnahme des Assistenten](device-mapping-acceptance.md) separat behandelt.

## Erkennung anhand von Kommunikationsobjekten

Wenn Produkt-, Hardware- und Textregeln keinen Treffer liefern, prüft SHES Funktionstexte und ersatzweise Objektnamen. Je Teilnehmer müssen mindestens zwei passende Objekte auf demselben Kanal liegen. Für die Richtung zählt ein gesetztes Schreiben- oder Übertragen-Flag. Beides gleichzeitig, deaktivierte Kommunikation und fehlende Kanalzuordnung liefern keine verwertbare Richtung.

| Typ | Beispiel für eine passende Kombination |
|---|---|
| Taster | Schalten und Dimmen senden |
| Dimmaktor | Dimmen und Schalten oder Dimmen und Helligkeitswert empfangen |
| Jalousieaktor | Auf/Ab und Stopp empfangen |
| Heizungsaktor | Stellgröße empfangen und Ventilstatus senden |

Die Vorschläge haben niedrige Erkennungssicherheit. Widersprechen sich vollständige Objektgruppen, bleibt der Typ unbekannt und der Vorschlag wird als mehrdeutig gekennzeichnet. Ein bereits ungeklärter persönlicher Konflikt blockiert die Auswertung schwächerer Quellen.

## Vergleich ausführen

Im Repository mit dem .NET-SDK aus `global.json` ausführen.

```powershell
dotnet test KnxHelden.SHES.Tests -m:1 --filter "FullyQualifiedName~CompareDetectionQuality" --logger "console;verbosity=detailed"
```

Der Bericht enthält die Katalogversion, SHA-256 der Regeldatei, die Bilanz nach Solltyp und Quelle sowie abweichende Einzelfälle. Unbekannt umfasst fehlende und mehrdeutige Treffer, auch wenn ein Verzicht auf eine Zuordnung erwünscht ist. Ein konkreter Typ für eine LED-Anzeige ohne passenden Gerätetyp gilt als Fehlzuordnung.

| Synthetischer Lauf | Richtig | Falsch | Unbekannt | Davon mehrdeutig |
|---|---:|---:|---:|---:|
| Eingebettete Version 1 | 7 | 0 | 3 | 1 |
| Absichtlich verschlechterte Testversion 2 | 6 | 1 | 3 | 1 |

Bei Version 1 bleiben die LED-Anzeige, ein einzelnes Dimmobjekt und die widersprüchliche Bezeichnung „Schaltaktor / Dimmaktor“ offen. Der Kontrolllauf verwendet lokal eine zu allgemeine LED-Regel und entfernt „Rauchwarnmelder“. Der Test verlangt, dass er die neue Fehlzuordnung der LED-Anzeige und den verlorenen Rauchwarnmelder erkennt. Die Testversion wird nicht veröffentlicht.

## Eigenen Katalog vor Veröffentlichung prüfen

Die Umgebungsvariable `SHES_QUALITY_CATALOG` auf das Verzeichnis mit dem Unterordner `v1` und den drei Katalogdateien darin setzen und denselben Befehl ausführen. SHES prüft eine Kopie des Katalogs. Die Version muss höher sein als die der eingebetteten Basis. Ein ungültiger Katalog, neue Fehlzuordnungen und verlorene Treffer lassen den Test scheitern. Die Variable anschließend mit `Remove-Item Env:SHES_QUALITY_CATALOG` entfernen.

Die Ergebnisse beschreiben nur die aufgeführten Testfälle. Es wurden keine realen ETS-Projekte gemessen. Messungen mit freigegebenen Projekten getrennt dokumentieren und keine privaten Projektdaten ins Repository aufnehmen.
