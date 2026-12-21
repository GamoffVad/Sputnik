[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?$')]
    [string] $Version,
    [Parameter(Mandatory)]
    [string] $Compiler,
    [ValidateSet('x64', 'x86')]
    [string[]] $Architecture = @('x64', 'x86')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'artifacts/compat'
$dependencies = Join-Path $work 'dependencies'
$out = Join-Path $work "v$Version"
$Compiler = (Resolve-Path -LiteralPath $Compiler).Path
New-Item -ItemType Directory -Force $dependencies, $out | Out-Null

. (Join-Path $PSScriptRoot 'Get-MicrosoftPackage.ps1')
$framework461 = Join-Path $dependencies 'NDP461-KB3102436-x86-x64-AllOS-ENU.exe'
$framework462 = Join-Path $dependencies 'NDP462-KB3151800-x86-x64-AllOS-ENU.exe'
Get-MicrosoftPackage $framework461 'https://go.microsoft.com/fwlink/?linkid=2099467' 'BEAA901E07347D056EFE04E8961D5546C7518FAB9246892178505A7BA631C301'
Get-MicrosoftPackage $framework462 'https://go.microsoft.com/fwlink/?linkid=2099468' '8550E370DB2400AEDB4397E9958F12041DEF3BB63C03CC7625CE07E09F42303E'

foreach ($arch in $Architecture) {
    $payloads = @{}
    foreach ($platform in '8','8.1-10') {
        $target = if ($platform -eq '8') { 'net461' } else { 'net462' }
        $payload = Join-Path $work "payload-$Version-$target-$arch"
        $intermediate = Join-Path $work "obj-$platform-$arch/"
        dotnet publish (Join-Path $root 'Sputnik.csproj') -c Release "-p:WindowsCompatibility=$platform" `
            "-p:PlatformTarget=$arch" "-p:BaseIntermediateOutputPath=$intermediate" "-p:Version=$Version" -o $payload
        if ($LASTEXITCODE) { throw "Sputnik build failed for $target-$arch" }
        & (Join-Path $PSScriptRoot 'Prepare-Payload.ps1') -PublishDir $payload
        & (Join-Path $PSScriptRoot 'Test-Payload.ps1') -PublishDir $payload -Version $Version -Target "$target-$arch"
        $payloads[$target] = $payload
    }
    & $Compiler /Qp "/DAppVersion=$Version" "/DInstallerOutput=$out" "/DLegacyArchitecture=$arch" `
        "/DPublishDir=$($payloads.net462)" "/DNetFrameworkInstaller=$framework462" `
        "/DWindows8PublishDir=$($payloads.net461)" "/DWindows8FrameworkInstaller=$framework461" `
        (Join-Path $PSScriptRoot 'Sputnik.iss')
    if ($LASTEXITCODE) { throw "Sputnik installer build failed for $arch" }
    Get-FileHash -LiteralPath (Join-Path $out "SputnikSetup-$Version-win8-win10-$arch.exe") -Algorithm SHA256
}
