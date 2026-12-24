[CmdletBinding()]
param([string[]] $InstalledPet = @())

# Use the published application, WPF and CLR as a single unit. A small,
# separate test host replaces startup only in the private test directory.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$work = "$root\artifacts\universal"
foreach ($arch in 'x86','x64') {
    $src = (Resolve-Path "$work\payload\modern-$arch").Path
    $hostDir = "$work\desktop-host-$arch"
    $name = 'Sputnik.DesktopChecks'
    $options = @('-c','Release','-r',"win-$arch",'-p:SelfContained=false','--nologo',
        "-p:SputnikDirectory=$src","-p:BaseIntermediateOutputPath=$work/obj-desktop-$arch/",'-o',$hostDir)
    & dotnet build "$PSScriptRoot/Checks.csproj" @options
    if ($LASTEXITCODE) { throw "Desktop host build failed for $arch" }
    $sandbox = Join-Path $work ('desktop-run-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $sandbox
    try {
        foreach ($file in Get-ChildItem -LiteralPath $src -Recurse -File) {
            $dest = Join-Path $sandbox $file.FullName.Substring($src.Length + 1)
            $null = New-Item -ItemType Directory -Path (Split-Path $dest -Parent) -Force
            $null = New-Item -ItemType HardLink -Path $dest -Target $file.FullName
        }
        foreach ($ext in 'dll','exe') { Copy-Item -LiteralPath "$hostDir\$name.$ext" -Destination $sandbox }
        foreach ($ext in 'runtimeconfig.json','deps.json') {
            Copy-Item -LiteralPath "$src\Sputnik.$ext" -Destination "$sandbox\$name.$ext"
        }
        $shots = if ($arch -eq 'x64') { "$work\ui" } else { "$work\ui-x86" }
        & "$sandbox\$name.exe" $shots $arch @InstalledPet
        if ($LASTEXITCODE) { throw "Desktop test failed for $arch" }
    }
    finally {
        $path = (Resolve-Path -LiteralPath $sandbox).Path
        if ((Split-Path $path -Parent) -eq $work -and (Split-Path $path -Leaf) -match '^desktop-run-[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $path -Recurse -Force
        }
    }
}
