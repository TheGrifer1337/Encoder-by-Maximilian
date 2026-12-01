param([Parameter(Mandatory)][string]$Installer)

$ErrorActionPreference = 'Stop'
$appName = 'Encoder by Maximilian'
$dir = Join-Path $env:RUNNER_TEMP "$appName Installationstest"
$reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\EncoderByMaximilian'
$marker = Join-Path $env:LOCALAPPDATA "$appName\Installationstest.txt"

function Invoke-VerifiedProcess($Path, $Arguments) {
    $process = Start-Process -FilePath $Path -ArgumentList $Arguments -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "Unerwarteter Exitcode $($process.ExitCode): $Path" }
}

Invoke-VerifiedProcess (Resolve-Path $Installer).Path "/S /D=$dir"
$app = Join-Path $dir 'Encoder-by-Maximilian.exe'
$uninstall = Join-Path $dir 'Deinstallieren.exe'
if (!(Test-Path $app) -or !(Test-Path $uninstall) -or
    (Get-ItemPropertyValue $reg InstallLocation) -ne $dir) {
    throw 'Installierte Dateien oder Windows-Deinstallationseintrag fehlen.'
}

$instance = Start-Process -FilePath $app -PassThru
try {
    Start-Sleep -Seconds 8
    $instance.Refresh()
    if ($instance.HasExited -or !$instance.MainWindowHandle) {
        throw 'Das Hauptfenster der installierten App konnte nicht geöffnet werden.'
    }
} finally {
    if (!$instance.HasExited) {
        $null = $instance.CloseMainWindow()
        if (!$instance.WaitForExit(3000)) { Stop-Process -Id $instance.Id -Force }
    }
}

New-Item (Split-Path $marker) -ItemType Directory -Force | Out-Null
Set-Content $marker 'Installationsprüfung'
Invoke-VerifiedProcess $uninstall '/S'
if ((Test-Path $dir) -or (Test-Path $reg) -or !(Test-Path $marker)) {
    throw 'Bei der Deinstallation wurden Programmdateien, Registrierungseintrag oder Tresordaten unerwartet verändert.'
}
Write-Output 'Installation, Programmstart und Deinstallation sind geprüft.'
