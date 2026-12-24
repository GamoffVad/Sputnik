[CmdletBinding()]
param([string] $Compiler = "$env:LOCALAPPDATA/Programs/Inno Setup 7/ISCC.exe")

# Run the real Pascal selection logic with simulated OS/registry inputs. This
# separate test installer cannot request elevation, change associations, install
# prerequisites, close a running pet, write shortcuts or register an uninstaller.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$work = "$root\artifacts\universal"
$qa = "$work\installer-check"
$null = New-Item -ItemType Directory -Force $qa, "$qa\logs"
$src = [IO.File]::ReadAllText("$root\installer\Sputnik.iss")
if (!$src.Contains("MinVersion=6.1") -or !$src.Contains("SetupArchitecture=x86")) { throw 'Universal bootstrap changed' }
$src = $src.Replace('SetupIconFile=..\Sputnik.ico',"SetupIconFile=$root\Sputnik.ico")
$src = $src.Replace('ImageFile=Klyaksa-', "ImageFile=$root\installer\Klyaksa-")
$src = $src.Replace('CloseApplications=yes','CloseApplications=no').Replace('ChangesAssociations=yes','ChangesAssociations=no')
$src = $src.Replace('[Setup]',"[Setup]" + [Environment]::NewLine + "Uninstallable=no" + [Environment]::NewLine + 'CreateUninstallRegKey=no')
$src = $src.Replace('UsePreviousAppDir=yes','UsePreviousAppDir=no')
$src = $src.Replace("ExpandConstant('{localappdata}\{#AppKey}\logs')", "'$qa\logs'")
$src = [regex]::Replace($src, '(?s)\[Icons\].*?\[Code\]', '[Code]')
$src = $src.Replace('Result := IsX64Compatible;', "Result := ExpandConstant('{param:Cpu|}') = 'x64';")
$src = $src.Replace('GetWindowsVersionEx(Version);', @'
  Version.Major := StrToInt(ExpandConstant('{param:Major|0}'));
  Version.Build := StrToInt(ExpandConstant('{param:Build|0}'));
'@)
$src = $src.Replace('RegQueryDWordValue(HKLM32, FrameworkKey, ', 'ReadSimulatedValue(')
$src = $src.Replace("RegKeyExists(HKLM32, 'Software\Microsoft\Updates\", "HasSimulatedUpdate('Software\Microsoft\Updates\")
$src = $src.Replace("if ShellExec('runas',", 'if SimulatedInstall(')
$src = $src.Replace("Result := ReadPatchInfo(Patch, Product, 0, 4, 'State', State, Count) = 0;", @'
  State := ExpandConstant('{param:Patch|0}');
  Count := Length(State);
  Result := State <> '0';
'@)
$src = $src.Replace('function FrameworkInstalled: Boolean;', @'
var
  AddedFramework, AddedUpdate: Boolean;

function ReadSimulatedValue(Name: String; var Value: Cardinal): Boolean;
begin
  Value := 0;
  if Name = 'Release' then
    Value := StrToInt(ExpandConstant('{param:Release|0}'))
  else if (Name = 'Install') and (AddedFramework or (ExpandConstant('{param:Full|0}') = '1')) then
    Value := 1;
  Result := Value > 0;
end;

function HasSimulatedUpdate(Name: String): Boolean;
begin
  Result := (Pos('KB2468871', Name) > 0) and (AddedUpdate or (ExpandConstant('{param:Update|0}') = '1'));
end;

function SimulatedInstall(Filename, Params, Directory: String; ShowCmd: Integer; Wait: TExecWait; var Code: Integer): Boolean;
begin
  Code := 0;
  Result := FileExists(Filename);
  if not Result then Exit;
  WriteInstallLog('TEST PACKAGE ' + ExtractFileName(Filename));
  Code := StrToInt(ExpandConstant('{param:StopCode|0}'));
  if Code <> 0 then
  begin
    Result := Code <> 1223;
    Exit;
  end;
  if CheckingUpdate then AddedUpdate := True else AddedFramework := True;
end;

function FrameworkInstalled: Boolean;
'@)
if ($src.Contains("'runas'") -or $src.Contains('[Run]') -or $src.Contains('[Icons]') -or
    !$src.Contains('if SimulatedInstall(') -or $src.Contains('GetWindowsVersionEx(Version);')) { throw 'Test isolation failed' }
$script = "$qa\SelectionTest.iss"
Set-Content -LiteralPath $script -Value $src -Encoding utf8BOM
foreach ($dir in 'net40-x86','net40-x64','modern-x86','modern-x64') {
    $null = New-Item -ItemType Directory -Force "$qa\$dir\wwwroot"
    Set-Content -LiteralPath "$qa\$dir\wwwroot\asset.txt" -Value $dir
    Set-Content -LiteralPath "$qa\$dir\$dir.marker" -Value $dir
    Copy-Item -LiteralPath "$work\payload\$dir\Sputnik.exe" -Destination "$qa\$dir\Sputnik.exe" -Force
}
foreach ($name in 'dotNetFx40_Full_x86_x64.exe','NDP40-KB2468871-v2-x86.exe','NDP40-KB2468871-v2-x64.exe') {
    # Text fixtures only. These cannot be run as installers.
    Set-Content -LiteralPath "$qa\$name" -Value $name -Encoding ascii
}
& $Compiler /Q /DUniversal /DAppKey=Sputnik.SelectionTest /DProductName=SputnikSelectionTest /DAppVersion=0.0.0.1 "/DInstallerOutput=$qa" "/DPublishDir=$qa" "/DPrerequisiteDir=$qa" $script
if ($LASTEXITCODE) { throw 'Could not compile installer selection test' }
$exe = "$qa\SputnikSetup-0.0.0.1-windows-universal.exe"
$cases = @(
    # Name, major, build, Full, Release, KB, expected runtime, expected prerequisite steps
    @('7-rtm-clean', 6, 7600, 0, 0, 0, 'net40', 'both'),
    @('7-rtm-framework', 6, 7600, 1, 0, 0, 'net40', 'update'),
    @('7-rtm-ready', 6, 7600, 1, 0, 1, 'net40', 'none'),
    @('7-rtm-msi', 6, 7600, 1, 0, 0, 'net40', 'none', 1),
    @('7-rtm-superseded', 6, 7600, 1, 0, 0, 'net40', 'none', 2),
    @('7-rtm-inactive', 6, 7600, 1, 0, 0, 'net40', 'update', 4),
    @('7-sp1-clean', 6, 7601, 0, 0, 0, 'net40', 'both'),
    @('7-sp1-updated', 6, 7601, 1, 528049, 0, 'net40', 'none'),
    @('8', 6, 9200, 1, 378389, 0, 'net40', 'none'),
    @('8.1', 6, 9600, 1, 378675, 0, 'net40', 'none'),
    @('10-1507', 10, 10240, 1, 393295, 0, 'net40', 'none'),
    @('10-1803', 10, 17134, 1, 461808, 0, 'net40', 'none'),
    @('10-1809', 10, 17763, 0, 0, 0, 'modern', 'none'),
    @('10-22h2', 10, 19045, 1, 528372, 0, 'modern', 'none'),
    @('11', 10, 22000, 0, 0, 0, 'modern', 'none'),
    @('11-24h2', 10, 26100, 1, 533325, 0, 'modern', 'none')
)
foreach ($case in $cases) {
    $name,$major,$build,$full,$release,$update,$kind,$steps,$patch = $case
    if (!$patch) { $patch = 0 }
    foreach ($arch in 'x86','x64') {
        if ($name.StartsWith('11') -and $arch -eq 'x86') { continue }
        $dest = "$qa\$name-$arch"
        $expected = "$kind-$arch"
        $log = "$qa\logs\$name-$arch.txt"
        $options = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/NOCLOSEAPPLICATIONS',('/DIR="' + $dest + '"'),
            ('/LOG="' + $log + '"'),"/Cpu=$arch","/Major=$major","/Build=$build","/Full=$full","/Release=$release","/Update=$update","/Patch=$patch")
        $process = Start-Process -FilePath $exe -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
        if ($process.ExitCode) { throw "Setup failed for $name-$arch, see $log" }
        $markers = @(Get-ChildItem -LiteralPath $dest -Filter '*.marker')
        if ($markers.Count -ne 1 -or $markers[0].BaseName -ne $expected -or
            (Get-FileHash "$dest\Sputnik.exe").Hash -ne (Get-FileHash "$qa\$expected\Sputnik.exe").Hash -or
            (Get-Content "$dest\wwwroot\asset.txt" -Raw).Trim() -ne 'net40-x86') { throw "Wrong payload for $name-$arch" }
        $used = @(Select-String -LiteralPath $log -Pattern 'TEST PACKAGE (.+)$' | ForEach-Object { $_.Matches[0].Groups[1].Value.Trim() })
        $wanted = @()
        if ($steps -eq 'both') { $wanted += 'dotNetFx40_Full_x86_x64.exe' }
        if ($steps -ne 'none') { $wanted += "NDP40-KB2468871-v2-$arch.exe" }
        if (($used -join ',') -ne ($wanted -join ',')) { throw "Wrong prerequisites for $name-$arch ($used)" }
        "PASS $name-$arch -> $expected ($steps)"
    }
}

# If a prerequisite is canceled, fails or requires a reboot, the existing
# program must be left intact. No real prerequisite is launched by this test.
foreach ($arch in 'x86','x64') {
    foreach ($stop in 1223,1603,3010) {
        $name = "7-rtm-preflight-$arch-$stop"
        $dest = "$qa\$name"
        $null = New-Item -ItemType Directory -Force $dest
        $before = "$dest\Sputnik.exe"
        Set-Content -LiteralPath $before -Value 'Previously installed fixture' -Encoding ascii
        $hash = (Get-FileHash -LiteralPath $before).Hash
        $log = "$qa\logs\$name.txt"
        $options = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/NOCLOSEAPPLICATIONS',
            ('/DIR="' + $dest + '"'),('/LOG="' + $log + '"'),"/Cpu=$arch",'/Major=6','/Build=7600',
            '/Release=0','/Update=0',"/StopCode=$stop")
        if ($stop -eq 1603) { $options += '/Full=1' }
        $process = Start-Process -FilePath $exe -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
        $markers = @(Get-ChildItem -LiteralPath $dest -Filter '*.marker')
        $used = @(Select-String -LiteralPath $log -Pattern 'TEST PACKAGE (.+)$')
        if (!$process.ExitCode -or $markers.Count -or $used.Count -ne 1 -or
            (Get-FileHash -LiteralPath $before).Hash -ne $hash) { throw "Preflight did not protect the prior app for $name" }
        if ($stop -eq 3010 -and $process.ExitCode -ne 8) { throw "Setup did not request restart for $name" }
        "PASS $name preserved previous installation, exit $($process.ExitCode)"
    }
}
