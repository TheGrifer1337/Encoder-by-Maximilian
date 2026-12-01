param([Parameter(Mandatory)][string]$Installer, [string]$PreviousInstaller)

$ErrorActionPreference = 'Stop'
$appName = 'Ordnern'
$previousName = 'Encoder by Maximilian'
$dir = Join-Path $env:RUNNER_TEMP "$appName Installationstest"
$reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\EncoderByMaximilian'
$marker = Join-Path $env:LOCALAPPDATA "$previousName\Installationstest.txt"

function Invoke-VerifiedProcess($Path, $Arguments) {
    $process = Start-Process -FilePath $Path -ArgumentList $Arguments -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "Unerwarteter Exitcode $($process.ExitCode): $Path" }
}

New-Item (Split-Path $marker) -ItemType Directory -Force | Out-Null
Set-Content $marker 'Installationsprüfung'
if ($PreviousInstaller) {
    Invoke-VerifiedProcess (Resolve-Path $PreviousInstaller).Path "/S /D=$dir"
    Invoke-VerifiedProcess (Resolve-Path $Installer).Path '/S /UPDATE'
} else {
    Invoke-VerifiedProcess (Resolve-Path $Installer).Path "/S /D=$dir"
}
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$shortcut = Join-Path $desktop "$appName.lnk"
if ((Test-Path (Join-Path $desktop "$previousName.lnk")) -or !(Test-Path $shortcut) -or !(Test-Path $marker)) {
    throw 'Die Umbenennung der Verknüpfungen oder die Übernahme des Tresorordners ist fehlgeschlagen.'
}
$link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
if ($link.IconLocation -notmatch 'explorer\.exe,\s*0$') {
    throw 'Die Verknüpfung verwendet kein Windows-Explorer-Symbol.'
}
$app = Join-Path $dir 'Encoder-by-Maximilian.exe'
$uninstall = Join-Path $dir 'Deinstallieren.exe'
if (!(Test-Path $app) -or !(Test-Path $uninstall) -or
    (Get-ItemPropertyValue $reg InstallLocation) -ne $dir -or
    (Get-ItemPropertyValue $reg DisplayName) -ne $appName) {
    throw 'Installierte Dateien oder Windows-Deinstallationseintrag fehlen.'
}

$instance = Start-Process -FilePath $app -PassThru
try {
    Start-Sleep -Seconds 8
    $instance.Refresh()
    if ($instance.HasExited -or !$instance.MainWindowHandle -or $instance.MainWindowTitle -ne $appName) {
        throw 'Das Hauptfenster der installierten App konnte nicht geöffnet werden.'
    }
} finally {
    if (!$instance.HasExited) {
        $null = $instance.CloseMainWindow()
        if (!$instance.WaitForExit(3000)) { Stop-Process -Id $instance.Id -Force }
    }
}

Invoke-VerifiedProcess $uninstall '/S'
if ((Test-Path $dir) -or (Test-Path $reg) -or !(Test-Path $marker)) {
    throw 'Bei der Deinstallation wurden Programmdateien, Registrierungseintrag oder Tresordaten unerwartet verändert.'
}
Write-Output 'Installation, Programmstart und Deinstallation sind geprüft.'
