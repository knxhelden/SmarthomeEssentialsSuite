#requires -Version 7.6
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][int]$CatalogVersion
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Classify the German product label. The order number keeps its internal spacing.
function Get-ProductType([string]$Label) {
    switch -Regex ($Label) {
        '^(Schaltaktor.*Jalousieaktor|Jal(ousie|\.)-/Schaltaktor|Kombiaktor|Universalaktor)' { return 'MultifunctionActuator' }
        '^(Mehrfachschaltaktor|Schaltaktor\b|Schaltktor\b)' { return 'SwitchingActuator' }
        '^(Universal-|Tronic )?Dimmaktor\b' { return 'DimmingActuator' }
        '^(Jalousieaktor|Rollladenaktor)\b' { return 'BlindActuator' }
        '^Heizungsaktor\b' { return 'HeatingActuator' }
        '^Analog-?aktor\b' { return 'AnalogActuator' }
        '^(Binäreingang|Tasterinterface|(?:Universal-)?Tasterschnittstelle)\b' { return 'BinaryInput' }
        '^(?:RGBW? )?LED Controller\b' { return 'LedController' }
        '^(?:RF )?(?:Glas|Jalousie)?taster\b|^(?:RF |Multifunktions)?Tastsensor\b' { return 'Switch' }
        '^(?:Glas|Mini |Kombi-)?(?:Präsenzmelder|Päsenzmelder|Bewegungsmelder)\b' { return 'MotionDetector' }
        '^(?:Glas )?Raumtemperaturregler\b' { return 'RoomTemperatureController' }
        '^Wetterstation\b' { return 'WeatherStation' }
        '^(?:Regen|Leckage|Helligkeits|Temperatur|Raumtemperatur|Sonnen|CO2-)sensor\b' { return 'OtherSensor' }
        '^(?:Redundante )?(?:Bus)?Spannungsversorgung\b' { return 'PowerSupply' }
        '^(?:Bereichs-/Linien|Linien-/Segment|Linien)koppler\b' { return 'LineAreaCoupler' }
        '^IP[ -]Router\b' { return 'IpRouter' }
        '^IP[ -](Interface|Schnittstelle)\b' { return 'IpInterface' }
        '^DALI[ -]?(Control|Gateway)' { return 'DaliGateway' }
        '^(Modbus Gateway|Gateway for )' { return 'OtherGateway' }
        '^Logikmodul\b' { return 'LogicModule' }
        '^Touch Panel VisuControl' { return 'Visualization' }
    }
}

$work = [IO.Directory]::CreateTempSubdirectory('shes-ets-')
$zip = $null
try {
    if (Test-Path -LiteralPath $Source -PathType Leaf) {
        $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Source).Path)
    }
    $folder = $work.CreateSubdirectory('manufacturers')
    foreach ($id in 8, 131) {
        $path = "IndexFiles/$id.idx"
        if ($zip) {
            $reader = [IO.StreamReader]::new($zip.GetEntry($path).Open())
            try { $json = $reader.ReadToEnd() } finally { $reader.Dispose() }
        } else {
            $json = Get-Content -LiteralPath (Join-Path $Source $path) -Raw -Encoding utf8
        }
        $index = ConvertFrom-Json -InputObject $json -DateKind String
        if ($index.ManufacturerId -ne $id) { throw "Unexpected manufacturer in $path" }
        $products = @(foreach ($group in ($index.Entries | Group-Object { $_.OrderNumber.Trim() } -CaseSensitive | Sort-Object Name)) {
            $types = @(foreach ($entry in $group.Group) {
                $translation = $entry.Translations | Where-Object Language -eq 'de-DE' | Select-Object -First 1
                $label = if ($translation) { $translation.Translation.ProductText } else { $entry.ProductName }
                $label = $label -replace ('^' + [regex]::Escape($entry.OrderNumber) + '\s*'), ''
                Get-ProductType ($label.Trim() -replace '^KNX[ /]', '' -replace '^RF\+ (Funk )?', '')
            })
            if ($types.Count -ne $group.Count -or @($types | Select-Object -Unique).Count -ne 1) { continue }
            [ordered]@{manufacturerName=$index.ManufacturerName; orderNumber=$group.Name; deviceType=$types[0]}
        })
        if (!$products.Count) { throw "No classified products in $path" }
        Write-Host "$($index.ManufacturerName) ($($index.Version)) $($products.Count) products"
        @{schemaVersion=2; products=$products} | ConvertTo-Json -Depth 5 |
            Set-Content -LiteralPath (Join-Path $folder.FullName "$id.json") -Encoding utf8NoBOM
    }
    Copy-Item -LiteralPath "$PSScriptRoot/../../KnxHelden.SHES.Services/Knx/Catalog/v1/recognition-rules.json" -Destination $work.FullName
    & "$PSScriptRoot/Build-Catalog.ps1" -SourceDirectory $work.FullName -OutputDirectory $OutputDirectory -CatalogVersion $CatalogVersion
} finally {
    if ($zip) { $zip.Dispose() }
    $work.Delete($true)
}
