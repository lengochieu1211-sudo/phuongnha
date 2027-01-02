!include "MUI2.nsh"
!include "x64.nsh"
!include "WordFunc.nsh"

!define APP_NAME "SysPulse Monitor TEST"
!define APP_VERSION "1.4.51"
!define APP_PUBLISHER "SysPulse"
!define APP_EXE "SysPulseMonitor.TEST.exe"
!define UNINSTALL_REG "Software\Microsoft\Windows\CurrentVersion\Uninstall\SysPulseMonitorTEST"

!ifdef FULL_SETUP
Name "${APP_NAME} ${APP_VERSION}"
!else
Name "${APP_NAME} ${APP_VERSION}"
!endif
!ifndef OUTPUT_FILE
!ifdef FULL_SETUP
!define OUTPUT_FILE "../dist/SysPulseMonitor-Setup-${APP_VERSION}-win-x64.exe"
!else
!define OUTPUT_FILE "../dist/SysPulseMonitor-Compact-Update-${APP_VERSION}-win-x64.exe"
!endif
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
!ifdef FULL_SETUP
Var FullRepair
!define MUI_PAGE_CUSTOMFUNCTION_PRE FullDirectoryPre
!insertmacro MUI_PAGE_DIRECTORY
!endif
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

!ifdef FULL_SETUP
LangString DriverFinishText ${LANG_VIETNAMESE} "Cài đặt SysPulse hoàn tất. Bộ cài PawnIO chính thức đã được tích hợp. Mở SysPulse bình thường, vào CPU để tùy chọn cài trình điều khiển PawnIO ngoại tuyến (không tự cài)."
LangString DriverFinishText ${LANG_ENGLISH} "SysPulse installation is complete. The official PawnIO installer is embedded. Open SysPulse normally, choose CPU > PawnIO driver to optionally install offline (not installed automatically)."
!else
LangString DriverFinishText ${LANG_VIETNAMESE} "Cập nhật gọn hoàn tất. Giữ nguyên giọng đã cài, dữ liệu và lựa chọn. Không tải mạng; nếu thiếu R2, cần bộ cài đầy đủ cùng phiên bản hoặc mới hơn."
LangString DriverFinishText ${LANG_ENGLISH} "Compact update complete. Existing voice packs, data and choices are preserved. No runtime downloads; missing R2 requires full same-or-newer Setup."
!endif

LangString WrongPlatform ${LANG_VIETNAMESE} "SysPulse Monitor yêu cầu Windows 10 hoặc Windows 11 (64-bit)."
LangString WrongPlatform ${LANG_ENGLISH} "SysPulse Monitor requires 64-bit Windows 10 or Windows 11."
LangString NewerInstalled ${LANG_VIETNAMESE} "Phiên bản đang cài mới hơn. Không hạ cấp."
LangString NewerInstalled ${LANG_ENGLISH} "A newer version is installed. No downgrade."
LangString ExistingRequired ${LANG_VIETNAMESE} "Bản cập nhật gọn cần SysPulse TEST đã cài đặt."
LangString ExistingRequired ${LANG_ENGLISH} "Compact update requires an installed SysPulse TEST."
LangString ExistingMissing ${LANG_VIETNAMESE} "Không tìm thấy chương trình đã cài."
LangString ExistingMissing ${LANG_ENGLISH} "Existing application not found."
LangString VersionRequired ${LANG_VIETNAMESE} "Cần SysPulse TEST 1.4.x trở lên."
LangString VersionRequired ${LANG_ENGLISH} "SysPulse TEST 1.4.x or later is required."
LangString CloseBeforeInstall ${LANG_VIETNAMESE} "Vui lòng thoát SysPulse Monitor trước khi cài đặt."
LangString CloseBeforeInstall ${LANG_ENGLISH} "Exit SysPulse Monitor before installing."
LangString un.CloseBeforeUninstall ${LANG_VIETNAMESE} "Vui lòng thoát SysPulse Monitor trước khi gỡ cài đặt."
LangString un.CloseBeforeUninstall ${LANG_ENGLISH} "Exit SysPulse Monitor before uninstalling."
LangString CoreSectionText ${LANG_VIETNAMESE} "SysPulse Monitor (thành phần chính)"
LangString CoreSectionText ${LANG_ENGLISH} "SysPulse Monitor (Core)"
LangString DesktopSectionText ${LANG_VIETNAMESE} "Tạo biểu tượng trên màn hình"
LangString DesktopSectionText ${LANG_ENGLISH} "Create desktop shortcut"
LangString StartupSectionText ${LANG_VIETNAMESE} "Khởi động cùng Windows"
LangString StartupSectionText ${LANG_ENGLISH} "Start with Windows"
LangString UninstallShortcutText ${LANG_VIETNAMESE} "Gỡ cài đặt"
LangString UninstallShortcutText ${LANG_ENGLISH} "Uninstall"

