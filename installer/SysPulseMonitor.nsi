!include "MUI2.nsh"
!include "x64.nsh"

!define APP_NAME "SysPulse Monitor TEST"
!define APP_VERSION "1.4.2"
!define APP_PUBLISHER "SysPulse"
!define APP_EXE "SysPulseMonitor.TEST.exe"
!define UNINSTALL_REG "Software\Microsoft\Windows\CurrentVersion\Uninstall\SysPulseMonitorTEST"

Name "${APP_NAME} ${APP_VERSION}"
OutFile "../dist/SysPulseMonitor-Setup-${APP_VERSION}-win-x64.exe"
InstallDir "$PROGRAMFILES64\${APP_NAME}"
InstallDirRegKey HKLM "${UNINSTALL_REG}" "InstallLocation"
RequestExecutionLevel admin
Unicode True
SetCompressor /SOLID lzma

!define MUI_ICON "../src/SysPulseMonitor/Resources/app.ico"
!define MUI_UNICON "../src/SysPulseMonitor/Resources/app.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_FUNCTION "LaunchApp"
!define MUI_FINISHPAGE_RUN_TEXT "Khởi chạy ${APP_NAME} ngay / Launch ${APP_NAME}"

; Installer Pages
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

; Uninstaller Pages
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; Languages (Vietnamese default + English)
!insertmacro MUI_LANGUAGE "Vietnamese"
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "SysPulse Monitor yêu cầu Windows 10 hoặc Windows 11 (64-bit).$\r$\nSysPulse Monitor requires 64-bit Windows 10 or Windows 11."
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext all
FunctionEnd

Function LaunchApp
  SetOutPath "$INSTDIR"
  ExecShell "" "$INSTDIR\${APP_EXE}" "" SW_SHOWNORMAL
FunctionEnd

Section "SysPulse Monitor (Core)" SecCore
  SectionIn RO
  SetShellVarContext all

  ; Close any running instance cleanly before overwriting binaries
  nsExec::ExecToStack 'taskkill /IM "${APP_EXE}" /F'
  Pop $0
  Pop $1
  Sleep 600

  SetOutPath "$INSTDIR"
  File /r "../publish/installer-payload/*.*"

  ; CRITICAL: Reset Working Directory ($OUTDIR) back to $INSTDIR after File /r!
  SetOutPath "$INSTDIR"

  ; Start Menu shortcuts (All Users, Start In = $INSTDIR)
  CreateDirectory "$SMPROGRAMS\${APP_NAME}"
  CreateShortcut "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL
  CreateShortcut "$SMPROGRAMS\${APP_NAME}\Gỡ cài đặt ${APP_NAME}.lnk" "$INSTDIR\Uninstall.exe"

  ; Write Uninstaller & Add/Remove Programs entries
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  SetRegView 64
  WriteRegStr HKLM "${UNINSTALL_REG}" "DisplayName" "${APP_NAME} ${APP_VERSION}"
  WriteRegStr HKLM "${UNINSTALL_REG}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKLM "${UNINSTALL_REG}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKLM "${UNINSTALL_REG}" "DisplayIcon" "$INSTDIR\${APP_EXE}"
  WriteRegStr HKLM "${UNINSTALL_REG}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTALL_REG}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKLM "${UNINSTALL_REG}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNINSTALL_REG}" "EstimatedSize" 168000
  WriteRegDWORD HKLM "${UNINSTALL_REG}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTALL_REG}" "NoRepair" 1
SectionEnd

Section "Tạo biểu tượng Desktop / Desktop Shortcut" SecDesktop
  SetShellVarContext all
  SetOutPath "$INSTDIR"
  CreateShortcut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL
SectionEnd

Section /o "Khởi động cùng Windows / Start with Windows" SecStartup
  nsExec::ExecToStack 'schtasks.exe /Create /TN "SysPulseMonitorTestAutoStart" /TR "\"$INSTDIR\${APP_EXE}\" --minimized" /SC ONLOGON /RL HIGHEST /F'
  Pop $0
  Pop $1
SectionEnd

Section "Uninstall"
  SetRegView 64
  nsExec::ExecToStack 'taskkill /IM "${APP_EXE}" /F'
  Pop $0
  Pop $1
  Sleep 600

  nsExec::ExecToStack 'schtasks.exe /Delete /TN "SysPulseMonitorTestAutoStart" /F'
  Pop $0
  Pop $1
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "SysPulseMonitorTEST"

  ; Remove shortcuts from both All Users and Current User (clean migration from older versions)
  SetShellVarContext all
  Delete "$DESKTOP\${APP_NAME}.lnk"
  RMDir /r "$SMPROGRAMS\${APP_NAME}"
  SetShellVarContext current
  Delete "$DESKTOP\${APP_NAME}.lnk"
  RMDir /r "$SMPROGRAMS\${APP_NAME}"

  RMDir /r "$INSTDIR"
  DeleteRegKey HKLM "${UNINSTALL_REG}"
SectionEnd
