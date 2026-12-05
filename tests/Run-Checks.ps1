param([switch]$Legacy)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $repoRoot
try {
    New-Item -ItemType Directory -Force -Path artifacts/qa | Out-Null
    Start-Transcript -Path (Join-Path $repoRoot ('artifacts/qa/run-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')) | Out-Null
    function Run-Dotnet {
        & dotnet @args
        if ($LASTEXITCODE -ne 0) { throw "dotnet failed ($LASTEXITCODE): $args" }
    }
    Run-Dotnet build Sputnik.csproj -c Release --nologo
    Run-Dotnet test tests/Sputnik.UnitTests/Sputnik.UnitTests.csproj -c Release --nologo
    Run-Dotnet run --project tests/note-snapping-check/Check.csproj -c Release -- (Join-Path 'artifacts/qa' ('note-snapping-' + (Get-Date -Format 'yyyyMMdd-HHmmss')))
    Run-Dotnet run --project tests/tray-check/Check.csproj -c Release -- bin/Release/net10.0-windows
    Run-Dotnet run --project tests/playback-controls-check/Check.csproj -c Release -- bin/Release/net10.0-windows artifacts/playback-controls-check
    Run-Dotnet run --project tests/notification-check/Check.csproj -c Release -- artifacts/notification-check/current
    Run-Dotnet run --project tests/memory-check/Check.csproj -c Release -- artifacts/memory-check/current
    Run-Dotnet run --project tests/pet-removal-check/Check.csproj -c Release -- artifacts/pet-removal-check/current
    Run-Dotnet run --project tests/application-icons-check/Check.csproj -c Release -- artifacts/application-icons-check/current
    Run-Dotnet run --project tests/favorites-notes-check/Check.csproj -c Release -- artifacts/favorites-notes-check/current
    Run-Dotnet run --project tests/workspace-check/Check.csproj -c Release -- --components
    foreach ($mode in @('', '--appearance-only', '--notes-only', '--sphere-preview-only', '--glass-icons-only', '--clipping-only', '--note-paste-only', '--note-menu-only')) {
        Run-Dotnet run --no-build --project tests/workspace-check/Check.csproj -c Release -- $mode
    }
    Run-Dotnet run --project tests/fixed-area-check/Check.csproj -c Release
    Run-Dotnet run --project tests/neutral-pose-check/Check.csproj -c Release
    if ($Legacy) {
        foreach ($architecture in @('x64', 'x86')) {
            Run-Dotnet build Sputnik.csproj -c Release -p:Win7=true "-p:PlatformTarget=$architecture" "-p:BaseIntermediateOutputPath=artifacts/win7/obj-$architecture/" --nologo
            Run-Dotnet run --project tests/legacy-smoke/Check.csproj -c Release "-p:PlatformTarget=$architecture"
            Run-Dotnet run --project tests/favorites-notes-check/Check.csproj -c Release -p:Win7=true "-p:PlatformTarget=$architecture" "-p:SputnikDirectory=$repoRoot/bin/Release/net48" -- "artifacts/favorites-notes-check/$architecture"
            Run-Dotnet run --project tests/note-snapping-check/Check.csproj -c Release -p:Win7=true "-p:PlatformTarget=$architecture" "-p:SputnikDirectory=$repoRoot/bin/Release/net48" -- (Join-Path 'artifacts/qa' ('note-snapping-' + $architecture + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss')))
        }
    }
}
finally {
    Stop-Transcript -ErrorAction SilentlyContinue | Out-Null
    Pop-Location
}
