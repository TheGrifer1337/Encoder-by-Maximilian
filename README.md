# Ordnern

Verschlüsselter Dateitresor für Windows 11 (64 Bit).

1. Lade `Encoder-by-Maximilian-Setup.exe` aus den GitHub Releases und starte den Installer.
2. Lege beim ersten Start ein Tresor-Passwort mit mindestens 14 Zeichen fest.
3. Füge Dateien oder Ordner hinzu. Öffne Ordner und Bilder per Doppelklick oder über **Öffnen**. Mit **Nach oben** gelangst du zum übergeordneten Ordner. Mit **Ansicht** wechselst du zwischen Liste und kleinen, mittleren oder großen Symbolen. Bilder und unterstützte Videos erhalten eine Miniatur. JPEG-, PNG-, BMP-, GIF- und TIFF-Bilder lassen sich im Tresorfenster ansehen. MP4 und weitere unterstützte Videoformate werden in einem eigenen Fenster abgespielt. Dafür wird die Microsoft Edge WebView2 Runtime benötigt. Hochkantvideos passen vollständig in das Fenster und behalten ihre Proportionen. Über **Vollbild** füllt der Videoplayer den aktuellen Bildschirm. Mit **Vollbild verlassen** oder **Esc** wechselst du zurück. Ob ein Video abspielbar ist, hängt auch von seinem Codec ab.
4. Über **Sperren** schließt du die Bild- und Videofenster und sperrst den Tresor sofort. Beim Schließen der App werden ebenfalls alle Medienansichten geschlossen. Beim nächsten Start brauchst du wieder dein Passwort. Bei einer Windows-Sitzungssperre oder nach fünf Minuten Inaktivität sperrt sich der Tresor automatisch.

Beim Update von Encoder by Maximilian übernimmt Ordnern den vorhandenen Tresor. Der Tresor liegt unter `%LOCALAPPDATA%\Encoder by Maximilian\vault`. Im Explorer sind dort verschlüsselte Dateien mit internen Namen sichtbar. Originale bleiben beim Import an ihrem bisherigen Speicherort. Beim Export entsteht eine unverschlüsselte Kopie. Bewahre das Passwort sicher auf, da es keinen Passwort-Reset gibt.

Über **Sicherung erstellen** kannst du eine verschlüsselte `.encvault`-Datei auf einem anderen Laufwerk speichern. Beim Einrichten eines leeren Tresors steht **Aus Sicherung wiederherstellen** zur Verfügung. Benötigt wird das Passwort, das beim Erstellen der Sicherung galt.

Der Installer installiert für das aktuelle Windows-Konto. Standardmäßig liegt der Programmordner unter `%LOCALAPPDATA%\Programs\Ordnern` auf dem Windows-Laufwerk. Im Installer kannst du einen anderen leeren Ordner auswählen. Über **Einstellungen → Apps → Installierte Apps** entfernst du den Programmordner, seine Verknüpfungen und den Deinstallationseintrag. Der separate Tresor bleibt erhalten.

## Dateien und Medien

- **Tresor durchsuchen** findet Dateien und Ordner über ihren Namen oder Pfad.
- **Umbenennen / Verschieben** ändert den Namen oder Zielordner eines ausgewählten Eintrags.
- PDFs bis 128 MiB öffnen sich im Tresorfenster mit Seitenwechsel. Bilder lassen sich mit **+**, **−** und **Einpassen** skalieren.
- Der Videoplayer bietet **Dauerschleife**, **90° drehen** und **Zoom**. Vergrößerte Videos kannst du mit gedrückter Maustaste verschieben.

## Updates

Die installierte App prüft beim Start das neueste stabile GitHub Release. Über **Nach Updates suchen** kannst du die Prüfung jederzeit erneut starten. Sobald eine neuere gültig signierte Version heruntergeladen und zur Installation bereit ist, schließt **Jetzt aktualisieren** die App und startet den Installer. Die Installation startet auch beim normalen Schließen. Die Prüfung verwendet den eingebauten öffentlichen RSA-Schlüssel und den im signierten Manifest hinterlegten SHA-256-Digest. Der Tresorinhalt und das Passwort werden dabei nicht übertragen. Der Windows-Installer kann unabhängig davon eine SmartScreen-Meldung anzeigen, da die Release-Signatur keine Windows-Authenticode-Signatur ist.

## Build und Veröffentlichung

Benötigt werden das .NET-10-SDK, NSIS 3 und OpenSSL. Setze für jede Version eine höhere dreiteilige Versionsnummer und führe in PowerShell im Projektordner aus:

```powershell
./scripts/Build-Release.ps1 -Version 1.0.0 -SigningKey <Pfad-zum-privaten-Updateschluessel>
```

Hänge die drei erzeugten Dateien aus `out/release` gemeinsam an das stabile Release mit dem passenden Tag (z. B. `v1.0.0`). Mit einer auf dein Konto angemeldeten GitHub CLI kann das Skript die Dateien mit `-Publish` direkt veröffentlichen. Halte den privaten Update-Schlüssel außerhalb des privaten oder öffentlichen Repositories und außerhalb der Release-Dateien. Für Releases über GitHub Actions hinterlegst du den privaten Schlüssel als Repository-Secret `ENCODER_RELEASE_SIGNING_KEY` und startest den Workflow **Windows-Release erstellen** mit der neuen Version. Der passende öffentliche Schlüssel liegt in `src/Encoder.App/release-public.pem`.

Tresorprüfungen ausführen:

```powershell
dotnet run --project tests/Encoder.Checks -c Release
```

Das Tresorformat verschlüsselt den Index und die Dateiblöcke mit AES-256-GCM. Der Hauptschlüssel wird mit PBKDF2-HMAC-SHA256 aus dem Passwort und einem zufälligen Salt abgeleitet. Pro Datei wird ein eigener Schlüssel abgeleitet.
