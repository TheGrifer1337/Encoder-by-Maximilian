Unicode True
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "x64.nsh"

!ifndef APP_EXE
    !error "Define APP_EXE with the published application path."
!endif
!ifndef OUT_EXE
    !define OUT_EXE "Encoder-by-Maximilian-Setup.exe"
!endif
!ifndef VERSION
    !define VERSION "1.0.0"
!endif

!define PRODUCT "Ordnern"
!define LEGACY_PRODUCT "Encoder by Maximilian"
!define APP "Encoder-by-Maximilian.exe"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\EncoderByMaximilian"
!define MUI_ICON "safe.ico"
!define MUI_UNICON "safe.ico"
!define MUI_ABORTWARNING

Name "${PRODUCT}"
OutFile "${OUT_EXE}"
InstallDir "$LOCALAPPDATA\Programs\${PRODUCT}"
InstallDirRegKey HKCU "${KEY}" "InstallLocation"
RequestExecutionLevel user
SetCompressor /SOLID lzma
VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1031 "ProductName" "${PRODUCT}"
VIAddVersionKey /LANG=1031 "FileDescription" "Windows-Installer für ${PRODUCT}"
VIAddVersionKey /LANG=1031 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1031 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1031 "CompanyName" "Maximilian"
VIAddVersionKey /LANG=1031 "LegalCopyright" "Maximilian"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "German"

Var Installed
Var Guard

Function .onInit
    ${IfNot} ${RunningX64}
        MessageBox MB_ICONSTOP "${PRODUCT} benötigt Windows mit 64 Bit." /SD IDOK
        SetErrorLevel 1
        Quit
    ${EndIf}
    SetRegView 64
    ReadRegStr $Installed HKCU "${KEY}" "InstallLocation"
    ${GetParameters} $R0
    ClearErrors
    ${GetOptions} $R0 "/UPDATE" $R1
    ${IfNot} ${Errors}
        ${If} $Installed == ""
            SetErrorLevel 1
            Quit
        ${EndIf}
        StrCpy $INSTDIR $Installed
        Sleep 2000
    ${EndIf}
FunctionEnd

Function .onVerifyInstDir
    ${If} $Installed != ""
    ${AndIf} $INSTDIR != $Installed
        Abort
    ${EndIf}
    StrLen $0 "$LOCALAPPDATA\${LEGACY_PRODUCT}\"
    StrCpy $1 "$INSTDIR\" $0
    ${If} $1 == "$LOCALAPPDATA\${LEGACY_PRODUCT}\"
        Abort
    ${EndIf}
    ${If} $Installed == ""
    ${AndIf} ${FileExists} "$INSTDIR\*.*"
        FindFirst $0 $1 "$INSTDIR\*"
        ${DoWhile} $1 != ""
            ${If} $1 != "."
            ${AndIf} $1 != ".."
                FindClose $0
                Abort
            ${EndIf}
            FindNext $0 $1
        ${Loop}
        FindClose $0
    ${EndIf}
FunctionEnd

Section "${PRODUCT}" Main
    SetShellVarContext current
    Call .onVerifyInstDir
    SetOutPath "$INSTDIR"
    ClearErrors
    FileOpen $Guard "$INSTDIR\.encoder-install" w
    IfErrors installError
    ClearErrors
    File /oname=Encoder-next.exe "${APP_EXE}"
    IfErrors installError
    IfFileExists "$INSTDIR\${APP}" 0 replace
    Delete "$INSTDIR\Encoder-previous.exe"
    ClearErrors
    Rename "$INSTDIR\${APP}" "$INSTDIR\Encoder-previous.exe"
    IfErrors installError
replace:
    ClearErrors
    Rename "$INSTDIR\Encoder-next.exe" "$INSTDIR\${APP}"
    IfErrors installError
    ClearErrors
    WriteUninstaller "$INSTDIR\Deinstallieren.exe"
    IfErrors undo
    WriteRegStr HKCU "${KEY}" "DisplayName" "${PRODUCT}"
    WriteRegStr HKCU "${KEY}" "Publisher" "Maximilian"
    WriteRegStr HKCU "${KEY}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKCU "${KEY}" "DisplayIcon" "$\"$WINDIR\explorer.exe$\",0"
    WriteRegStr HKCU "${KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${KEY}" "UninstallString" "$\"$INSTDIR\Deinstallieren.exe$\""
    WriteRegDWORD HKCU "${KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${KEY}" "NoRepair" 1
    CreateDirectory "$SMPROGRAMS\${PRODUCT}"
    CreateShortcut "$SMPROGRAMS\${PRODUCT}\${PRODUCT}.lnk" "$INSTDIR\${APP}" "" "$WINDIR\explorer.exe" 0
    CreateShortcut "$DESKTOP\${PRODUCT}.lnk" "$INSTDIR\${APP}" "" "$WINDIR\explorer.exe" 0
    Delete "$DESKTOP\${LEGACY_PRODUCT}.lnk"
    Delete "$SMPROGRAMS\${LEGACY_PRODUCT}\${LEGACY_PRODUCT}.lnk"
    RMDir "$SMPROGRAMS\${LEGACY_PRODUCT}"
    Delete "$INSTDIR\Encoder-previous.exe"
    FileClose $Guard
    Delete "$INSTDIR\.encoder-install"
    Goto finished
undo:
    Delete "$INSTDIR\${APP}"
installError:
    IfFileExists "$INSTDIR\${APP}" +2
    Rename "$INSTDIR\Encoder-previous.exe" "$INSTDIR\${APP}"
    Delete "$INSTDIR\Encoder-next.exe"
    ${If} $Guard != ""
        FileClose $Guard
        Delete "$INSTDIR\.encoder-install"
    ${EndIf}
    MessageBox MB_ICONSTOP "Die Installation konnte nicht abgeschlossen werden. Schließe ${PRODUCT} und prüfe den Installationsordner." /SD IDOK
    SetErrorLevel 1
    Abort
finished:
SectionEnd

Section "Uninstall"
    SetShellVarContext current
    SetRegView 64
    SetOutPath "$TEMP"
    ClearErrors
    Delete "$INSTDIR\${APP}"
    IfErrors blocked
    Delete "$INSTDIR\Encoder-next.exe"
    Delete "$INSTDIR\Encoder-previous.exe"
    Delete "$INSTDIR\.encoder-install"
    Delete "$INSTDIR\Deinstallieren.exe"
    Delete "$DESKTOP\${PRODUCT}.lnk"
    Delete "$SMPROGRAMS\${PRODUCT}\${PRODUCT}.lnk"
    RMDir "$SMPROGRAMS\${PRODUCT}"
    DeleteRegKey HKCU "${KEY}"
    RMDir "$INSTDIR"
    Goto done
blocked:
    MessageBox MB_ICONSTOP "Schließe ${PRODUCT}, bevor du das Programm deinstallierst." /SD IDOK
    SetErrorLevel 1
    Abort
done:
SectionEnd
