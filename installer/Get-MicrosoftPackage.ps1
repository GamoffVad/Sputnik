function Assert-MicrosoftPackage([string] $Path, [string] $ExpectedHash) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $ExpectedHash) {
        throw "Unexpected SHA-256 for $Path"
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,') {
        throw "Invalid Microsoft signature for $Path"
    }
}

function Get-MicrosoftPackage([string] $Path, [string] $Url, [string] $ExpectedHash) {
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        Assert-MicrosoftPackage $Path $ExpectedHash
        return
    }
    $download = "$Path.download.exe"
    Invoke-WebRequest -Uri $Url -OutFile $download
    Assert-MicrosoftPackage $download $ExpectedHash
    Move-Item -LiteralPath $download -Destination $Path
}
