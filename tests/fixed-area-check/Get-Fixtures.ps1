$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$cache = Join-Path $root 'artifacts/fixed-area-check/packages'
New-Item $cache -ItemType Directory -Force | Out-Null
$catalog = Get-Content -Raw -LiteralPath (Join-Path $root 'PET/catalog.json') | ConvertFrom-Json
foreach ($id in 'cloth-ninja', 'hudi', 'kudryashka', 'black-haired-doll', 'quiet-ninja', 'sand-watchman-clean') {
    $pet = $catalog.pets | Where-Object id -eq $id
    $uri = "https://github.com/GamoffVad/Sputnik/releases/download/pets-2026-11-22/$id.pet"
    if ($pet.downloadUrl -ne $uri -or $pet.sha256 -notmatch '^[a-f0-9]{64}$') { throw "Invalid fixture entry for $id" }
    $dest = Join-Path $cache "$id.pet"
    if ((Test-Path -LiteralPath $dest) -and (Get-FileHash -LiteralPath $dest).Hash -eq $pet.sha256) { continue }
    Write-Host "Fetching $id.pet"
    $download = "$dest.download"
    Invoke-WebRequest -Uri $uri -OutFile $download -MaximumRetryCount 2 -RetryIntervalSec 5
    if ((Get-FileHash -LiteralPath $download).Hash -ne $pet.sha256) { throw "Unexpected checksum for $id" }
    Move-Item -LiteralPath $download -Destination $dest -Force
}
