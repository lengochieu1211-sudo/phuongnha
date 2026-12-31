!include "MUI2.nsh"
!include "x64.nsh"

!define APP_NAME "SysPulse Monitor TEST"
!define APP_VERSION "1.4.15"
!define APP_PUBLISHER "SysPulse"
!define APP_EXE "SysPulseMonitor.TEST.exe"
!define UNINSTALL_REG "Software\Microsoft\Windows\CurrentVersion\Uninstall\SysPulseMonitorTEST"

Name "${APP_NAME} ${APP_VERSION}"
!ifndef OUTPUT_FILE
!define OUTPUT_FILE "../dist/SysPulseMonitor-Setup-${APP_VERSION}-win-x64.exe"
!endif
OutFile "${OUTPUT_FILE}"
InstallDir "$PROGRAMFILES64\${APP_NAME}"
InstallDirRegKey HKLM "${UNINSTALL_REG}" "InstallLocation"
RequestExecutionLevel admin
Unicode True
SetCompressor /SOLID lzma

!define MUI_ICON "../src/SysPulseMonitor/Resources/app.ico"
!define MUI_UNICON "../src/SysPulseMonitor/Resources/app.ico"
!define MUI_ABORTWARNING

; Installer Pages
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TEXT "$(DriverFinishText)"
!insertmacro MUI_PAGE_FINISH

; Uninstaller Pages
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; Languages (Vietnamese default + English)
!insertmacro MUI_LANGUAGE "Vietnamese"
!insertmacro MUI_LANGUAGE "English"

LangString DriverFinishText ${LANG_VIETNAMESE} "Cài đặt SysPulse hoàn tất. Bộ cài PawnIO chính thức đã được tích hợp. Mở SysPulse bình thường, vào CPU > Driver PawnIO để tùy chọn cài driver ngoại tuyến (không tự cài)."
LangString DriverFinishText ${LANG_ENGLISH} "SysPulse installation is complete. The official PawnIO installer is embedded. Open SysPulse normally, choose CPU > PawnIO driver to optionally install offline (not installed automatically)."

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "SysPulse Monitor yêu cầu Windows 10 hoặc Windows 11 (64-bit).$\r$\nSysPulse Monitor requires 64-bit Windows 10 or Windows 11."
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext all
FunctionEnd

; Never force-close a running monitor: exit normally before setup to
; preserve pending settings and logs.
Function CheckRunning
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\SysPulseMonitor_SingleInstance_v2") p .r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONEXCLAMATION "Vui lòng thoát SysPulse Monitor trước khi cài đặt. / Exit SysPulse Monitor before installing."
    SetErrorLevel 2
    Abort
  ${EndIf}
FunctionEnd

Function un.CheckRunning
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\SysPulseMonitor_SingleInstance_v2") p .r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONEXCLAMATION "Vui lòng thoát SysPulse Monitor trước khi gỡ cài đặt. / Exit SysPulse Monitor before uninstalling."
    SetErrorLevel 2
    Abort
  ${EndIf}
FunctionEnd


Section "SysPulse Monitor (Core)" SecCore
  SectionIn RO
  SetShellVarContext all

  Call CheckRunning

  SetOutPath "$INSTDIR"
  !include "payload-install.nsh"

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

  ; Retire only the exact legacy SysPulse elevated task; never create a replacement task.
  nsExec::ExecToStack 'schtasks.exe /Query /TN "SysPulseMonitorTestAutoStart"'
  Pop $0
  Pop $1
  ${If} $0 == 0
    nsExec::ExecToStack 'schtasks.exe /Delete /TN "SysPulseMonitorTestAutoStart" /F'
    Pop $0
    Pop $1
    ${If} $0 == 0
      WriteRegDWORD HKLM "${UNINSTALL_REG}" "RetiredLegacyStartupTask" 1
    ${EndIf}
  ${EndIf}
SectionEnd

Section "Tạo biểu tượng Desktop / Desktop Shortcut" SecDesktop
  SetShellVarContext all
  SetOutPath "$INSTDIR"
  CreateShortcut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL
SectionEnd

Section /o "Khởi động cùng Windows / Start with Windows" SecStartup
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "SysPulseMonitorTEST" '"$INSTDIR\${APP_EXE}" --minimized'
SectionEnd

Section "Uninstall"
  SetRegView 64
  Call un.CheckRunning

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

  ; Delete only files shipped in this installer; leave unrelated files and user data.
  !include "payload-uninstall.nsh"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  DeleteRegKey HKLM "${UNINSTALL_REG}"
SectionEnd
