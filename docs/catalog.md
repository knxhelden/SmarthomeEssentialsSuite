# Offizieller KNX-Helden-Katalog

Die App verwendet [catalog/v1](catalog/v1) als eingebettete Basis und lädt neuere Ausgaben unter https://shes.knx-helden.de/catalog/v1/ nach.

- [manifest.json](catalog/v1/manifest.json) ist der Einstiegspunkt für Updates. Sie enthält Katalogversion, Veröffentlichungszeit und je Datendatei die Schemaversion, URL, Anzahl und SHA-256-Prüfsumme.
- [manufacturers.json](catalog/v1/manufacturers.json) enthält je Hersteller ein eigenes, stabiles Kürzel (id), den Namen (name) und alternative Schreibweisen (aliases).
- [products.json](catalog/v1/products.json) verbindet manufacturerId mit dem Kürzel und ordnet jeder Bestellnummer (orderNumber) genau einen Gerätetyp (deviceType) zu. Leerzeichen im Inneren, führende Nullen und Punkte bleiben erhalten. Die Punkte in Merten-Sammelnummern werden wörtlich verglichen. Konkrete Varianten brauchen eigene Einträge.
- [recognition-rules.json](catalog/v1/recognition-rules.json) enthält die 23 Textregeln.

Die Schemaversionen sind 1 für Manifest und Hersteller, 4 für Produkte und 1 für Regeln. Kürzel beginnen mit einem Kleinbuchstaben und enthalten nur ASCII-Kleinbuchstaben, Ziffern und einzelne Bindestriche zwischen Wortteilen. Bei Umbenennungen das Kürzel beibehalten und den vorherigen Namen als Alias ergänzen. Namen und Aliasse müssen unabhängig von Großschreibung eindeutig bleiben. Der Projektimport kann weiterhin herstellerinterne Referenzen aus der Projektdatei auflösen. Das Mapping verwendet den aufgelösten Namen und die Bestellnummer.

## Katalogausgabe 8

Die 15 ausgewählten Hersteller sind mit 3.832 Schlüsseln für 23 Gerätetypen vertreten. Der Datenbestand entspricht Ausgabe 7. Ab Ausgabe 8 sind Manifest und Hersteller getrennt. Die Zählung umfasst Farbvarianten und Sammelnummern, die in ETS als eigene Bestellnummern vorkommen. Ein Schlüssel entspricht daher nicht zwingend einem eigenständigen Modell.

