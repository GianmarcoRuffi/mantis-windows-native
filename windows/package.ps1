param(
    [string] $Version = '0.1.0',
    [string] $Iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    [string] $Payload,
    [string] $Output
)

$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Usa una versione numerica MAJOR.MINOR.PATCH.' }
if (!(Test-Path -LiteralPath $Iscc -PathType Leaf)) { throw 'Indica ISCC.exe di Inno Setup 6 con -Iscc.' }

$root = Split-Path $PSScriptRoot
if (!$Output) { $Output = Join-Path $root 'artifacts\installer' }
$Output = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null
if (Test-Path -LiteralPath (Join-Path $Output 'Mantis-Windows-Native-Setup-x64.exe')) {
    throw 'Scegli una cartella di output senza un installer esistente.'
}

$temporary = $null
try {
    if (!$Payload) {
        $temporary = Join-Path ([IO.Path]::GetTempPath()) ('mantis-publish-' + [Guid]::NewGuid().ToString('N'))
        $project = Join-Path $root 'src\Mantis.Desktop\Mantis.Desktop.csproj'
        dotnet publish $project -c Release -r win-x64 --self-contained -p:Version=$Version -o $temporary
        if ($LASTEXITCODE -ne 0) { throw 'Pubblicazione .NET fallita.' }
        $Payload = $temporary
    }
    $Payload = (Resolve-Path -LiteralPath $Payload).Path
    foreach ($file in @('Mantis.Desktop.exe','coreclr.dll','PresentationFramework.dll','e_sqlite3.dll')) {
        if (!(Test-Path -LiteralPath (Join-Path $Payload $file) -PathType Leaf)) { throw "Payload incompleto: $file" }
    }
    & $Iscc "/DPayloadDir=$Payload" "/DBuildOutput=$Output" "/DAppVersion=$Version" (Join-Path $PSScriptRoot 'setup.iss')
    if ($LASTEXITCODE -ne 0) { throw "Compilazione Inno Setup fallita ($LASTEXITCODE)." }

    $installer = Get-Item -LiteralPath (Join-Path $Output 'Mantis-Windows-Native-Setup-x64.exe')
    $hash = (Get-FileHash -LiteralPath $installer.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath (Join-Path $Output 'SHA256SUMS.txt') -Value "$hash  $($installer.Name)" -Encoding ASCII
    [PSCustomObject]@{ Installer = $installer.FullName; Bytes = $installer.Length; Sha256 = $hash }
} finally {
    if ($temporary -and (Test-Path -LiteralPath $temporary)) {
        Remove-Item -Recurse -Force -LiteralPath $temporary
    }
}
