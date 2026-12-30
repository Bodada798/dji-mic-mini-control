# Windows PowerShell 5.1 or PowerShell 7. Run from a clean checkout on Windows x64.
[CmdletBinding()]
param([string] $Tag = 'snapshot')

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Tag -ceq 'snapshot') {
    $version = '0.0.0'
} elseif ($Tag -cmatch '^v((?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*))$') {
    $version = $Matches[1]
    foreach ($part in $version.Split('.')) {
        if ([int]$part -gt 65534) { throw 'Version component exceeds .NET assembly limits.' }
    }
} else {
    throw 'Expected snapshot or a stable tag such as v1.0.0.'
}

Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    & .\build.cmd test
    if ($LASTEXITCODE -ne 0) { throw 'Offline tests failed.' }

    $null = New-Item -ItemType Directory -Force -Path obj, "dist\$Tag"
    $info = @(
        'using System.Reflection;'
        '[assembly: AssemblyTitle("Mic Mini Control")]'
        '[assembly: AssemblyProduct("Mic Mini Control for Windows")]'
        '[assembly: AssemblyDescription("Unofficial USB microphone controller")]'
        "[assembly: AssemblyVersion(""$version.0"")]"
        "[assembly: AssemblyFileVersion(""$version.0"")]"
        "[assembly: AssemblyInformationalVersion(""$Tag"")]"
    )
    Set-Content -LiteralPath obj\Version.g.cs -Value $info -Encoding ASCII
    & .\build.cmd package
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
    $built = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path obj\MicMini.exe).Path)
    if ($built.Version.ToString() -ne "$version.0") { throw 'Assembly version mismatch.' }

    $out = (Resolve-Path "dist\$Tag").Path
    $exe = Join-Path $out 'MicMini.exe'
    $zip = Join-Path $out "MicMini-$Tag-win-x64.zip"
    Copy-Item -LiteralPath obj\MicMini.exe -Destination $exe -Force
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
    $archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        foreach ($item in @($exe, 'README.md', 'LICENSE', 'docs/preview.png')) {
            $entry = if ($item -eq $exe) { 'MicMini.exe' } else { $item }
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, (Resolve-Path -LiteralPath $item).Path, $entry)
        }
    } finally {
        $archive.Dispose()
    }
    $hashes = foreach ($file in @($exe, $zip)) {
        $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $([IO.Path]::GetFileName($file))"
    }
    Set-Content -LiteralPath (Join-Path $out 'SHA256SUMS.txt') -Value $hashes -Encoding ASCII
    $hashes
    Write-Host "Built $Tag ($($built.Version)) in $out"
} finally {
    Pop-Location
}
