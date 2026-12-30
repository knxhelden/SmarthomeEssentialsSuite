# Freiwillige Produktvorschläge – API v2

Unter Einstellungen → Persönliche Produktzuordnungen ist die Freigabe standardmäßig eingeschaltet. Die Entscheidung bleibt pro lokaler Datenbank erhalten. Erneutes Einschalten übermittelt keine Bestandsdaten. SHES merkt neue und geänderte persönliche Zuordnungen einschließlich bestätigter Importe vor. Beim Ausschalten bricht SHES laufende Anfragen ab und löscht auch noch ausstehende Alteinträge. Bereits angenommene Vorschläge bleiben beim Empfänger.

Der produktive Versand bleibt deaktiviert, bis der Server aus #63 mit diesem Vertrag geprüft wurde. Der Client akzeptiert nur HTTPS mit dem exakten v2-Pfad ohne Benutzerinformationen, Query oder Fragment. Er folgt keinen Weiterleitungen und weicht bei Fehlern auf keine andere API-Version aus.

## Anfrage

Pro Zuordnung sendet SHES genau ein JSON-Objekt in UTF-8. Die Version steht im Pfad.

```http
POST /api/v2/product-suggestions.php HTTP/1.1
Content-Type: application/json; charset=utf-8
Idempotency-Key: 4ee14c198dc2f2962739849cae47315d

{"manufacturerName":"Beispiel GmbH","orderNumber":"001.A /#-2","deviceType":"SwitchingActuator"}
```

Der Server prüft die Struktur anhand von `properties.products.items` im [Produktschema v2](v2/products.schema.json). Alle drei Felder sind Pflichtfelder vom Typ String. Zusätzliche, doppelte, falsch geschriebene oder leere Felder sind ungültig. Auch `manufacturerId` und `schemaVersion` sind im Request unzulässig.

| Feld | Normalisierung und Prüfung |
| --- | --- |
| `manufacturerName` | SHES löst Aliasnamen lokal auf. Äußeren Leerraum entfernen, Folgen von Leerraum durch ein Leerzeichen ersetzen. Beim Gruppieren Groß- und Kleinschreibung wie bei `OrdinalIgnoreCase` ignorieren. |
| `orderNumber` | Äußeren Leerraum entfernen und Steuerzeichen im Ergebnis ablehnen. Exakt vergleichen, einschließlich Großschreibung, führender Nullen, Sonderzeichen und innerer Leerzeichen. |
| `deviceType` | Exakter Enum-Name aus dem Schema. Keine Zahlen, Übersetzungen oder `Unknown`. |

Keine Projekt-, Benutzer- oder Installationsdaten, lokalen Objekt-GUIDs oder ETS-Referenzen übermitteln. Der Client hält unklare Zuordnungen und erkennbare technische Kennungen lokal zurück. Dazu gehören GUIDs und ETS-Referenzen mit einem Präfix wie `M-0001` oder `P-0001`. Andere gültige Vorschläge bleiben versandfähig. Der Server prüft diese Ausschlüsse ebenfalls.

## Wiederholungen und Antworten

Der Header `Idempotency-Key` enthält genau 32 zufällige Kleinbuchstaben-Hexzeichen. Ein Schlüssel gilt für einen einzelnen Vorgang. Wiederholungen mit identischem Inhalt verwenden ihn auch nach einem Neustart weiter. Ein geänderter Typ oder eine Umbenennung des Herstellers erzeugt für den ausstehenden Vorschlag einen neuen Schlüssel. Vor dem Umstieg auf v2 erzeugte Schlüssel werden ersetzt.

Der Server muss einen Vorgang auch bei parallelen Wiederholungen atomar nur einmal zählen. Für denselben Schlüssel mit demselben Inhalt erneut Erfolg melden. Bei abweichendem Inhalt mit demselben Schlüssel 409 zurückgeben. Unterschiedliche Typen zum selben Produkt mit unterschiedlichen Schlüsseln als fachlichen Konflikt zur Prüfung annehmen.

| HTTP-Ergebnis | Verhalten von SHES |
| --- | --- |
| 2xx | Erst nach dauerhafter Annahme bestätigen. SHES entfernt den Vorgang aus der Warteschlange. |
| 400, 409, 413, 422 | Ungültigen Vorgang entfernen. Die persönliche Zuordnung bleibt erhalten. |
| Andere Antworten einschließlich 404, 429 und 5xx, Timeout oder Verbindungsfehler | Nach 30 Sekunden erneut versuchen, Wartezeit jeweils verdoppeln bis maximal eine Stunde. |

Der Client wertet nur den Statuscode aus. Antwortkörper auf maximal 64 KiB begrenzen. Vor Freischaltung mit der echten API insbesondere Duplikate nach Antwortverlust, Konflikte, Ratenbegrenzung und Fehlercodes prüfen.
