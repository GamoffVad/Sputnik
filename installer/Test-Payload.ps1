[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDir,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][ValidateSet('modern-x64', 'legacy-x64', 'legacy-x86', 'net461-x64', 'net461-x86', 'net462-x64', 'net462-x86')][string]$Target
)
$ErrorActionPreference = 'Stop'
$payload = (Resolve-Path -LiteralPath $PublishDir).Path
function Require-File([string]$Name) {
    $path = Join-Path $payload $Name
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) { throw "Missing or empty payload file: $Name" }
    return $path
}
$exe = Require-File 'Sputnik.exe'
$binary = [IO.File]::ReadAllBytes($exe)
$pe = [BitConverter]::ToInt32($binary, 0x3c)
if ([BitConverter]::ToUInt32($binary, $pe) -ne 0x4550) { throw 'Invalid PE executable' }
$machine = [BitConverter]::ToUInt16($binary, $pe + 4)
$expected = if ($Target.EndsWith('-x86')) { 0x14c } else { 0x8664 }
if ($machine -ne $expected) { throw "Wrong executable architecture: $machine, expected $expected" }
$assembly = if ($Target -eq 'modern-x64') { Require-File 'Sputnik.dll' } else { $exe }
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly)
$expectedFileVersion = if ($Version -match '^\d+\.\d+\.\d+$') { "$Version.0" } else { $Version }
if ($info.FileVersion -ne $expectedFileVersion -or $info.ProductVersion -notmatch ('^' + [regex]::Escape($Version) + '(\+|$)')) {
    throw "Wrong application version: $($info.FileVersion) / $($info.ProductVersion)"
}
if ($Target -eq 'modern-x64') {
    foreach ($name in @('coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll', 'PresentationFramework.dll', 'Sputnik.deps.json')) { $null = Require-File $name }
    $config = Get-Content -Raw -LiteralPath (Require-File 'Sputnik.runtimeconfig.json') | ConvertFrom-Json
    if (@($config.runtimeOptions.includedFrameworks).Count -ne 2 -or $config.runtimeOptions.framework -or $config.runtimeOptions.frameworks) {
        throw 'Modern payload is not self-contained'
    }
} else {
    $config = [xml](Get-Content -Raw -LiteralPath (Require-File 'Sputnik.exe.config'))
    $runtime = switch ($Target.Split('-')[0]) {
        'net461' { '4.6.1' }
        'net462' { '4.6.2' }
        'legacy' { '4.8' }
    }
    if ($config.configuration.startup.supportedRuntime.sku -ne ".NETFramework,Version=v$runtime") { throw "Expected .NET Framework $runtime" }
    if ($runtime -ne '4.8') { $null = Require-File 'System.ValueTuple.dll' }
    if ($runtime -eq '4.6.1') { $null = Require-File 'netstandard.dll' }
    foreach ($name in @('System.Text.Json.dll', 'System.Net.Http.Json.dll', 'System.Memory.dll', 'Microsoft.Bcl.AsyncInterfaces.dll')) { $null = Require-File $name }
    if (Test-Path -LiteralPath (Join-Path $payload 'coreclr.dll')) { throw 'Legacy payload contains modern runtime files' }
}
if (Get-ChildItem -LiteralPath $payload -File -Filter '*WebView2*') { throw 'Obsolete WebView2 dependency in payload' }
foreach ($name in @('SharpVectors.Core.dll','SharpVectors.Dom.dll','SharpVectors.Model.dll','SharpVectors.Css.dll','SharpVectors.Rendering.Wpf.dll','SharpVectors.Converters.Wpf.dll')) { $null = Require-File $name }
$pets = @(Get-Content -Raw -LiteralPath (Require-File 'wwwroot/assets/pets.json') | ConvertFrom-Json)
if ($pets.Count -ne 1 -or $pets[0].id -ne 'klyaksa') { throw 'Only Klyaksa may be bundled' }
$assetCount = 0
foreach ($pet in $pets) {
    foreach ($clip in $pet.animations) {
        $files = if ($clip.sheets) { @($clip.sheets.file) } else { @($clip.file) }
        foreach ($file in $files) {
            $asset = [IO.Path]::GetFullPath((Join-Path $payload "wwwroot/$file"))
            if (!$asset.StartsWith($payload + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw "Asset escapes payload: $file" }
            $null = Require-File "wwwroot/$file"
            $assetCount++
        }
    }
}
if ($assetCount -ne 8 -or @(Get-ChildItem -LiteralPath (Join-Path $payload 'wwwroot/assets') -Recurse -File -Filter '*.png').Count -ne 8) { throw 'Unexpected bundled pet assets' }
[pscustomobject]@{ Target=$Target; Version=$info.FileVersion; Pets=$pets.Count; AnimationAssets=$assetCount; ApplicationSHA256=(Get-FileHash -LiteralPath $assembly).Hash }
