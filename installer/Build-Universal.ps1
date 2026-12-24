[CmdletBinding()]
param(
    [string] $Compiler = "$env:LOCALAPPDATA/Programs/Inno Setup 7/ISCC.exe"
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'Sputnik.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup[0].Version
if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Expected a four-part version in Sputnik.csproj' }
$Compiler = (Resolve-Path -LiteralPath $Compiler).Path
$work = Join-Path $root 'artifacts/universal'
$deps = Join-Path $work 'dependencies'
$out = Join-Path $work "v$version"
$payloads = Join-Path $work 'payload'
New-Item -ItemType Directory -Force $deps, $out, $payloads | Out-Null

. (Join-Path $PSScriptRoot 'Get-MicrosoftPackage.ps1')
Get-MicrosoftPackage "$deps/dotNetFx40_Full_x86_x64.exe" 'https://download.microsoft.com/download/9/5/a/95a9616b-7a37-4af6-bc36-d6ea96c8daae/dotNetFx40_Full_x86_x64.exe' '65E064258F2E418816B304F646FF9E87AF101E4C9552AB064BB74D281C38659F'
$updates = 'https://download.microsoft.com/download/2/b/f/2bf4d7d1-e781-4ee0-9e4f-fdd44a2f8934'
Get-MicrosoftPackage "$deps/NDP40-KB2468871-v2-x86.exe" "$updates/NDP40-KB2468871-v2-x86.exe" '8822672FC864544E0766C80B635973BD9459D719B1AF75F51483FF36CFB26F03'
Get-MicrosoftPackage "$deps/NDP40-KB2468871-v2-x64.exe" "$updates/NDP40-KB2468871-v2-x64.exe" 'B1B53C3953377B111FE394DD57592D342CFC8A3261A5575253B211C1C2E48FF8'
& "$PSScriptRoot/Build-Transport.ps1"

foreach ($kind in 'net40', 'modern') {
    foreach ($arch in 'x86','x64') {
        $target = "$kind-$arch"
        $payload = Join-Path $payloads $target
        $options = @('-c','Release','--nologo','-p:UniversalPayload=true',"-p:BaseIntermediateOutputPath=$work/obj-$target/","-p:OutputPath=$work/build-$target/")
        if ($kind -eq 'net40') {
            $cpu = if ($arch -eq 'x86') { '386' } else { 'amd64' }
            $options += @('-p:WindowsCompatibility=7-rtm',"-p:PlatformTarget=$arch","-p:TransportPath=$work/transport/transport-$cpu.exe")
        } else {
            $options += @('-r',"win-$arch",'-p:SelfContained=true','-p:RuntimeFrameworkVersion=10.0.16','-p:SatelliteResourceLanguages=ru')
        }
        & dotnet publish $project @options -o $payload
        if ($LASTEXITCODE) { throw "Publish failed for $target" }
        if ($kind -eq 'net40') {
            Copy-Item -Path "$work/transport/licenses/*" -Destination "$payload/licenses" -Force
        }
        & "$PSScriptRoot/Prepare-Payload.ps1" -PublishDir $payload
        & "$PSScriptRoot/Test-Payload.ps1" -PublishDir $payload -Version $version -Target $target
        # Release redundant intermediate copies before building the other CPU.
        & dotnet clean $project @options -v:q
        if ($LASTEXITCODE) { throw "Intermediate clean failed for $target" }
    }
}

$flags = @('/Q','/DUniversal',"/DAppVersion=$version","/DInstallerOutput=$out","/DPublishDir=$payloads","/DPrerequisiteDir=$deps")
& $Compiler @flags "$PSScriptRoot/Sputnik.iss"
if ($LASTEXITCODE) { throw 'Universal installer build failed' }
$file = Join-Path $out "SputnikSetup-$version-windows-universal.exe"
$hash = Get-FileHash -LiteralPath $file -Algorithm SHA256
"$($hash.Hash.ToLowerInvariant())  $(Split-Path -Leaf $file)" | Set-Content -LiteralPath "$file.sha256" -Encoding ascii
$hash