| Hersteller | Schlüssel | Ausgewertete Herstellerquellen |
| --- | ---: | --- |
| MDT | 689 | [Preisliste 10/2026](https://www.mdt.de/fileadmin/user_upload/user_upload/download/MDT_Preisliste.pdf) |
| Gira | 489 | [Katalog 2027/28](https://partner.gira.de/data3/Katalog_27-28_1806810.pdf) und [älterer Vergleichskatalog 2016/17](https://partner.gira.de/data3/1805610.pdf) |
| Jung | 219 | [Aktoren](https://www.jung-group.com/de-DE/Katalog/KNX/Aktoren/), [F40](https://www.jung-group.com/de-DE/Katalog/KNX/Manuelle-Sensoren/F-40/), [F50](https://www.jung-group.com/de-DE/Katalog/KNX/Manuelle-Sensoren/F-50/), [automatische Sensoren](https://www.jung-group.com/de-DE/Katalog/KNX/Automatische-Sensoren/), [Systemgeräte](https://www.jung-group.com/de-DE/Katalog/KNX/Systemgeraete/), [Eingänge](https://www.jung-group.com/de-DE/Katalog/KNX/Eingaenge-Sensoren/) und [Gateways](https://www.jung-group.com/de-DE/Katalog/KNX/Gateways/) |
| ABB | 395 | [ABB i-bus KNX, italienischer Gesamtkatalog](https://catalogo-generale.abb.com/abb-i-bus-knx) mit internationalen Bestellnummern |
| Busch-Jaeger | 179 | [Online-Katalog](https://www.busch-jaeger.de/online-katalog) und einzelne Produktseiten, etwa [Schalt-/Jalousieaktor](https://www.busch-jaeger.de/online-katalog/detail/2CDG110250R0021) |
| Hager | 233 | [Deutscher KNX-Katalog](https://hager.com/de/katalog/gebaeudesystemtechnik-knx), ergänzt um [Bestellübersicht Gebäudesteuerung](https://assets.sc.hager.com/pl/-/media/project/hagerdeep/deutschland/hager/b2b-de/documents/bestellhilfen/24de0020-07-bes-knx-gst-web.pdf?la=pl-pl) und [KNX easy](https://assets.hager.com/step-content/P/HA_47033514/Document/std.lang.all/24DE0020-06-bes-knx-easy-web.pdf) von 2024 |
| Siemens | 176 | [KNX Building Control 2026](https://sid.siemens.com/api/khub/documents/pxiirCC1QXYsizqLlqfv8Q/content) |
| Theben | 175 | [Produktkatalog 2026](https://www.theben.de/assets/PDF/Downloads/THEBEN-Produktkatalog-2026-DE.pdf) |
| Merten | 190 | [Katalogübersicht](https://www.merten.de/profibereich/service/downloads/kataloge.html), indexierte Katalogauszüge und Produktseiten wie [Schaltaktor MEG6003-0002](https://www.merten.de/produkt/meg6003-0002-schaltaktor-2fach-6-a-up-mit-2-eingaengen.html) |
| Elsner | 258 | [Preisliste vom 01.11.2026](https://info.elsner-elektronik.de/hubfs/Preise/ElsnerPreise.pdf) |
| Schneider Electric | 233 | [KNX-Shop](https://shop.se.com/pro/om/en/category/knx-home-automation-246/) |
| Berker | 167 | [B.IQ](https://assets.hager.com/step-content/P/HA_22824526/Document/std.lang.all/7516159XX-7516259XX-7516359XX-7516459XX__BIQ-TASTSENSOR-KOM.pdf) |
| Zennio | 103 | [Produktkatalog](https://www.zennio.com/documents/catalog_de) |
| Weinzierl | 64 | [Geräteübersicht](https://weinzierl.de/images/download/products/weinzierl-geraete.pdf) |
| Steinel | 262 | [Preisliste 2026](https://www.steinel.de/out/pictures/ddmedia/grp-services-kataloge-110114090_Preisliste%20Professional%20line_2026.pdf) |

### Auswahl und Grenzen

Die Zuordnung erfolgte automatisiert anhand von Produktfamilien, Artikelbezeichnungen und Rubriken, mit manuellen Stichproben. Es gibt keine Altersgrenze und keine Voraussetzung für KNX Secure. Der lokale ETS6-Index ist neben den Herstellerunterlagen eine eigenständige Quelle für Bestellnummern und Typzuordnungen. Bei mehreren passenden Ausführungen wurde eine Sammelnummer nur bei übereinstimmendem Typ ergänzt. Im Betrieb gilt der exakte Vergleich. Ein x in einer Bestellnummer ist kein Platzhalter für die Suche.

Von 3.154 Schlüsseln der 15 Hersteller im lokalen ETS-Bestand sind 2.601 zugeordnet. 553 bleiben ohne festes Mapping, etwa bei fehlendem Gerätetyp oder mehrdeutiger Funktion. Hier greifen weiterhin die Textregeln. Mehrere Nummern können dasselbe Gerät bezeichnen, etwa Artikelnummer und GTIN bei Steinel. Eine Kataloglistung belegt weder das Alter noch die aktuelle Lieferbarkeit in Deutschland. Insbesondere bei regionalen Ausgaben, älteren Bestellübersichten und eingeschränkt abrufbaren Online-Katalogen bleiben Lücken. Die Zuordnungen sind vor einer Veröffentlichung fachlich zu prüfen.

## Ausgabe veröffentlichen

1. Daten bearbeiten und mit LF-Zeilenenden ohne BOM speichern. Für geänderte Datendateien im Manifest count und sha256 aktualisieren. Die Prüfsummen liefert PowerShell mit `Get-FileHash docs/catalog/v1/*.json -Algorithm SHA256`.
2. Auch bei reinen Herstelleränderungen catalogVersion erhöhen und publishedAt mit Zeitzone aktualisieren. Die App lädt die drei Datendateien nur bei einer höheren Version.
3. Mit `dotnet test KnxHelden.SHES.Tests -m:1` prüfen. Bei einer neuen eingebetteten Ausgabe die erwarteten Bestandszahlen und die erwartete Basisversion anpassen.
4. Zuerst manufacturers.json, products.json und recognition-rules.json unverändert hochladen, zuletzt manifest.json. Bei ungültigen Referenzen oder abweichenden Prüfsummen bleibt die vorige Ausgabe aktiv. App-Versionen, die das Manifest in manufacturers.json erwarten, benötigen für weitere Online-Updates die neue App-Version.

Die [Schnittstelle für Produktvorschläge](product-suggestions.md) ist separat dokumentiert.
