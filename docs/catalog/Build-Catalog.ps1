#requires -Version 7.6
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][ValidateRange(2, 2147483647)][int]$CatalogVersion
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Output directory already exists.' }

function Read-CatalogSource([string]$Path, [string]$Schema) {
    $text = [IO.File]::ReadAllText($Path, [Text.UTF8Encoding]::new($false,$true))
    $options = [System.Text.Json.JsonDocumentOptions]::new()
    $options.AllowDuplicateProperties = $false
    [System.Text.Json.JsonDocument]::Parse($text, $options).Dispose()
    if (!(Test-Json -Json $text -SchemaFile (Join-Path $PSScriptRoot $Schema))) { throw "Invalid file $Path" }
    ConvertFrom-Json -InputObject $text -DateKind String -AsHashtable
}

$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$products = [Collections.Generic.List[object]]::new()
$files = Get-ChildItem -LiteralPath (Join-Path $SourceDirectory 'manufacturers') -File -Filter '*.json'
foreach ($file in ($files | Sort-Object Name)) {
    $data = Read-CatalogSource $file.FullName 'v2/products.schema.json'
    $owner = $null
    foreach ($item in $data.products) {
        $name = $item.manufacturerName.Trim() -replace '\s+', ' '
        $number = $item.orderNumber.Trim()
        $id = $name.ToUpperInvariant()
        if ($name -match '^M-[0-9A-F]{4}$' -or $name -as [guid] -or $name -in 'Demo GmbH','Test AG') {
            throw "Invalid manufacturer in $file"
        }
        if ($owner -and $id -cne $owner) { throw "Multiple manufacturers in $file" }
        $owner = $id
        if (!$seen.Add("$($id.Length)|$id$number")) { throw "Duplicate article $name / $number" }
        $products.Add([ordered]@{manufacturerName=$name; orderNumber=$number; deviceType=$item.deviceType})
    }
}
$rules = Read-CatalogSource (Join-Path $SourceDirectory 'recognition-rules.json') 'v1/recognition-rules.schema.json'
$ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$terms = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
if (!$rules.rules.Count) { throw 'No recognition rules.' }
foreach ($rule in $rules.rules) {
    if (!$ids.Add($rule.id)) { throw "Duplicate rule $($rule.id)" }
    foreach ($keyword in $rule.keywords) {
        $term = $keyword.ToLowerInvariant() -replace '[^\p{L}\p{N}]+',' '
        $key = "$($rule.specificity)|$($term.Trim())"
        if (!$term.Trim() -or ($terms.ContainsKey($key) -and $terms[$key] -cne $rule.deviceType)) {
            throw "Invalid or conflicting term $keyword"
        }
        $terms[$key] = $rule.deviceType
    }
}
$documents = [ordered]@{
    'products.json' = [ordered]@{schemaVersion=2; products=$products.ToArray()}
    'recognition-rules.json' = $rules
}
$metadata = [ordered]@{}
foreach ($name in $documents.Keys) {
    $doc = $documents[$name]
    $relative = "v$($doc.schemaVersion)/$name"
    $target = Join-Path $OutputDirectory $relative
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    [IO.File]::WriteAllText($target, ($doc | ConvertTo-Json -Depth 10).ReplaceLineEndings("`n") + "`n")
    $metadata[$name] = [ordered]@{
        schemaVersion = $doc.schemaVersion
        count = if ($name -eq 'products.json') { $products.Count } else { $rules.rules.Count }
        url = "https://shes.knx-helden.de/catalog/$relative"
        sha256 = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}
$manifest = [ordered]@{catalogVersion=$CatalogVersion; publishedAt=[DateTimeOffset]::UtcNow.ToString('o'); files=$metadata}
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'manifest.json'), ($manifest | ConvertTo-Json -Depth 5).ReplaceLineEndings("`n") + "`n")
