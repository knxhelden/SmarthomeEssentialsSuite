# Smarthome Essentials Suite

Smarthome Essentials Suite is a Windows desktop application for managing smart home projects locally. The ETS importer reads topology, devices, product and application metadata, the building structure, group addresses, communication objects, their links and datapoint types. openHAB export is under development, and a graphical cabinet layout editor is planned.

Project documentation is written in English. See the [KNX data model](docs/knx-data-model.md) and the [Phase 2 acceptance checklist](docs/phase-2-acceptance.md).

## Development on Windows

- .NET 10 SDK as specified in `global.json` (tested with 10.0.401 and 10.0.405)
- Visual Studio with WinUI and MSIX tools to run the packaged app
- NuGet access for the initial package restore

Run `dotnet --list-sdks` to check that a 10.0 SDK is available. If you use a portable installation, first set `$env:DOTNET_ROOT` to the extracted SDK directory in your current PowerShell session and run `$env:PATH = "$env:DOTNET_ROOT;$env:PATH"`.

Run the following commands in PowerShell from the repository root. Release builds require additional ReadyToRun packages, so restore packages for the target configuration whenever you switch configurations.

```powershell
dotnet tool restore
dotnet restore KnxHelden.SHES.sln -p:Platform=x64 -p:Configuration=Debug
dotnet build KnxHelden.SHES.sln -m:1 -p:Platform=x64 -c Debug --no-restore
dotnet test KnxHelden.SHES.Tests -m:1 --no-restore
dotnet restore KnxHelden.SHES.sln -p:Platform=x64 -p:Configuration=Release
dotnet build KnxHelden.SHES.sln -m:1 -p:Platform=x64 -c Release --no-restore
```

Open the solution in Visual Studio, set `KnxHelden.SHES.App` as the startup project, and select Debug x64. Launch the app with the **KnxHelden.SHES.App (Package)** profile. The app uses WinUI 3 and local Windows package settings. Building the app alone does not install it.

## Database

At startup, the app creates a local SQLite database at `SHES\shes.db` in the Windows Documents folder or applies pending EF Core migrations. If you have existing projects, close the app and back up the entire SHES folder before the first launch. Upgrading an existing database requires its EF migration history. If the upgrade fails, keep the database and review the error message.

Each automated test uses its own in-memory SQLite database. The tests cover initial setup, upgrades from the original schema, write failures, project management, and the device view in the project tree.

After changing the model, generate and review a new migration. Replace `MyChange` with a descriptive name.

```powershell
dotnet build KnxHelden.SHES.Data -m:1
dotnet ef migrations add MyChange --project KnxHelden.SHES.Data --no-build
dotnet test KnxHelden.SHES.Tests -m:1
```

The design-time factory uses a temporary database. The app migrates the production database only at startup.

## Project structure

| Project | Responsibilities |
| --- | --- |
| App, Controls | WinUI interface, view models, and forms |
| Knx | [Standalone ETS archive reader and XML parser](docs/knx-data-model.md#standalone-ets-reader) |
| Services | Business logic, ETS mapping, persistence coordination, and Windows settings |
| Data | EF Core 10, SQLite, repositories, and migrations |
| Models, Shared | Data model, validation, and utilities with no WinUI dependency |
| Tests | MSTest coverage for the ETS reader, mapping and persistence |
