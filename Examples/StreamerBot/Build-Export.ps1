<#
.SYNOPSIS
    Builds a Streamer.bot import string (.sb) from a readable template.

.DESCRIPTION
    The template (.sb.json) is the export in readable form. Each "byteCode" value of the form
    "@@<file>@@" is replaced with that C# file from the template's folder, base64 encoded as
    Streamer.bot stores it. The result is gzip compressed, prefixed with "SBAE" and base64
    encoded, which is the format Streamer.bot's Import accepts.

    The .sb is written next to the template, unless -OutFile says otherwise.

    Use -Decode to turn an .sb file back into readable JSON.

.EXAMPLE
    .\Build-Export.ps1

    Builds ZtreamerBot-Dispatcher.sb.

.EXAMPLE
    .\Build-Export.ps1 -Template Tests\ZtreamerBotTests.sb.json

    Builds Tests\ZtreamerBotTests.sb.

.EXAMPLE
    .\Build-Export.ps1 -Decode ZtreamerBot-Dispatcher.sb -OutFile decoded.json
#>
param(
    [string]$Template = (Join-Path $PSScriptRoot 'ZtreamerBot-Dispatcher.sb.json'),
    [string]$OutFile,
    [string]$Decode
)

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Get-FullPath([string]$Path) {
    if ([System.IO.Path]::IsPathRooted($Path)) { return [System.IO.Path]::GetFullPath($Path) }
    [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $Path))
}

if ($Decode) {
    $bytes = [Convert]::FromBase64String([System.IO.File]::ReadAllText((Get-FullPath $Decode)).Trim())
    $offset = 0
    if ($bytes.Length -ge 4 -and $utf8.GetString($bytes, 0, 4) -eq 'SBAE') { $offset = 4 }
    $stream = New-Object System.IO.MemoryStream(, $bytes[$offset..($bytes.Length - 1)])
    $gzip = New-Object System.IO.Compression.GZipStream($stream, [System.IO.Compression.CompressionMode]::Decompress)
    $json = (New-Object System.IO.StreamReader($gzip, $utf8)).ReadToEnd()
    if ($PSBoundParameters.ContainsKey('OutFile')) {
        [System.IO.File]::WriteAllText((Get-FullPath $OutFile), $json, $utf8)
        Write-Host "Decoded to $OutFile"
    } else {
        $json
    }
    return
}

$templatePath = Get-FullPath $Template
$templateDir = Split-Path $templatePath
if (-not $OutFile) { $OutFile = $templatePath -replace '\.json$', '' }
$json = [System.IO.File]::ReadAllText($templatePath, $utf8)
$json = [regex]::Replace($json, '"@@([^"@]+)@@"', {
    param($match)
    $path = Join-Path $templateDir $match.Groups[1].Value
    $code = [System.IO.File]::ReadAllText($path, $utf8) -replace "`r`n", "`n"
    '"' + [Convert]::ToBase64String($utf8.GetBytes($code)) + '"'
})
if ($json -match '"@@') { throw 'A code placeholder was not replaced.' }

$compressed = New-Object System.IO.MemoryStream
$gzip = New-Object System.IO.Compression.GZipStream($compressed, [System.IO.Compression.CompressionMode]::Compress)
$data = $utf8.GetBytes($json)
$gzip.Write($data, 0, $data.Length)
$gzip.Close()

$export = [byte[]]($utf8.GetBytes('SBAE') + $compressed.ToArray())
$outPath = Get-FullPath $OutFile
[System.IO.File]::WriteAllText($outPath, [Convert]::ToBase64String($export), $utf8)
Write-Host "Wrote $outPath"
