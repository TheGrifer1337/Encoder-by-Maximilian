param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$SigningKey,
    [switch]$Publish,
    [string]$MakeNsis = 'makensis'
)

$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
if ($Publish -and !$SigningKey) { throw 'Für die Veröffentlichung wird der private Update-Schlüssel benötigt.' }
$out = Join-Path (Get-Location).Path 'out'
$release = Join-Path $out 'release'
$app = Join-Path $out 'publish'
New-Item $release -ItemType Directory -Force | Out-Null
$setup = Join-Path $release 'Encoder-by-Maximilian-Setup.exe'
$manifest = Join-Path $release 'encoder-update.json'
$signature = Join-Path $release 'encoder-update.sig'

dotnet run --project tests/Encoder.Checks -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tresorprüfungen fehlgeschlagen.' }
dotnet publish src/Encoder.App -c Release -r win-x64 --self-contained true -p:Version=$Version `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -o $app
if ($LASTEXITCODE -ne 0) { throw 'Build fehlgeschlagen.' }

$define = if ($env:OS -eq 'Windows_NT') { '/D' } else { '-D' }
& $MakeNsis "${define}APP_EXE=$(Join-Path $app 'Encoder-by-Maximilian.exe')" "${define}OUT_EXE=$setup" `
    "${define}VERSION=$Version" 'installer/Encoder.nsi'
if ($LASTEXITCODE -ne 0) { throw 'Installer-Build fehlgeschlagen.' }

if (!$SigningKey) { return }
$signingKeyPath = (Resolve-Path $SigningKey).Path
$metadata = [ordered]@{
    product = 'Encoder by Maximilian'
    version = $Version
    sha256 = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    bytes = (Get-Item $setup).Length
} | ConvertTo-Json -Compress
[IO.File]::WriteAllText($manifest, $metadata, [Text.UTF8Encoding]::new($false))
openssl dgst -sha256 -sign $signingKeyPath -out $signature $manifest
if ($LASTEXITCODE -ne 0) { throw 'Signieren fehlgeschlagen.' }
openssl dgst -sha256 -verify src/Encoder.App/release-public.pem -signature $signature $manifest
if ($LASTEXITCODE -ne 0) { throw 'Der private Schlüssel passt nicht zum eingebauten öffentlichen Schlüssel.' }

if ($Publish) {
    gh release create "v$Version" $setup $manifest $signature --repo TheGrifer1337/Encoder-by-Maximilian `
        --target main --title "Encoder by Maximilian $Version" --generate-notes --latest
    if ($LASTEXITCODE -ne 0) { throw 'GitHub konnte das Release nicht veröffentlichen.' }
}
