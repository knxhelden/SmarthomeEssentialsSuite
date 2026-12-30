# Freiwillige Produktvorschläge (#62)

Die Option unter „Einstellungen → Persönliche Produktzuordnungen“ ist bei Einführung der Funktion standardmäßig eingeschaltet. Eine gespeicherte Deaktivierung bleibt bei Neustarts erhalten. Sie gilt für die lokale SHES-Datenbank und ist unabhängig von Katalogupdates und JSON-Sicherungen. Das Einschalten übernimmt keine Bestandsdaten. Danach zählt jede gespeicherte neue oder geänderte Zuordnung, auch aus einem bestätigten Import. Ausschalten löscht ausstehende Vorschläge. Bereits empfangene Vorschläge bleiben bei KNX Helden.

Bis zur Bereitstellung von #63 bleibt `ProductionEndpoint` in `ProductSuggestionService` leer. SHES merkt bei Zustimmung Änderungen nur lokal vor. Eine spätere App-Version mit konfigurierter URL versendet sie beim Start, sofern die Option weiterhin aktiviert ist.

## Vorgeschlagener HTTP-Vertrag für #63

Ein HTTPS-POST pro Vorschlag an einen versionierten Endpunkt, beispielsweise `/api/v1/product-suggestions.php`. Keine Weiterleitung. Der Server kann in PHP oder einer anderen Sprache implementiert werden.

```http
POST /api/v1/product-suggestions.php HTTP/1.1
Content-Type: application/json; charset=utf-8
Idempotency-Key: 4ee14c198dc2f2962739849cae47315d

{"manufacturerName":"Beispiel GmbH","orderNumber":"001","deviceType":"SwitchingActuator"}
```

Der Header enthält pro Änderung 32 zufällige Hex-Zeichen. Die API soll identische Wiederholungen mit demselben Schlüssel nur einmal zählen und erneut Erfolg melden. Bei abweichendem Inhalt zum selben Schlüssel liefert sie 409. Abweichende Gerätetypen mit unterschiedlichen Schlüsseln gehören zur fachlichen Prüfung und dürfen angenommen werden.

| HTTP-Ergebnis | Verhalten von SHES |
|---|---|
| 2xx | Vorgang aus der Warteschlange entfernen. Erst nach dauerhafter Annahme bestätigen. |
| 400, 409, 413, 422 | Ungültigen Vorgang aus der Warteschlange entfernen. Die persönliche Zuordnung bleibt erhalten. |
| Sonstige Antworten, Timeout oder Verbindungsfehler | Denselben Vorgang nach 30 Sekunden erneut versuchen, Wartezeit jeweils verdoppeln bis maximal eine Stunde. |

Der Client wertet nur den Statuscode aus. Antwortkörper klein halten (maximal 64 KiB). Vor Freischaltung mit der echten API insbesondere Duplikate nach Antwortverlust, Konflikte, Ratenbegrenzung und Fehlercodes prüfen.
