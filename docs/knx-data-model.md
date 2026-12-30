# Central KNX data model for SHES

**Phase 2 implementation and target design**

## Device type selection

Each device has one type. Stored values 0–11 retain their original meaning.
Use the following distinctions when selecting a type in the structure view.

| Value | Type | Selection rule |
| --- | --- | --- |
| 12 | Power supply | Supplies bus power, including units with diagnostics. |
| 13 | Line / area coupler | Connects KNX lines or areas without routing over IP. |
| 14 | IP router | Routes KNX telegrams over IP, even if it also supports tunnelling. |
| 15 | IP interface | Provides KNX access over IP without routing. |
| 16 | DALI gateway | Connects KNX to DALI lighting devices. |
| 17 | Other gateway | Bridges KNX to another system without a dedicated gateway type. |
| 18 | Weather station | Provides weather measurements as its primary function. |
| 19 | Room temperature controller | Controls room temperature using a setpoint and measured temperature. A measurement-only device remains a sensor. |
| 20 | Logic module | Primarily processes logic rules. Auxiliary logic in an actuator does not change its type. |
| 21 | Multifunction actuator | Combines distinct actuator functions such as switching and shutter control. Multiple channels of one function retain the specific actuator type. |
| 22 | LED controller | Controls LED lighting channels, including RGBW. LED indicators are separate display devices. |
| 23 | Smoke alarm | Detects smoke and signals an alarm. |

## Implementation status for phases 2.1 through 2.10

The [KNX entities](../KnxHelden.SHES.Models/Entities/Knx/KnxEntities.cs), [value types](../KnxHelden.SHES.Models/Entities/Knx/KnxAddresses.cs) and [EF mapping](../KnxHelden.SHES.Data/KnxConfiguration.cs) implement the KNX core. Export profiles, full ETS reference resolution and cabinet connections remain planned. The importer creates participants from topology entries and assigns them to locations via device references. Device import also reads group ranges, numeric group addresses and instantiated communication objects. The reader resolves object attributes from the instance, application reference and base definition in that order. It supports numeric module offsets. Missing object numbers generate a warning and the object is skipped. Dynamic text placeholders remain as supplied by the manufacturer.

If multiple references on one participant resolve to the same object number, SHES keeps each instance with its original number, local GUID and links.

The reader resolves short and full group address IDs within each installation. It preserves link order and treats the first Links entry as the sending address. Legacy Send and Receive elements carry the direction explicitly. Object and address DPT lists are independent. Missing types remain unset. The project repository reuses the shared DPT catalog by main number and optional subtype when saving a new project.

### ETS building functions

Structure import maps each `Space/Function` to a [BuildingFunction](../KnxHelden.SHES.Models/Entities/Knx/BuildingFunction.cs) with a location and initial status `Suggested`. Each installation shares one `KnxFunctionType` per referenced ETS type ID. The display name comes from `knx_master.xml`. Unknown types use the custom kind. Only the local reimport mapping retains the source ID.

With device import enabled, each distinct role and address pair becomes a binding. Read the DPT candidates through `binding.GroupAddress.DatapointTypes`. A missing role falls back to the reference name, then `Unspecified`. Unresolved addresses produce warnings. The importer leaves read permissions and write targets for review.

When updating an older import, the same archive can supply functions missing from its original manifest. Reimport keeps local name and location changes and approval status. Filter out functions and bindings with `EtsInactive` when generating addresses. Their IDs remain available if the source entries return.

### Updating an existing project

Select the update action on the existing project. [KnxReimport](../KnxHelden.SHES.Services/Knx/KnxReimport.cs) compares a complete export to the accepted source and shows changes before writing. Each KnxImportRun records the local project GUID and source name, SHA-256, UTC timestamp, schema version, warning count, summary and a manifest of identities and fingerprints. Neither archive contents nor passwords are needed to reopen the project.

The service checks the preview again in a transaction. Identical full archives require no action. Different source IDs, ambiguous identities, incomplete references, unsafe address reuse and conflicting hardware identities block updates. Correct conflicts in ETS or import a separate project. Missing records retain their local identity for possible recovery.

