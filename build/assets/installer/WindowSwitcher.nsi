; Window Switcher - NSIS installer
; Build via: makensis /DAPP_VERSION=<version> /DPUBLISH_DIR=... /DPUBLISH_GLOB=... /DOUT_FILE=... scripts\assets\installer\WindowSwitcher.nsi

!include "MUI2.nsh"
!include "FileFunc.nsh"

!define APP_NAME "Window Switcher"
!define APP_PUBLISHER "Window Switcher"
!define APP_EXE "WindowSwitcher.exe"
!define APP_ICON_REL "Assets\\WS_logo.ico"
!define APP_REG_KEY "Software\${APP_PUBLISHER}\${APP_NAME}"
; Must match the single-instance mutex in Program.cs.
!define APP_MUTEX "{8A6F0BA4-B5B1-45fd-A8CF-71F04B6BDE8F}"

Var UpdateMutex

!ifndef APP_VERSION
!error "APP_VERSION is required. Pass /DAPP_VERSION=x.y.z"
!endif

!ifndef PUBLISH_DIR
!error "PUBLISH_DIR is required. Pass /DPUBLISH_DIR=path_to_dotnet_publish_output"
!endif

!ifndef PUBLISH_GLOB
!error "PUBLISH_GLOB is required. Pass /DPUBLISH_GLOB=path_to_dotnet_publish_output_with_wildcard"
!endif

!ifndef OUT_FILE
!define OUT_FILE "WindowSwitcher-setup.exe"
!endif

OutFile "${OUT_FILE}"
InstallDir "$LOCALAPPDATA\\WindowSwitcher"
InstallDirRegKey HKCU "${APP_REG_KEY}" "InstallDir"
RequestExecutionLevel user

Name "${APP_NAME} ${APP_VERSION}"

!define MUI_ABORTWARNING
!define MUI_ICON "../../../src/WindowSwitcher/Assets/WS_logo.ico"
!define MUI_UNICON "../../../src/WindowSwitcher/Assets/WS_logo.ico"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

Function .onInit
  StrCpy $UpdateMutex 0
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/UPDATEPID=" $0
  IfErrors done
  IfSilent +2
  Abort
  IntCmp $0 0 failed failed +1

  ; Wait for the running app to finish saving settings and release its files.
  System::Call 'kernel32::OpenProcess(i 0x00100000, i 0, i r0) p.r1 ?e'
  Pop $2
  StrCmp $1 0 processMissing
  System::Call 'kernel32::WaitForSingleObject(p r1, i 120000) i.r2'
  System::Call 'kernel32::CloseHandle(p r1)'
  StrCmp $2 0 acquireMutex failed

processMissing:
  ; ERROR_INVALID_PARAMETER means the process has already exited.
  StrCmp $2 87 acquireMutex failed

acquireMutex:
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "${APP_MUTEX}") p.r1'
  StrCmp $1 0 failed
  System::Call 'kernel32::WaitForSingleObject(p r1, i 0) i.r2'
  StrCmp $2 0 lockAcquired
  StrCmp $2 128 lockAcquired failed

lockAcquired:
  StrCpy $UpdateMutex $1
  ClearErrors
  ReadRegStr $INSTDIR HKCU "${APP_REG_KEY}" "InstallDir"
  IfErrors failed
  IfFileExists "$INSTDIR\${APP_EXE}" done failed

failed:
  Call ReleaseUpdateMutex
  MessageBox MB_OK|MB_ICONSTOP "Could not start the Window Switcher update. Close Window Switcher and run the installer again."
  SetErrorLevel 1
  Abort

done:
FunctionEnd

Function .onInstSuccess
  StrCmp $UpdateMutex 0 done
  Call ReleaseUpdateMutex
  ClearErrors
  Exec '"$INSTDIR\${APP_EXE}"'
  IfErrors 0 done
  MessageBox MB_OK|MB_ICONEXCLAMATION "Window Switcher was updated. Open it again from the Start menu."
done:
FunctionEnd

Function .onInstFailed
  StrCmp $UpdateMutex 0 done
  Call ReleaseUpdateMutex
  MessageBox MB_OK|MB_ICONSTOP "The Window Switcher update failed. Run the installer again to repair the installation."
done:
FunctionEnd

Function ReleaseUpdateMutex
  StrCmp $UpdateMutex 0 done
  System::Call 'kernel32::ReleaseMutex(p $UpdateMutex)'
  System::Call 'kernel32::CloseHandle(p $UpdateMutex)'
  StrCpy $UpdateMutex 0
done:
FunctionEnd

Section "Install" SecInstall
  ClearErrors
  SetOutPath "$INSTDIR"
  IfErrors installFailed
  File /r "${PUBLISH_GLOB}"
  IfErrors 0 filesInstalled
installFailed:
  SetErrorLevel 1
  Abort

filesInstalled:
  ; Registry: remember install dir
  WriteRegStr HKCU "${APP_REG_KEY}" "InstallDir" "$INSTDIR"

  ; Shortcuts
  CreateDirectory "$SMPROGRAMS\\${APP_NAME}"
  CreateShortCut "$SMPROGRAMS\\${APP_NAME}\\${APP_NAME}.lnk" "$INSTDIR\\${APP_EXE}" "" "$INSTDIR\\${APP_ICON_REL}"
  CreateShortCut "$DESKTOP\\${APP_NAME}.lnk" "$INSTDIR\\${APP_EXE}" "" "$INSTDIR\\${APP_ICON_REL}"

  ; Uninstall registration
  WriteUninstaller "$INSTDIR\\Uninstall.exe"
  WriteRegStr HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${APP_NAME}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${APP_NAME}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${APP_NAME}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${APP_NAME}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${APP_NAME}" "DisplayIcon" "$INSTDIR\\${APP_ICON_REL}"
  WriteRegStr HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${APP_NAME}" "UninstallString" "$\"$INSTDIR\\Uninstall.exe$\""
  WriteRegDWORD HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${APP_NAME}" "NoModify" 1
  WriteRegDWORD HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${APP_NAME}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  Delete "$DESKTOP\\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\\${APP_NAME}\\${APP_NAME}.lnk"
  RMDir "$SMPROGRAMS\\${APP_NAME}"

  DeleteRegKey HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\${APP_NAME}"
  DeleteRegKey HKCU "${APP_REG_KEY}"

  RMDir /r "$INSTDIR"
SectionEnd