Function .onInit
  ${IfNot} ${Silent}
    !insertmacro MUI_LANGDLL_DISPLAY
  ${EndIf}
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "$(WrongPlatform)"
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext all
!ifdef FULL_SETUP
  StrCpy $FullRepair 0
  ReadRegStr $1 HKLM "${UNINSTALL_REG}" "DisplayVersion"
  ${If} $1 != ""
    ${VersionCompare} "$1" "${APP_VERSION}" $2
    ${If} $2 == 1
      MessageBox MB_OK|MB_ICONSTOP "$(NewerInstalled)" /SD IDOK
      SetErrorLevel 6
      Abort
    ${EndIf}
    ; InstallDirRegKey may be resolved before SetRegView 64. For repair,
    ; use the exact registered x64 path, including custom install directories.
    ReadRegStr $0 HKLM "${UNINSTALL_REG}" "InstallLocation"
    ${If} $0 == ""
      MessageBox MB_OK|MB_ICONSTOP "$(ExistingMissing)" /SD IDOK
      SetErrorLevel 5
      Abort
    ${EndIf}
    StrCpy $INSTDIR "$0"
    StrCpy $FullRepair 1
  ${EndIf}
!else
  ReadRegStr $0 HKLM "${UNINSTALL_REG}" "InstallLocation"
  ReadRegStr $1 HKLM "${UNINSTALL_REG}" "DisplayVersion"
  ${If} $0 == ""
  ${OrIf} $1 == ""
    MessageBox MB_OK|MB_ICONSTOP "$(ExistingRequired)" /SD IDOK
    SetErrorLevel 5
    Abort
  ${EndIf}
  IfFileExists "$0\${APP_EXE}" +4 0
    MessageBox MB_OK|MB_ICONSTOP "$(ExistingMissing)" /SD IDOK
    SetErrorLevel 5
    Abort
  ${VersionCompare} "$1" "${APP_VERSION}" $2
  ${If} $2 == 1
    MessageBox MB_OK|MB_ICONSTOP "$(NewerInstalled)" /SD IDOK
    SetErrorLevel 6
    Abort
  ${EndIf}
  ${VersionCompare} "$1" "1.4.0" $2
  ${If} $2 == 2
    MessageBox MB_OK|MB_ICONSTOP "$(VersionRequired)" /SD IDOK
    SetErrorLevel 5
    Abort
  ${EndIf}
  StrCpy $INSTDIR "$0"
!endif
FunctionEnd

!ifdef FULL_SETUP
Function FullDirectoryPre
  ; Existing installs always repair in place instead of exposing a second path.
  ${If} $FullRepair == 1
    Abort
  ${EndIf}
FunctionEnd
!endif

; Never force-close a running monitor: exit normally before setup to
; preserve pending settings and logs.
Function CheckRunning
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\SysPulseMonitor_SingleInstance_v2") p .r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONEXCLAMATION "$(CloseBeforeInstall)"
    SetErrorLevel 2
    Abort
  ${EndIf}
FunctionEnd

Function un.onInit
  SetRegView 64
  ReadRegStr $0 HKLM "${UNINSTALL_REG}" "InstallerLanguage"
  ${If} $0 == ${LANG_VIETNAMESE}
  ${OrIf} $0 == ${LANG_ENGLISH}
    StrCpy $LANGUAGE "$0"
  ${EndIf}
FunctionEnd

Function un.CheckRunning
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\SysPulseMonitor_SingleInstance_v2") p .r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONEXCLAMATION "$(un.CloseBeforeUninstall)"
    SetErrorLevel 2
    Abort
  ${EndIf}
FunctionEnd


Section "$(CoreSectionText)" SecCore
  SectionIn RO
  SetShellVarContext all

  Call CheckRunning

  SetOverwrite on
  SetOutPath "$INSTDIR"
  !include "payload-install.nsh"

  ; CRITICAL: Reset Working Directory ($OUTDIR) back to $INSTDIR after File /r!
  SetOutPath "$INSTDIR"

  ; Start Menu shortcuts (All Users, Start In = $INSTDIR)
  CreateDirectory "$SMPROGRAMS\${APP_NAME}"
  CreateShortcut "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL
  Delete "$SMPROGRAMS\${APP_NAME}\Gỡ cài đặt ${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\Uninstall ${APP_NAME}.lnk"
  CreateShortcut "$SMPROGRAMS\${APP_NAME}\$(UninstallShortcutText) ${APP_NAME}.lnk" "$INSTDIR\Uninstall.exe"

  ; Write Uninstaller & Add/Remove Programs entries
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  SetRegView 64
  WriteRegStr HKLM "${UNINSTALL_REG}" "DisplayName" "${APP_NAME} ${APP_VERSION}"
  WriteRegStr HKLM "${UNINSTALL_REG}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKLM "${UNINSTALL_REG}" "InstallerLanguage" "$LANGUAGE"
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

Section "$(DesktopSectionText)" SecDesktop
  SetShellVarContext all
  SetOutPath "$INSTDIR"
  CreateShortcut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL
SectionEnd

!ifdef FULL_SETUP
Section /o "$(StartupSectionText)" SecStartup
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "SysPulseMonitorTEST" '"$INSTDIR\${APP_EXE}" --minimized'
SectionEnd
!endif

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