An older project must have a verified project mapping before reimport. A project number or matching names cannot establish the source. Local names and placement are preserved when they differ from the previous source baseline.

See the [acceptance checklist](phase-2-acceptance.md) for a manual test sequence.

### Local reimport mappings

[EtsImportMapping](../KnxHelden.SHES.Data/EtsImportMapping.cs) links an imported object's SHES GUID to its source identity. The initial import creates the project mapping. For existing projects the migration obtains the source ID from import history. Project numbers alone never establish an ETS origin.

| Scope | Identities |
| --- | --- |
| Project | Source project, installations, products, applications and installation-qualified space keys |
| Installation | Areas, participants, group ranges, addresses, function types and functions |
| Area or line | Lines or segments respectively |
| Participant | Channels and communication objects |

The primary source key takes precedence. New participants use the device instance ID. An additional unique ID, when present, guards against device replacement. Topology objects may use a PUID if the external ID is absent. Key kinds distinguish these namespaces. Topology numbers, device-to-participant links, additional addresses, associations and function bindings already have local fields or relationships from which their revision keys can be derived. The migration does not copy composite manifest paths, names or fingerprints into extra mapping rows.

The mapper resolves references in memory. Product variants and application links use local identifiers. The importer saves mappings, project changes and the revision together. Each new manifest uses local GUIDs and includes a checksum over the project mappings. Preview checks the source, mappings and manifest before comparing file hashes. Apply repeats the checks in a transaction. Missing or inconsistent mappings block the update, including on identical files.

Retiring a record preserves its mapping. Deleting a project removes its mappings. Removing the mappings leaves the project intact. A project with missing mappings remains editable but cannot be reimported.

### Identity boundary

Only the ETS importer and reimport service read or write mapping records. Database configuration and migrations define their storage and deletion behavior. Project repositories, device type detection, catalogs, exports and UI queries operate on local data. Manual projects require no mappings.

- Participants reference a local product GUID and a list of application GUIDs. Program keys select a variant within the local product snapshot.
- Installations use the local line GUID. Functions use a local type definition and standard function kind. Group addresses, physical addresses and datapoint types retain their KNX values.
- The upgrade resolves legacy references before dropping their columns and indexes. Older revision paths are replaced with local GUIDs. The migration keeps the set of mapping GUIDs for checking those revisions. New revisions use the mapping checksum.
- Old catalog rules with ambiguous manufacturers remain pending under local review keys. The review dialog identifies an article by its order number. Old external backup files require explicit manufacturer resolution.

The upgrade is one-way. Back up the database before upgrading. Restore the backup with the previous build if a downgrade is needed. See [integration tests](../KnxHelden.SHES.Tests/LocalProjectIdentityTests.cs) for the direct upgrade and restart checks.

### Standalone ETS reader

[KnxHelden.SHES.Knx](../KnxHelden.SHES.Knx/) targets .NET 10 and only references SharpZipLib. It has no project references. The same reader can process independent archives concurrently. Each read builds its own product and device indexes and returns an in-memory snapshot. No project data is written to disk by the reader.

```csharp
using KnxHelden.SHES.Knx;

static async Task<EtsProject> ReadProjectAsync(string path, string? password, CancellationToken token)
{
    var reader = new EtsProjectReader();
    var options = new EtsImportOptions(ImportStructure: true, ImportDevices: true);
    return await reader.ReadAsync(path, options, password, token);
}
```

