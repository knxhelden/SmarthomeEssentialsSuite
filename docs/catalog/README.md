# Offizieller KNX-Katalog · Produkte v2 und Textregeln v1

SHES verwendet zwei JSON-Dokumente in UTF-8. Die Beispiele enthalten fiktive Testdaten. Sie werden weder als Produktkatalog ausgeliefert noch beim ETS-Import ausgeführt.

| Beispiel | Schema (JSON Schema Draft 2020-12) | Ergebnis in SHES |
| --- | --- | --- |
| [products.json](v2/products.json) | [Produktschema](v2/products.schema.json) | Zuordnung von `ProductKey` zu `DeviceType` |
| [recognition-rules.json](v1/recognition-rules.json) | [Regelschema](v1/recognition-rules.schema.json) | Liste von `CatalogTextRule` |

Beide Dokumente enthalten `schemaVersion` als Ganzzahl und jeweils eine Liste namens `products` oder `rules`. Die Formatversion ist unabhängig vom Veröffentlichungsstand des Katalogs. Unbekannte Versionen, zusätzliche Felder und doppelte JSON-Eigenschaften sind ungültig. Die Schreibweise der Feldnamen ist verbindlich.

## Offline-Katalog 2 aus ETS6

Die erste befüllte [Produktdatei](../../KnxHelden.SHES.Services/Knx/Catalog/v2/products.json) enthält 649 Zuordnungen für 21 Gerätetypen. Die 23 Textregeln aus Version 1 bleiben unverändert.

| ETS-Hersteller | Lokaler Index | Indexversion | ETS-Einträge | Eindeutige Zuordnungen |
| --- | --- | ---: | ---: | ---: |
| MDT technologies GmbH | `IndexFiles/131.idx` | 50719 | 509 | 401 |
| GIRA Giersiepen | `IndexFiles/8.idx` | 33402 | 725 | 248 |

Die Hersteller und Bestellnummern stammen aus dem lokalen ETS6-Katalog. Das [Importscript](Import-EtsCatalog.ps1) leitet die SHES-Gerätetypen aus den deutschen Produktbezeichnungen ab. Es fasst gleiche Bestellnummern pro Hersteller zusammen und lässt die gesamte Gruppe aus, wenn eine Variante unbekannt ist oder die Zuordnungen voneinander abweichen. Platzhalter wie `xx` bleiben Teil der Bestellnummer. Die Quelldateien und Beschreibungstexte sind nicht im Repository enthalten.

Für eine neue Ausgabe mit PowerShell 7.6 oder neuer den entpackten OC-Ordner oder die lokale Datei `OC.zip` angeben. Der Zielordner muss neu sein. Die Katalogversion bei jeder Veröffentlichung erhöhen.

```powershell
./docs/catalog/Import-EtsCatalog.ps1 -Source "$env:ProgramData/KNX/ETS6/OC" -OutputDirectory "$env:TEMP/shes-catalog-3" -CatalogVersion 3
```

Vor der Übernahme die Änderungen der Zuordnungen prüfen und die erwarteten Versionsnummern und Anzahlen in den Katalogtests aktualisieren.

## Produktzuordnungen

Jeder Eintrag enthält genau drei Zeichenfolgen.

| Feld | Bedeutung | Beispiel |
| --- | --- | --- |
| `manufacturerName` | Kanonischer Herstellername | `Demo GmbH` |
| `orderNumber` | Artikelnummer als Text | `2104 xx` |
| `deviceType` | Sprachunabhängiger Typname | `OtherSensor` |

[ProductKey](../../KnxHelden.SHES.Data/ProductKey.cs) bildet für beide Kataloge denselben Schlüssel. SHES entfernt äußere Leerzeichen mit `Trim()` und fasst Leerraum im Herstellernamen zusammen. Der Vergleich von Herstellernamen ignoriert die Groß- und Kleinschreibung. Lokale Aliasnamen verweisen auf denselben SHES-Hersteller. Die Artikelnummer wird danach exakt verglichen. `001` und `1`, `A B` und `A  B` sowie `xx` und `XX` bleiben verschieden. `2104 xx` trifft nur auf genau diese Artikelnummer zu.

