[CmdletBinding()]
param(
    [switch] $Online,
    [string[]] $PetDirectory = @()
)

# Run against the same published files that went into the universal installer.
# Both server fixtures and the application settings are private to the test.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$work = "$root/artifacts/universal"
$flags = @()
if ($Online) { $flags += '--online' }
foreach ($directory in $PetDirectory) {
    $resolved = (Resolve-Path -LiteralPath $directory).Path
    if (!(Test-Path -LiteralPath "$resolved/pet.json")) { throw "No pet.json in $resolved" }
    $flags += @('--pet-dir', $resolved)
}
foreach ($arch in 'x64', 'x86') {
    $source = "$work/payload/net40-$arch"
    $out = "$work/tests-$arch"
    if (!(Test-Path -LiteralPath "$source/Sputnik.exe")) { throw 'Run installer/Build-Universal.ps1 first' }
    $options = @('-c','Release','--nologo','-p:WindowsCompatibility=7-rtm',"-p:PlatformTarget=$arch",
        "-p:SputnikDirectory=$source","-p:BaseIntermediateOutputPath=$work/obj-test-$arch/",'-o',$out)
    & dotnet build "$PSScriptRoot/Check.csproj" @options
    if ($LASTEXITCODE) { throw "Compatibility test build failed for $arch" }
    foreach ($file in 'Sputnik.exe', 'Sputnik.Transport.exe') {
        if ((Get-FileHash "$out/$file").Hash -ne (Get-FileHash "$source/$file").Hash) {
            throw "Test harness uses a different $file ($arch)"
        }
    }
    $null = New-Item "$out/wwwroot/assets" -ItemType Directory -Force
    Copy-Item -Path "$source/wwwroot/assets/*.json" -Destination "$out/wwwroot/assets" -Force
    $null = New-Item "$out/wwwroot/assets/klyaksa" -ItemType Directory -Force
    foreach ($asset in Get-ChildItem "$source/wwwroot/assets/klyaksa/*.png" -File) {
        $dest = "$out/wwwroot/assets/klyaksa/" + $asset.Name
        if (!(Test-Path -LiteralPath $dest)) { $null = New-Item -ItemType HardLink -Path $dest -Target $asset.FullName }
        if ((Get-FileHash -LiteralPath $dest).Hash -ne (Get-FileHash -LiteralPath $asset.FullName).Hash) {
            throw "Test asset differs from the published pet ($arch)"
        }
    }
    & python "$PSScriptRoot/loopback.py" "$out/Sputnik.LegacyTests.exe" @flags
    if ($LASTEXITCODE) { throw "Compatibility checks failed for $arch" }
}