- Call `IsProtectedAsync(path, token)` before prompting for a password. For a seekable stream, use `Read(stream, options, password, token)`. The caller owns the stream.
- Read `EtsProject.Warnings` for issue codes and source references. An unknown space stays in the tree. The first valid location reference wins. Devices without a location stay at the project root. With structure disabled, all imported devices stay at that root.
- `EtsImportException.Error` distinguishes malformed archives, incompatible XML, missing project data, duplicate addresses, password issues and import limits. File system errors and cancellation propagate separately. Do not log passwords or archive contents.
- The [mapper](../KnxHelden.SHES.Services/Knx/KnxProjectMapper.cs) creates the SHES entity graph. The [service](../KnxHelden.SHES.Services/Knx/KnxImportService.cs) checks for an existing project name and writes the graph in one repository call. The app displays localized error messages and warning counts.
- The reader handles one project with numbered installation documents, optional manufacturer files, and project metadata. Metadata-only mode skips the numbered documents. One nested project ZIP is supported. Extraction is limited to 128 MiB per entry, 512 MiB total including the inner ZIP, and 128 levels of spaces. XML document type declarations are rejected.
- The [reader tests](../KnxHelden.SHES.Tests/EtsProjectReaderTests.cs) construct synthetic archives, including encrypted schema 20 and 21 fixtures. No customer archives or credentials belong in the repository.

### Topology, devices and product data

