# Smarthome Essentials Suite

Windows-Desktopanwendung zur lokalen Verwaltung von Smart-Home-Projekten. Der ETS-Import verarbeitet Teile der Gebäudestruktur und Geräte. openHAB-Export und grafische Schrankplanung sind noch in Entwicklung bzw. Planung.

## Entwicklung unter Windows

- .NET 10 SDK gemäß `global.json` (getestet mit 10.0.401 und 10.0.405)
- Visual Studio mit WinUI- und MSIX-Werkzeugen zum Starten der verpackten App
- NuGet-Zugriff für die erste Wiederherstellung der Pakete

Mit `dotnet --list-sdks` prüfen, ob ein SDK der Reihe 10.0 verfügbar ist. Bei einer portablen Installation in PowerShell für die aktuelle Sitzung zuerst `$env:DOTNET_ROOT` auf das entpackte SDK-Verzeichnis setzen und `$env:PATH = "$env:DOTNET_ROOT;$env:PATH"` ausführen.

In PowerShell im Stammverzeichnis ausführen. Für Release werden zusätzliche ReadyToRun-Pakete benötigt. Daher bei einem Konfigurationswechsel mit der jeweiligen Konfiguration wiederherstellen.

```powershell
dotnet tool restore
dotnet restore KnxHelden.SHES.sln -p:Platform=x64 -p:Configuration=Debug
dotnet build KnxHelden.SHES.sln -m:1 -p:Platform=x64 -c Debug --no-restore
dotnet test KnxHelden.SHES.Tests -m:1 --no-restore
dotnet restore KnxHelden.SHES.sln -p:Platform=x64 -p:Configuration=Release
dotnet build KnxHelden.SHES.sln -m:1 -p:Platform=x64 -c Release --no-restore
```

In Visual Studio die Solution öffnen, `KnxHelden.SHES.App` als Startprojekt auswählen und mit dem Profil **KnxHelden.SHES.App (Package)** in Debug x64 starten. Die Anwendung nutzt WinUI 3 und die lokalen Windows-Paketeinstellungen. Ein Build allein installiert die App nicht.

## Datenbank

Beim Start legt die App im Windows-Dokumenteordner unter `SHES\shes.db` eine lokale SQLite-Datenbank an oder wendet ausstehende EF-Core-Migrationen an. Vor dem ersten Start mit bestehenden Projekten die Anwendung schließen und den vollständigen SHES-Ordner sichern. Das Upgrade setzt bei bestehenden Datenbanken die EF-Migrationshistorie voraus. Bei einem Fehler die Datenbank erhalten und die Fehlermeldung prüfen.

Die automatisierten Tests verwenden jeweils eine eigene SQLite-Datenbank im Arbeitsspeicher. Sie prüfen Ersteinrichtung, Upgrade vom ursprünglichen Schema, Schreibfehler, Projektverwaltung und die Gerätesicht im Projektbaum.

Nach einer Modelländerung eine neue Migration erzeugen und prüfen. `MeineAenderung` durch einen sprechenden Namen ersetzen.

```powershell
dotnet build KnxHelden.SHES.Data -m:1
dotnet ef migrations add MeineAenderung --project KnxHelden.SHES.Data --no-build
dotnet test KnxHelden.SHES.Tests -m:1
```

Die Design-Time-Factory verwendet eine flüchtige Datenbank. Die produktive Datenbank wird ausschließlich beim App-Start migriert.

## Projektstruktur

| Projekt | Aufgabe |
| --- | --- |
| App, Controls | WinUI-Oberfläche, ViewModels und Formulare |
| Services | Geschäftslogik, ETS-Import und Windows-Einstellungen |
| Data | EF Core 10, SQLite, Repositories und Migrationen |
| Models, Shared | Datenmodell, Validierungen und Hilfsfunktionen ohne WinUI |
| Tests | MSTest-Integrationstests für die Datenhaltung |
