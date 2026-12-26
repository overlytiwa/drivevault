Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!ifndef PAYLOAD
  !error "Specify the absolute payload path using /DPAYLOAD=..."
!endif
!ifndef OUTPUT
  !error "Specify the absolute output path using /DOUTPUT=..."
!endif
!ifndef UNINSTALL_FILES
  !error "Specify generated payload uninstall include using /DUNINSTALL_FILES=..."
!endif
Name "DriveVault"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\DriveVault"
RequestExecutionLevel user
SetCompressor /SOLID lzma
SetCompressorDictSize 32
ShowInstDetails show
ShowUninstDetails show
VIProductVersion "2.0.0.0"
VIAddVersionKey /LANG=1033 "ProductName" "DriveVault"
VIAddVersionKey /LANG=1033 "FileDescription" "DriveVault native backup utility setup"
VIAddVersionKey /LANG=1033 "FileVersion" "2.0.0"
VIAddVersionKey /LANG=1033 "ProductVersion" "2.0.0"
VIAddVersionKey /LANG=1033 "LegalCopyright" "DriveVault"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\DriveVault.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Open DriveVault"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function CheckRunning
  check_again:
  System::Call 'kernel32::OpenMutexW(i 0x00100000, i 0, w "Local\DriveVault.Native.SingleInstance") p .r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "DriveVault is still running. Wait for any backup to finish, then quit it from its notification-area icon before continuing." IDRETRY check_again
    Abort
  ${EndIf}
FunctionEnd

Function un.CheckRunning
  check_again:
  System::Call 'kernel32::OpenMutexW(i 0x00100000, i 0, w "Local\DriveVault.Native.SingleInstance") p .r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "DriveVault is still running. Wait until the backup finishes and quit it from its notification-area icon." IDRETRY check_again
    Abort
  ${EndIf}
FunctionEnd

Function .onInit
  SetShellVarContext current
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "This build requires 64-bit Windows."
    Abort
  ${EndIf}
  Call CheckRunning
FunctionEnd

Function un.onInit
  SetShellVarContext current
  Call un.CheckRunning
FunctionEnd

Section "DriveVault" SEC_APP
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  SetOverwrite on
  File /r "${PAYLOAD}/*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\DriveVault"
  CreateShortcut "$SMPROGRAMS\DriveVault\DriveVault.lnk" "$INSTDIR\DriveVault.exe" "" "$INSTDIR\DriveVault.exe"
  CreateShortcut "$SMPROGRAMS\DriveVault\Uninstall DriveVault.lnk" "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\DriveVault" "DisplayName" "DriveVault"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\DriveVault" "DisplayVersion" "2.0.0"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\DriveVault" "Publisher" "DriveVault"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\DriveVault" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\DriveVault" "DisplayIcon" "$INSTDIR\DriveVault.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\DriveVault" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\DriveVault" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\DriveVault" "NoRepair" 1
  ; Preserve an explicit previous startup opt-in, but never enable it on a fresh install.
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "DriveVault"
  ${If} $0 != ""
    WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "DriveVault" '$\"$INSTDIR\DriveVault.exe$\" --background'
  ${EndIf}
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  Call un.CheckRunning
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "DriveVault"
  ${If} $0 == '$\"$INSTDIR\DriveVault.exe$\" --background'
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "DriveVault"
  ${EndIf}
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\DriveVault"
  Delete "$SMPROGRAMS\DriveVault\DriveVault.lnk"
  Delete "$SMPROGRAMS\DriveVault\Uninstall DriveVault.lnk"
  RMDir "$SMPROGRAMS\DriveVault"
  ; The generated list deletes only installed application files.
  ; %APPDATA%\drivevault and all external vaults remain untouched.
  !include "${UNINSTALL_FILES}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