The [topology reader](../KnxHelden.SHES.Knx/EtsTopologyParser.cs) reads areas, lines and segments even when they have no devices. The [KNX project schema](https://support.knx.org/hc/en-us/article_attachments/17389755651474#page=40) describes the segment and device layouts. Older devices can sit directly under a line. Each segment retains its own medium, domain address and ETS identifiers. If the line has no explicit medium, the mapper uses segment 0 for the line summary.

Use `project.Installations` when resolving references. The flat `Devices` and `Spaces` collections are convenient for counts, but device IDs and addresses can repeat across installations. Each numbered document normally identifies one installation. For several installations in one document, SHES requires distinct identifiers. A device in `UnassignedDevices` can still belong to a room. A device on a line can exist without a room.

| Input | Result |
|---|---|
| `knx_master.xml` | Manufacturer names and medium names indexed by ETS reference |
| `Hardware.xml` | Hardware revision, hardware serial number, bus current, capabilities, products, order numbers, rail mounting, width in millimetres, product translations and hardware-to-program links |
| `Catalog.xml` | Catalog variants grouped by product reference |
| Manufacturer application XML | Application ID, name, number, version, program type and mask version. The reader streams the XML and indexes communication object definitions, references and numeric module arguments. |
| Device instance | Device serial number, name, comments, description, identifiers, installation hints, download state, channel references, additional addresses and selected hardware program |

The [mapper](../KnxHelden.SHES.Services/Knx/KnxProjectMapper.cs) persists a product and application snapshot per project. Devices sharing a product reference share a product record. The selected hardware program determines which application IDs are linked to a participant. If the reference is absent and only one variant exists, SHES uses that variant. Ambiguous choices and missing references produce warnings. Hardware serial numbers remain separate from individual device serial numbers. Width is preserved in millimetres. SHES does not guess rail units, actuator classes, or physical wiring from product text.

Manufacturers are shared across projects. The mapper resolves names and aliases without regard to case or repeated whitespace. Ambiguous names require review. Personal rules reference the local manufacturer GUID and the literal order number. Official products and personal backups use the canonical manufacturer name and order number. Legacy ETS manufacturer references remain available for converting older backups.

Each installation has its own address space. A duplicate primary or assigned additional address on the same line stops the import, including collisions across segments. An additional address with no number is retained as parked. Security keys, device images and programming payloads are outside the import model.

The [topology tests](../KnxHelden.SHES.Tests/EtsTopologyTests.cs) cover the SQLite round trip and upgrade from the previous schema. A separate local compatibility check read five unprotected [XKNX fixtures](https://github.com/XKNX/xknxproject/tree/main/test/resources) covering schema versions 11, 20 and 22. The two schema 22 samples had empty lines. Synthetic fixtures cover devices on segments. No external files or network access are required for the test suite.

### Upgrading an existing database

Close SHES and back up the entire SHES data directory before launching the upgraded app. The topology upgrade adds segments, auxiliary addresses, catalog tables and application references. Existing projects keep their devices and links. Source information missing from old imports cannot be reconstructed by this migration. The initial KNX migrations rebuild the SQLite project tree and seed six common datapoint types. Restore the backup to return to the earlier schema. Downgrading the KNX core would discard associations and is blocked.

- `Project.Items` contains all project items. Filter by `ParentId == null` for roots or use `OfType<Building>()` for buildings. Existing item IDs and parent links are preserved.
- The migration derives ownership from root buildings. Orphans, cycles, conflicting building assignments or broken foreign keys stop the upgrade. Repair the source hierarchy before retrying. Do not assign items based on customer names.
- One installation is created per existing project. Only devices with `BusType.Knx` become participants. Unresolved devices keep their original, read-only topology fields. If several devices claim the same address within an installation, none is assigned that participant number. The same address can be used in different installations.
- When importing a new project, a duplicate physical address stops the import. The legacy migration retains conflicting rows so existing device documentation survives.
- Use `Database.MigrateAsync()` for SQLite setup. The migration installs cycle prevention triggers for both trees. Recreate these triggers if a later migration rebuilds either table.

Run this read-only query on an upgraded database to review address issues. The numeric codes mean incomplete (1), invalid (2) or duplicate (3).

```sql
SELECT p.Name AS Project, i.Name AS Device, k.DeviceId, k.AddressIssue,
       d.KnxTopologyArea, d.KnxTopologyLine, d.KnxTopologyAddress
FROM KnxParticipants AS k
JOIN Projects AS p ON p.Id = k.ProjectId
JOIN ProjectItems AS i ON i.Id = k.DeviceId
JOIN Devices AS d ON d.Id = k.DeviceId
WHERE k.AddressIssue <> 0
ORDER BY p.Name, i.Name;
```

### Data types

`KnxIndividualAddress` handles physical addresses. `KnxGroupAddressValue` stores a nonzero numeric address independently of its display format. `KnxDptId` accepts bare main numbers, dotted codes and ETS identifiers such as `DPT-1` and `DPST-1-1`. The catalog is extensible. Resolve existing entries by main number and optional subtype before adding new ones. A missing subtype is distinct from zero.

## Historical design notes (not current requirements)

The numbered sections below describe the longer-term architecture, including planned extensions beyond the current implementation.

## 1. Core design decision

SHES maintains a shared directory of devices, locations, and functions for each project. ETS supplies the KNX configuration. The integrator specifies what each device does, where it is mounted, and how to export the configuration. All views use stable IDs to access the same objects.

“Which output switches this light, and how can I reach it on the bus?” Answering this question requires two independent links. The room function references both the physical output and its KNX signals. A temperature reading, for example, needs no switching contact. A spare output has no assigned function yet.

### Worked example

A push button and a switch actuator control the living room ceiling light. The same actuator also supplies the kitchen light.

| View | Example |
|---|---|
| Mounting | Equipment room → UV01 → rail 3 → starting at module 7, 8 modules wide → device A12 |
| KNX | A12 → participant 1.1.23 → application channel A → objects 10 and 11 |
| Output | A12 → physical output A → living room ceiling light |
| Control | Object 3 on push button 1.1.5 sends to 1/1/1. Actuator object 10 listens on 1/1/1 and on 0/0/1 for the central off command. |
| Feedback | Actuator object 11 sends to 1/1/2. The push button can use this address for its LED. |
| Function | Living room → ceiling light → switch command 1/1/1 and switch state 1/1/2, both DPT 1.001 |
| openHAB | A Switch Item with the stable identifier `GF_LivingRoom_CeilingLight` and a linked KNX Channel |
| Additional output | Output B on the same actuator A12 → kitchen light with its own group addresses and Item |

The central address remains associated with the communication object. SHES does not automatically use it for the light’s individual command or feedback. The KNX association alone cannot establish how the light is wired.

## 2. Relationships

The diagram shows the core model. Each relationship with a distinct meaning has its own mapping table. The cardinalities indicate how many instances can participate in each relationship.

```mermaid
erDiagram
    Project ||--o{ ProjectItem : contains
    Project ||--o{ KnxInstallation : has
    ProjectItem ||--o| Device : specializes_as
    ProjectItem ||--o| Cabinet : specializes_as
    Cabinet ||--o{ Rail : contains
    Rail ||--o{ Placement : accommodates
    Device ||--o| Placement : has
    Device ||--o{ DevicePort : has
    Device ||--o{ KnxParticipant : has
    KnxInstallation ||--o{ KnxParticipant : contains
    KnxInstallation ||--o{ KnxGroupAddress : defines
    KnxParticipant ||--o{ KnxComObject : owns
    KnxComObject ||--o{ KnxAssociation : participates_in
    KnxGroupAddress ||--o{ KnxAssociation : participates_in
    Project ||--o{ BuildingFunction : manages
    BuildingFunction ||--o{ FunctionSignal : requires
    FunctionSignal ||--o{ KnxSignalBinding : uses
    KnxGroupAddress ||--o{ KnxSignalBinding : supports
    DevicePort ||--o{ FunctionPort : participates_in
    BuildingFunction ||--o{ FunctionPort : uses
    BuildingFunction ||--o{ OpenHabMapping : exports_via
```

## 3. Entities and rules

Use the existing `EntityBase.Id` as the local GUID for every entity that needs a persistent reference. A composite key suffices for simple mappings. Each mapping must stay within one project. A KNX object and its associated group address must also belong to the same installation. Enforce these boundaries with composite foreign keys, using alternate keys such as `(ProjectId, Id)` where necessary. Specify delete behavior explicitly for SQLite.

### Projects and locations

- `Project` defines the scope of each customer’s data. A project can contain multiple KNX installations. The first ETS import creates one by default.
- `ProjectItem` remains the base of the location tree. Move `ProjectId` to this base class so queries can also find devices without a room assignment. `ParentId` is optional. Prevent cycles and references to parents in other projects.
- `Device` represents an individual device. The manufacturer and order number identify the product. The equipment tag identifies the instance within the project, distinguishing otherwise identical actuators. A future product catalog can link to devices through `ProductId`.
- Preserve the ETS location as a source reference. The manually confirmed mounting location determines where the device is installed. SHES shows any discrepancy. Moving or deleting a room in the project tree must never cascade into deletion of device documentation.

### KNX and ETS

| Entity | Key fields and rules |
|---|---|
| `KnxInstallation` | `ProjectId`, name, address format, and external installation reference. Compare addresses only within an installation. |
| `KnxArea`, `KnxLine` | Areas belong to installations and lines to areas. Both have a number and a name. Store the medium on the line. Preserve segments separately when needed. |
| `KnxParticipant` | `InstallationId`, `DeviceId`, optional `LineId`, participant number, and product and application references. Derive the individual address from the area, line, and participant number. Allow devices without an address. |
| `KnxChannel` | Optional logical channel in the device application with a source reference and label. Do not assume a fixed relay assignment. |
| `KnxComObject` | Object instance on a participant with an optional channel assignment, object number, name, function text, bit length, and flags for communication, read, write, transmit, update, and read on initialization. Leave unknown values unset. |
| `KnxGroupRange` | Nested group range with a name, parent range, sort order, and optional bounds. |
| `KnxGroupAddress` | `InstallationId`, optional group range, 16-bit numeric value stored as a SQLite integer, name, and description. Each value must be unique within its installation. Flag 0 as reserved. |
| `KnxAssociation` | Object and group address pair, sort order, and an indicator for the sending address. Each pair must be unique. Allow at most one confirmed sending address per object. Interpret object flags and the sending address independently. |
| `KnxDpt` | Main type and optional subtype, for example 1 and 1.001. Keep source values for the object and address separate. Use mappings to allow multiple candidates. Preserve unrecognized raw values in the import report. |

**Address formats.** Calculate a three-level address as `(mainGroup << 11) | (middleGroup << 8) | subGroup`. Thus `1/1/1`, `1/257`, and `2305` represent the same value. The installation determines the format. The importer must also support free-level group structures in existing projects. The numeric address can change, so it cannot serve as a persistent identifier.

**Datapoint types (DPTs).** Bit length alone leaves the meaning unresolved. Two 1-bit objects could represent switching and up/down movement respectively. SHES checks that the length, DPT, and role are compatible and displays conflicts in ETS data. Manual export decisions leave the raw ETS data intact.

### Functions and signals

| Entity | Purpose |
|---|---|
| `BuildingFunction` | A function with `ProjectId`, name, type, optional primary location, and approval status. Use `FunctionLocation` for additional rooms or zones. Central functions can exist without a room. |
| `FunctionSignal` | A role within a function, such as `SwitchCommand`, `SwitchState`, `BrightnessCommand`, `BrightnessState`, `RelativeDim`, or `Temperature`. The combination of role and instance key must be unique within the function. |
| `KnxSignalBinding` | Signal, group address, use as a command target or listening address, optional supporting communication object, selected DPT, and read permission. If an object is specified, the corresponding association must exist. |
| `FunctionPort` | Links a function to a device port and specifies its role, such as output, input, or sensor. Each port can serve multiple functions, and each function can use multiple ports. |

A simple switch command requires exactly one approved target. State feedback is optional. A function can listen on multiple addresses. Command and state remain separate roles even when they share an address. Scenes can later include a parameter such as the scene number.

Automatic detection explains each suggestion, for example by citing a shared application channel, compatible DPTs, and matching object descriptions. The integrator confirms, corrects, or rejects each suggestion. Similar names or adjacent addresses alone are insufficient. Running detection again preserves confirmed mappings.

## 4. Using the model for openHAB and cabinet layout

### openHAB

A future generator will use a dedicated query to read an approved project revision. It will receive the function, location, signal roles, specific DPTs, and group addresses. The export profile defines the mapping to Bridge, Thing, Channel, and Item. Neither the ETS importer nor the device catalog generates openHAB configuration text.

- `OpenHabProfile` stores the target version, Bridge reference, and naming rules for each project. Keep credentials outside the data model.
- `OpenHabMapping` stores stable Item and Channel identifiers for each combination of profile, function, and output purpose. Labels can change. Assign new identifiers only on explicit renaming. Check uniqueness within the relevant target scope.
- In the example, the binding gets a Switch with command address `1/1/1` and state address `1/1/2`. Enable a startup read only when the address is known to be readable and the integrator has approved the read. An ETS object’s sending address alone does not determine the openHAB command target.
- If a required signal is missing, a target is ambiguous, or the DPT is unresolved, defer the affected output and record the reason. Other functions remain eligible for export. The export report lists skipped entries and changes since the previous export.

### Electrical cabinets

- `DevicePort` represents a physical connection point or output with a stable key unique within the device, a label, and a type. Store terminal designations separately. A physical output can map to multiple logical application channels through `PortChannel`.
- `Cabinet → Rail → Placement` describes where a device is mounted. The first editor supports one active placement per device. Store rail capacity, start position, and width as integer subdivisions, for example 100 units per module. Never round an unknown width or allocate zero space for it. Check for overlaps and overhangs before saving.
- `Circuit`, `Terminal`, and `Connection` will later represent circuits, terminals, and physical connections. A KNX command alone cannot establish that a wire connects two points. Changing a group address preserves the mounting location, circuit, and wiring.
- Network cabinets can reuse devices and ports. Rack units and patch connections require their own rules. A network cabinet editor is outside the scope of Phase 2.

## 5. Repeated imports that preserve manual work

### Data sources and ownership

| Data | Owner | Behavior on subsequent imports |
|---|---|---|
| Topology, object flags, KNX addresses, ETS text | ETS | Show differences and apply changes after approval |
| Suggested functions | SHES | Recalculate suggestions while respecting previous confirmations and rejections |
| Display name, location of use, equipment tag, mounting, wiring | Integrator | Preserve local values and show discrepancies with the source |
| Export identifiers and manual signal bindings | Integrator / export profile | Preserve and validate against updated ETS data |

For editable ETS names, store separate values such as `SourceName` and `DisplayNameOverride`. Use the manual override when present and fall back to the source name otherwise. Users can clear individual overrides.

### Import workflow

1. **Read.** Parse the archive into a fresh, isolated snapshot. Leave the database untouched during parsing. Keep passwords and keys out of reports and logs.
2. **Identify.** `ImportSource` links a user-confirmed ETS source to a SHES project. `ImportRun` records the schema, timestamp, file checksum, selected sections, and result. The checksum detects identical files. It cannot establish whether two files describe the same project.
3. **Match.** For each source type, maintain a unique reference composed of the source, installation, object type, required parent context, and external ID. Preserve local GUIDs. If ETS regenerates or reuses IDs, present candidate matches for review. A project name, individual address, or product number alone is insufficient to confirm a match.
4. **Compare.** Compare the last accepted source snapshot, the new import, and local decisions. Preview entries as `new`, `changed`, `unchanged`, `missing`, or `conflict`. A skipped section or parsing error must never trigger deletion.
5. **Apply.** After approval, verify that the project revision still matches the preview before writing changes and references in a single SQLite transaction. Roll back the entire transaction on failure. Initially mark missing objects as inactive and flag affected bindings for review.
6. **Review.** Produce an import report with counts by type, unresolved references, and affected functions. Canceling an import leaves both active data and the last accepted source snapshot unchanged.

**Example of a subsequent import.** ETS changes the state address from `1/1/2` to `1/1/12` while the confirmed source identity stays the same. The local group address ID remains stable. The export comparison shows only the change in listening address. The Item name, A12, output A, and mounting location stay the same. If a replacement device uses the same individual address, the integrator must review whether to carry over the port assignments.

## 6. Migrating from the current implementation

1. Add the new types to `KnxHelden.SHES.Models`. Keep `Project`, `Device`, `Cabinet`, and the existing device types. Use `Channels` and `ChannelNames` only to suggest ports. A channel count cannot establish a confirmed assignment.
2. Create additive EF migrations in `KnxHelden.SHES.Data`. Determine project membership from existing buildings and parent chains. If the migration encounters orphaned items or cycles, stop with a diagnostic message before making any field mandatory. When moving `Building.ProjectId` to `ProjectItem`, copy and verify the values first.
3. Move existing KNX devices with unambiguous topology into one default installation per project. Leave incomplete addresses unresolved. Resolve duplicates before creating the unique index. Treat `KnxTopologyArea/Line/Address` as read-only legacy data during the transition. Remove it only after verifying the UI migration. Maintain a single editable source of addresses.
4. Split `KnxImportService.ImportProjectAsync` into archive reading, reference resolution, comparison, and application of changes. Test the parsing and comparison logic in a new .NET 10 project, `KnxHelden.SHES.Knx`, without WinUI, EF, or localized messages. The existing service coordinates the UI and persistence.
5. First build a view that lets users follow “Group address → communication objects → participants”. Then add suggestions for switching with optional feedback and support manual port assignment. Export and the graphical editor each have their own later phase.

## 7. Acceptance criteria for the first end-to-end implementation

| Test case | Expected result |
|---|---|
| Import the same data twice, then import another customer’s project | No duplicates or cross-project links |
| One actuator, two rooms, two outputs | One device record, one placement, and two distinct functions |
| One object with both a dedicated and a central group address | Both associations and the sending address assignment remain intact |
| Change the address format | Numeric value and existing bindings remain unchanged |
| Unknown DPT, ambiguous state feedback, or missing reference | Diagnostics identify the source, and export requires explicit approval |
| Rename, change an address, or replace a device | Local identity remains stable for a clear source match. Uncertain reuse triggers a conflict. |
| Partial import, cancellation, or write failure | No unintended deactivation or partially applied project changes |
| Migrate an existing SHES project | Project tree, IDs, devices, order numbers, and mounting details remain intact |

Start testing with small synthetic XML samples and in-memory SQLite databases. Before release, compare anonymized real-world ETS exports from different schema versions and two successive revisions of the same project. In particular, verify that ETS references remain stable and check whether the exports include channel information.

## Technical references

- [KNX Association – Group Address & Style](https://support.knx.org/hc/en-us/articles/115001825344-Group-Address-Style) describes group address formats.
- [KNX Association – Group Object](https://support.knx.org/hc/en-us/articles/360008521939-Group-Object) documents object flags, address associations, and the sending address.
- [openHAB – KNX Binding](https://www.openhab.org/addons/bindings/knx/) explains the primary address, additional listening addresses, read behavior, and DPT mapping.