Ohne eindeutigen Hersteller oder Artikelnummer gibt es keinen Produkttreffer. Eine manuelle Herstellerzuordnung am Gerät hat Vorrang vor den Importdaten. In der offiziellen Datei ist ein solcher Eintrag ungültig. Jedes normalisierte Schlüsselpaar darf nur einmal vorkommen, auch bei identischem Typ. Produkt-ID, Produktnamen, Hardware, Programme und Versionen fließen nicht in den Schlüssel ein. Die ETS-Projektdaten bleiben erhalten.

Beide Schemas verwenden die Namen von [DeviceType](../../KnxHelden.SHES.Models/Enumerations/DeviceType.cs) als feste externe Werte. Groß- und Kleinschreibung sind verbindlich. Zahlen, übersetzte Bezeichnungen, `Unknown` und `null` sind unzulässig. Bestehende Werte dürfen nicht stillschweigend umbenannt werden. Persönliche JSON-Sicherungen haben ein eigenes Format und können ungelöste Konflikte enthalten.

## Textregeln

| Feld | Festlegung |
| --- | --- |
| `id` | Eindeutige, dauerhafte Regel-ID. Beginnt mit einem ASCII-Buchstaben oder einer Ziffer. Danach sind zusätzlich Punkt, Bindestrich und Unterstrich erlaubt. Beim Ergänzen von Begriffen bleibt die ID erhalten. |
| `deviceType` | Derselbe Wertebereich wie bei Produkten |
| `specificity` | `specific` für einen konkreten Typ oder `general` für eine allgemeine Kategorie |
| `keywords` | Mindestens ein Suchbegriff. Jeder Begriff ist eine Alternative und enthält mindestens einen Buchstaben oder eine Zahl. Leerzeichen und Bindestriche sind erlaubt. |

Suchbegriffe sind reiner Text. Reguläre Ausdrücke, Platzhalter und ausführbare Bedingungen sind ausgeschlossen. SHES verwendet `ToLowerInvariant()` und ersetzt Folgen von Zeichen außerhalb der Unicode-Kategorien Buchstabe und Zahl durch ein Leerzeichen. Äußere Leerzeichen entfallen. Dadurch werden „DIMM‑Aktor“ und „Dimm Aktor“ gleich behandelt. Die Wortfolge muss vollständig und zusammenhängend auftreten. „Aktor“ allein trifft auf „Dimmaktor“ nicht zu.

Ein spezifischer Treffer wie „dimming actuator“ hat Vorrang vor „actuator“. Derselbe normalisierte Begriff darf innerhalb einer Spezifitätsstufe keine verschiedenen Typen bezeichnen. Treffen zur Laufzeit unterschiedliche Begriffe derselben vorrangigen Stufe auf verschiedene Typen zu, bleibt das Ergebnis mehrdeutig. Die Reihenfolge der Regeln entscheidet nie über den Typ.

## Reihenfolge bei der Erkennung

1. Manuelle Projektentscheidungen bleiben geschützt.
2. Eine persönliche Produktregel geht einem offiziellen Treffer vor. Bei einem persönlichen Konflikt ist eine manuelle Entscheidung erforderlich. Schwächere Quellen dürfen den Konflikt nicht auflösen.
3. Ein offizieller Produkttreffer geht Hardwaremerkmalen vor.
4. Danach folgen Hardwaremerkmale, spezifische und zuletzt allgemeine Textregeln.

## Prüfung und Abgrenzung

Die Schemas prüfen die Struktur. [OfficialCatalogFormat](../../KnxHelden.SHES.Services/Knx/OfficialCatalogFormat.cs) prüft beim Einlesen zusätzlich die normalisierten Schlüssel, Regel-IDs und widersprüchliche Begriffe. Bei Fehlern wirft die jeweilige Methode eine `JsonException`. Sie schreibt keine Projektdaten und aktiviert keinen Katalog.

Aus dem Repository-Stamm lassen sich die Beispiele mit PowerShell 7.4 oder neuer und die fachlichen Tests mit .NET prüfen.

```powershell
Test-Json -Path docs/catalog/v2/products.json -SchemaFile docs/catalog/v2/products.schema.json
Test-Json -Path docs/catalog/v1/recognition-rules.json -SchemaFile docs/catalog/v1/recognition-rules.schema.json
dotnet test KnxHelden.SHES.Tests -m:1 --filter "FullyQualifiedName~OfficialCatalogFormatTests|FullyQualifiedName~StoredVersionsShareOfficialKey"
```

