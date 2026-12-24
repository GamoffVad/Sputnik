[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'artifacts/universal'
$deps = Join-Path $work 'dependencies'
$build = Join-Path $work 'transport'
$toolchain = Join-Path $work 'toolchain'
$licenses = Join-Path $build 'licenses'
New-Item -ItemType Directory -Force $deps, $build, $toolchain, $licenses | Out-Null

function Get-VerifiedInput([string] $File, [string] $Uri, [string] $Hash) {
    $path = Join-Path $deps $File
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        Invoke-WebRequest -Uri $Uri -OutFile "$path.partial"
        if ((Get-FileHash -LiteralPath "$path.partial").Hash -ne $Hash) { throw "Invalid download: $Uri" }
        Move-Item -LiteralPath "$path.partial" -Destination $path
    }
    if ((Get-FileHash -LiteralPath $path).Hash -ne $Hash) { throw "Invalid cached file: $File" }
}

# Use the official compiler. Apply both pinned compatibility patches to a
# private copy of its runtime sources only. The legacy layer is essential for
# Windows 7 RTM without KB2533623 (LoadLibraryEx flags) and older Winsock.
$sdk = 'go1.26.12.windows-amd64.zip'
$revision = '8afb21adc3f4f525d8797669b57d1d3d5676b21d'
$patches = "https://raw.githubusercontent.com/XTLS/go-win7/$revision"
Get-VerifiedInput $sdk "https://dl.google.com/go/$sdk" '9c7ccefaccc9865cc5493fb02f6eddc053d45acbc6e86f30ab6c400613d7fcf4'
Get-VerifiedInput 'go-1-26.diff' "$patches/go-1-26.diff" '006ac13e78c90de189da26edecb088d1a4a6a94f55f39a601ce796328bc29e9c'
Get-VerifiedInput 'legacy-1-26.diff' "$patches/legacy-1-26.diff" 'dfb2a2f243808b86c19b7cc9fbfdc9f3ebeb56368ecbc3bb5201b0a73e27f66a'
Get-VerifiedInput 'go-win7-LICENSE.txt' "$patches/LICENSE" '574ad9bc9fbf8d14877878f74ecb9b3ac52f04a2bb38460bef98ea53981f5192'
Get-VerifiedInput 'cacert.pem' 'https://curl.se/ca/cacert-2026-12-03.pem' 'e356a5219f234da64b8589947e3a6f1ed9fc0906358c8d354d804bf3c0ff2f12'

$stamp = Join-Path $toolchain "$sdk-$revision.ready"
if (!(Test-Path -LiteralPath $stamp)) {
    # Never patch a user's existing Go installation.
    $stage = 'artifacts/universal/toolchain/stage-' + [Guid]::NewGuid().ToString('N')
    $staging = Join-Path $root $stage
    [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $deps $sdk), $staging)
    foreach ($patch in 'go-1-26.diff', 'legacy-1-26.diff') {
        & git -C $root -c core.autocrlf=false apply "--directory=$stage/go" (Join-Path $deps $patch)
        if ($LASTEXITCODE) { throw "Could not apply $patch" }
    }
    $stage | Set-Content -LiteralPath $stamp -Encoding ascii
}
$stage = (Get-Content -LiteralPath $stamp -Raw).Trim()
if ($stage -notmatch '^artifacts/universal/toolchain/stage-[a-f0-9]{32}$') { throw 'Unexpected SDK directory' }
$saved = @{}
foreach ($key in 'GOROOT','GOENV','GOWORK','GOTOOLCHAIN','GOPATH','GOCACHE','CGO_ENABLED','GOOS','GOARCH') {
    $saved[$key] = [Environment]::GetEnvironmentVariable($key)
}
Push-Location $build
try {
    $env:GOROOT = Join-Path $root "$stage/go"
    $env:GOENV = 'off'
    $env:GOWORK = 'off'
    $env:GOTOOLCHAIN = 'local'
    $env:GOPATH = Join-Path $toolchain 'packages'
    $env:GOCACHE = Join-Path $toolchain 'cache'
    $env:CGO_ENABLED = '0'
    $env:GOOS = 'windows'
    $go = Join-Path $env:GOROOT 'bin/go.exe'
    Copy-Item -Path "$PSScriptRoot/transport/*.go", "$PSScriptRoot/transport/go.mod", "$PSScriptRoot/transport/go.sum" -Destination $build -Force
    Copy-Item -LiteralPath "$deps/cacert.pem" -Destination "$build/roots.pem" -Force
    & $go mod download
    if ($LASTEXITCODE) { throw 'Failed to prepare transport modules' }
    & $go mod verify
    if ($LASTEXITCODE) { throw 'Invalid transport modules' }
    foreach ($arch in '386','amd64') {
        $env:GOARCH = $arch
        & $go test -p 4 -mod=readonly -trimpath -buildvcs=false -count=1 .
        if ($LASTEXITCODE) { throw "Transport tests failed for $arch" }
        & $go build -p 4 -mod=readonly -trimpath -buildvcs=false -ldflags '-s -w' -o "transport-$arch.exe" .
        if ($LASTEXITCODE) { throw "Transport build failed for $arch" }
    }
    Copy-Item -LiteralPath "$env:GOROOT/LICENSE" -Destination "$licenses/Go-LICENSE.txt" -Force
    Copy-Item -LiteralPath "$deps/go-win7-LICENSE.txt" -Destination $licenses -Force
    foreach ($module in 'github.com/kr/fs','github.com/pkg/sftp','golang.org/x/crypto','golang.org/x/sys') {
        $directory = & $go list -m -f '{{.Dir}}' $module
        if ($LASTEXITCODE) { throw "Missing $module" }
        $name = $module.Replace('/', '-')
        Copy-Item -LiteralPath "$directory/LICENSE" -Destination "$licenses/$name-LICENSE.txt" -Force
    }
    @(
        'CA certificates from the Mozilla CA Certificate Program (MPL 2.0).'
        'https://curl.se/ca/cacert-2026-12-03.pem'
        'https://www.mozilla.org/MPL/2.0/'
        'https://github.com/mozilla-firefox/firefox/tree/release/security/nss/lib/ckfw/builtins'
    ) | Set-Content -LiteralPath "$licenses/Mozilla-CA.txt" -Encoding utf8
}
finally {
    Pop-Location
    foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key]) }
}