## Persönliche Regeln und Migration

SHES verknüpft persönliche Regeln lokal mit der Hersteller-GUID. Eine Sicherung enthält `personalCatalogVersion` 3 und `rules` mit denselben drei Feldern wie die Produktdatei. Ein ungelöster Widerspruch hat den Wert `deviceType: null`. Alte Sicherungen der Versionen 1 und 2 werden bei der Vorschau im Speicher umgewandelt.

Beim Datenbankupgrade bleiben alte Regeln und ausstehende Sendungen bis zur gemeinsamen Übernahme lokal erhalten. Bei fehlenden Zuordnungen oder Konflikten unter Einstellungen die persönlichen Produktzuordnungen öffnen. Namen ergänzen und die Vorschau bestätigen. Widersprüche bleiben bis zur manuellen Typwahl gesperrt. Bereits übermittelte Regeln werden bei der Migration nicht erneut vorgemerkt.

## Veröffentlichung und Offline-Betrieb

KNXHelden pflegt die Quelldaten separat im privaten Pflegeordner. Mit PowerShell 7.6 oder neuer erzeugt `./docs/catalog/Build-Catalog.ps1 -SourceDirectory <Quelle> -OutputDirectory <neuer Zielordner> -CatalogVersion <höhere Nummer>` eine lokale Ausgabe. Die Quelle enthält pro Hersteller eine v2-Datei in `manufacturers/` und die Datei `recognition-rules.json` in v1. Erst `v2/products.json` und `v1/recognition-rules.json` veröffentlichen, zuletzt [manifest.json](https://shes.knx-helden.de/catalog/manifest.json). Die Übertragung muss die Bytes unverändert lassen. Das Manifest enthält `catalogVersion`, `publishedAt` und unter `files` für jeden Dateinamen die Felder `schemaVersion`, `count`, `url` und `sha256`. Die Prüfsummen erkennen Abweichungen vom Manifest. In dieser Entwicklungsfassung fehlt ein kryptografischer Herkunftsnachweis.

Die [Offline-Basis](../../KnxHelden.SHES.Services/Knx/Catalog) enthält das Manifest und die beiden zugehörigen Datendateien als eingebettete Ressourcen. Bei einer neuen Basis alle drei Dateien zusammen ersetzen. Die Beispiele unter `docs/catalog/v1` und `docs/catalog/v2` bleiben ausschließlich Testdaten.

Für einen lokalen Test eine höhere Ausgabe unter `%LOCALAPPDATA%\SHES\catalog` ablegen. Das Manifest liegt direkt im Katalogordner, die Daten in `v1` und `v2`. Bei der nächsten manuell gestarteten Prüfung oder beim Öffnen der Katalogansicht prüft SHES die Version. Nur ein vollständiges, geprüftes Paar ersetzt den bisherigen Stand. Laufende Prüfungen behalten ihren Stand. Bei Fehlern bleibt im laufenden Prozess der letzte gültige Stand erhalten. Nach einem Neustart steht mindestens die eingebettete Basis zur Verfügung. Bei einem Rollback den früheren Inhalt als neue, höhere Version ausgeben.

## Online-Aktualisierung

Unter „Einstellungen → ETS-Gerätetypen → Offizieller Katalog und Textregeln“ zeigt SHES die aktive Version, die Anzahl der Produkte und Regeln sowie den letzten Prüfversuch an. Die Automatik ist standardmäßig aktiv. SHES prüft beim Start im Hintergrund und während des Betriebs frühestens 24 Stunden nach dem letzten Versuch. „Jetzt prüfen“ funktioniert auch bei deaktivierter Automatik. Die Einstellung und das Prüfergebnis liegen in `update-state.json` im lokalen Katalogordner.

SHES lädt das Manifest über HTTPS ohne Weiterleitungen. Nur bei einer höheren Version lädt es beide Datendateien. Nach Prüfung von Adressen, Format, SHA-256, Anzahl und Inhalten schreibt SHES in den inaktiven Ordner `online-a` oder `online-b` und ersetzt zuletzt dessen Manifest. Nach einem Neustart gilt die höchste gültige Version aus beiden Ordnern, dem lokalen Testkatalog und der eingebetteten Basis. Ein Update wirkt erst bei der nächsten manuell gestarteten Geräteerkennung.
