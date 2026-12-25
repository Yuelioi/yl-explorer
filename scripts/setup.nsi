
Unicode True
RequestExecutionLevel user
!ifdef LITE
  !define APP_NAME "YL-Explorer 月离文件管理器（轻量版）"
!else
  !define APP_NAME "YL-Explorer 月离文件管理器"
!endif
Name "${APP_NAME}"
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"

!ifndef PRODUCT_VERSION
  !define PRODUCT_VERSION "0.9.13"
!endif
!ifndef TEST_BUILD
  !define APP_KEY "Software\Yueli\YL-Explorer\Install"
  !define REMOVE_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\YL-Explorer"
!else
  !define APP_KEY "Software\YL-Explorer.SetupTest\Install"
  !define REMOVE_KEY "Software\YL-Explorer.SetupTest\Uninstall"
!endif

InstallDir "$LOCALAPPDATA\Programs\Yueli\YL-Explorer"
InstallDirRegKey HKCU "${APP_KEY}" "Path"
OutFile "${SETUP_OUTPUT}"
; MUI2 emits Icon and UninstallIcon when it expands the first page.
!define MUI_ICON "..\src\YL-Explorer\app.ico"
!define MUI_UNICON "${MUI_ICON}"
VIProductVersion "${PRODUCT_VERSION}.0"
VIAddVersionKey "ProductName" "${APP_NAME}"
VIAddVersionKey "FileDescription" "${APP_NAME}安装程序"
VIAddVersionKey "CompanyName" "Yueli"
VIAddVersionKey "LegalCopyright" "Yueli"
VIAddVersionKey "FileVersion" "${PRODUCT_VERSION}"
VIAddVersionKey "ProductVersion" "${PRODUCT_VERSION}"
SetCompressor /SOLID lzma

!ifdef LITE
  !define MUI_DIRECTORYPAGE_TEXT_TOP "轻量版需要 .NET 10 桌面运行时（x64）。请先退出月离文件管理器。$\r$\n$\r$\n选择原安装目录即可升级，标签、书签和设置会保留。"
!endif
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "$(SetupDoneTitle)"
!define MUI_FINISHPAGE_TEXT "$(SetupDoneText)"
!define MUI_FINISHPAGE_RUN "$INSTDIR\YL-Explorer.exe"
!define MUI_FINISHPAGE_RUN_TEXT "$(SetupRun)"
!define MUI_FINISHPAGE_LINK "$(SetupGuide)"
!define MUI_FINISHPAGE_LINK_LOCATION "https://github.com/Yuelioi/yl-explorer/blob/main/docs/usage.md"
!define MUI_FINISHPAGE_LINK_COLOR "0067C0"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "English"

LangString SetupDoneTitle ${LANG_SIMPCHINESE} "YL-Explorer 安装完成"
LangString SetupDoneTitle ${LANG_ENGLISH} "YL-Explorer is installed"
LangString SetupDoneText ${LANG_SIMPCHINESE} "保留勾选，点击「完成」即可启动。$\r$\n下次可在开始菜单中搜索 YL-Explorer。"
LangString SetupDoneText ${LANG_ENGLISH} "Keep the box checked and click Finish to launch the app. You can also find YL-Explorer in the Start menu."
LangString SetupRun ${LANG_SIMPCHINESE} "启动 YL-Explorer 月离文件管理器"
LangString SetupRun ${LANG_ENGLISH} "Launch YL-Explorer"
LangString SetupGuide ${LANG_SIMPCHINESE} "查看使用指南（GitHub）"
LangString SetupGuide ${LANG_ENGLISH} "View the user guide on GitHub (Chinese)"

Function .onInit
  SetRegView 64
  SetShellVarContext current
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "此安装包需要 64 位 Windows。" /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP "此安装包需要 Windows 10 或更高版本。" /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}
FunctionEnd

Function un.onInit
  SetRegView 64
  SetShellVarContext current
!ifdef LITE
  System::Call 'kernel32::SetEnvironmentVariableW(w "DOTNET_DISABLE_GUI_ERRORS", w "1")'
!endif
FunctionEnd

Var NewApp
Var NewUninstaller
Var OldApp
Var OldUninstaller

; A portable copy can own the session even when the installed EXE is unlocked.
!macro CheckSession file failure
  ClearErrors
!ifdef TEST_BUILD
  ExecWait '"${file}" --check-instance setup-test' $0
!else
  ExecWait '"${file}" --check-instance' $0
!endif
  IfErrors probe_failed
  ${If} $0 == 32
    MessageBox MB_ICONSTOP "请先在 YL-Explorer 的「文件」菜单中选择「退出所有窗口」。如果程序已最小化到托盘，请从托盘退出后重试。" /SD IDOK
    Goto ${failure}
  ${EndIf}
  StrCmp $0 0 probe_done
probe_failed:
  MessageBox MB_ICONSTOP "无法检查 YL-Explorer 是否正在运行。请检查程序文件和权限后重试。" /SD IDOK
  Goto ${failure}
probe_done:
!macroend

; The install path alone is insufficient. In particular, Uninstall.exe is a
; common name in unrelated products. Check both records before moving a file.
!macro CheckOwner onConflict
  ReadRegStr $0 HKCU "${APP_KEY}" "Path"
  StrCmp $0 "$INSTDIR" 0 ${onConflict}
  ReadRegStr $0 HKCU "${REMOVE_KEY}" "UninstallString"
  StrCmp $0 '"$INSTDIR\Uninstall.exe"' 0 ${onConflict}
!macroend

; Stage the two previous files on the same volume. Keep their names only
; after successful moves, so a failed second move can undo the first.
!macro HoldExisting filename saved
  ${If} ${FileExists} "$INSTDIR\${filename}"
    StrCpy $1 "$INSTDIR\${filename}"
    ; A running EXE may allow a rename, but must not be upgraded while in use.
    System::Call 'kernel32::CreateFileW(w r1, i 0x40010000, i 7, p 0, i 3, i 0, p 0) p.r0'
    StrCmp $0 -1 restore_files
    System::Call 'kernel32::CloseHandle(p r0)'
    ClearErrors
    GetTempFileName $2 "$INSTDIR"
    IfErrors restore_files
    System::Call 'kernel32::MoveFileExW(w r1, w r2, i 9) i.r0'
    ${If} $0 == 0
      Delete "$2"
      Goto restore_files
    ${EndIf}
    StrCpy ${saved} $2
  ${EndIf}
!macroend

Section "月离文件管理器"
  StrCpy $NewApp ""
  StrCpy $NewUninstaller ""
  StrCpy $OldApp ""
  StrCpy $OldUninstaller ""
  ${If} ${FileExists} "$INSTDIR\YL-Explorer.exe"
  ${OrIf} ${FileExists} "$INSTDIR\Uninstall.exe"
    !insertmacro CheckOwner directory_conflict
  ${EndIf}
  ClearErrors
  SetOutPath "$INSTDIR"
  IfErrors install_error
  SetOverwrite on
  ; Finish extracting on the target volume before touching either installed executable.
  GetTempFileName $NewApp "$INSTDIR"
  IfErrors install_error
  File "/oname=$NewApp" "${PUBLISH_DIR}\YL-Explorer.exe"
  IfErrors install_error
!ifdef LITE
  ; Use the new apphost's own framework resolution before changing either EXE.
  ClearErrors
  IfSilent runtime_silent
  ExecWait '"$NewApp" --check-runtime-ui' $0
  Goto runtime_checked
runtime_silent:
  ExecWait '"$NewApp" --check-runtime' $0
runtime_checked:
  IfErrors install_error
  StrCmp $0 0 runtime_ready
  StrCmp $0 1602 runtime_cancelled
  Goto runtime_error
runtime_ready:
!endif
  !insertmacro CheckSession "$NewApp" session_busy
  GetTempFileName $NewUninstaller "$INSTDIR"
  IfErrors install_error
  WriteUninstaller "$NewUninstaller"
  IfErrors install_error
  ; Check again after the runtime prompt. New files must never overwrite a
  ; file that appeared between checking the directory and completing setup.
  ${If} ${FileExists} "$INSTDIR\YL-Explorer.exe"
  ${OrIf} ${FileExists} "$INSTDIR\Uninstall.exe"
    !insertmacro CheckOwner directory_conflict
    !insertmacro HoldExisting "YL-Explorer.exe" $OldApp
    !insertmacro HoldExisting "Uninstall.exe" $OldUninstaller
  ${EndIf}
  StrCpy $1 "$INSTDIR\YL-Explorer.exe"
  System::Call 'kernel32::MoveFileExW(w "$NewApp", w r1, i 8) i.r0'
  StrCmp $0 0 restore_files
  StrCpy $NewApp ""
  StrCpy $1 "$INSTDIR\Uninstall.exe"
  System::Call 'kernel32::MoveFileExW(w "$NewUninstaller", w r1, i 8) i.r0'
  ${If} $0 == 0
    Delete "$INSTDIR\YL-Explorer.exe"
    Goto restore_files
  ${EndIf}
  StrCpy $NewUninstaller ""
  StrCmp $OldApp "" +2
  Delete "$OldApp"
  StrCmp $OldUninstaller "" +2
  Delete "$OldUninstaller"
  ClearErrors
  WriteRegStr HKCU "${APP_KEY}" "Path" "$INSTDIR"
  IfErrors install_error
  WriteRegStr HKCU "${REMOVE_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKCU "${REMOVE_KEY}" "DisplayVersion" "${PRODUCT_VERSION}"
  WriteRegStr HKCU "${REMOVE_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${REMOVE_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${REMOVE_KEY}" "DisplayIcon" "$INSTDIR\YL-Explorer.exe"
  WriteRegDWORD HKCU "${REMOVE_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${REMOVE_KEY}" "NoRepair" 1
  IfErrors install_error
!ifndef TEST_BUILD
  CreateShortcut "$SMPROGRAMS\YL-Explorer 月离文件管理器.lnk" "$INSTDIR\YL-Explorer.exe"
  IfErrors install_error
!endif
  Goto install_done
!ifdef LITE
runtime_cancelled:
  Delete "$NewApp"
  SetErrorLevel 2
  Quit
runtime_error:
  Delete "$NewApp"
  MessageBox MB_ICONSTOP "轻量版无法启动，原程序未被替换。请安装或修复微软 .NET 10 桌面运行时（x64）后重试。$\r$\nhttps://dotnet.microsoft.com/download/dotnet/10.0" /SD IDOK
  SetErrorLevel 2
  Abort
!endif
session_busy:
  Delete "$NewApp"
  SetErrorLevel 1
  Abort
directory_conflict:
  StrCmp $NewApp "" +2
  Delete "$NewApp"
  StrCmp $NewUninstaller "" +2
  Delete "$NewUninstaller"
  MessageBox MB_ICONSTOP "此目录已有同名程序，无法确认是否属于月离文件管理器。请改选空文件夹，或选择原来的安装目录。" /SD IDOK
  SetErrorLevel 1
  Abort
restore_files:
  ClearErrors
  StrCmp $OldUninstaller "" +2
  Rename "$OldUninstaller" "$INSTDIR\Uninstall.exe"
  StrCmp $OldApp "" +2
  Rename "$OldApp" "$INSTDIR\YL-Explorer.exe"
  IfErrors 0 install_error
  MessageBox MB_ICONSTOP "未能还原全部文件。请保留安装目录中的临时文件，关闭占用文件的程序后再安装。$\r$\n原主程序备份 $OldApp$\r$\n原卸载程序备份 $OldUninstaller" /SD IDOK
install_error:
  StrCmp $NewApp "" +2
  Delete "$NewApp"
  StrCmp $NewUninstaller "" +2
  Delete "$NewUninstaller"
  MessageBox MB_ICONSTOP "安装未完成。请关闭月离文件管理器，检查安装目录的写入权限和可用空间，再重试。" /SD IDOK
  SetErrorLevel 1
  Abort
install_done:
SectionEnd

Section "Uninstall"
  !insertmacro CheckOwner unknown_install
  Goto owner_checked
unknown_install:
  MessageBox MB_ICONSTOP "此位置与当前账户的安装记录不符。请从 Windows 的应用列表中卸载月离文件管理器。" /SD IDOK
  SetErrorLevel 1
  Abort
owner_checked:
  IfFileExists "$INSTDIR\YL-Explorer.exe" check_route restore_failed
check_route:
  !insertmacro CheckSession "$INSTDIR\YL-Explorer.exe" un_session_busy
  ClearErrors
  ExecWait '"$INSTDIR\YL-Explorer.exe" --restore-explorer-if-current' $0
  IfErrors restore_failed
  StrCmp $0 0 remove_files restore_failed
un_session_busy:
  SetErrorLevel 1
  Abort
restore_failed:
!ifdef LITE
  MessageBox MB_ICONSTOP "无法恢复系统集成设置，卸载已停止。请确认已安装 .NET 10 桌面运行时（x64），再重新安装轻量版并恢复原设置。" /SD IDOK
!else
  MessageBox MB_ICONSTOP "无法恢复系统集成设置，卸载已停止。请重新安装到原目录，并在软件内恢复原设置后重试。" /SD IDOK
!endif
  SetErrorLevel 1
  Abort
remove_files:
  ClearErrors
  Delete "$INSTDIR\YL-Explorer.exe"
  IfErrors app_busy
  Delete "$INSTDIR\Uninstall.exe"
  ReadRegStr $1 HKCU "${APP_KEY}" "Path"
  StrCmp $1 "$INSTDIR" 0 metadata_done
!ifndef TEST_BUILD
  Delete "$SMPROGRAMS\YL-Explorer 月离文件管理器.lnk"
!endif
  DeleteRegKey HKCU "${REMOVE_KEY}"
  DeleteRegKey HKCU "${APP_KEY}"
metadata_done:
  RMDir "$INSTDIR"
  Goto remove_done
app_busy:
  MessageBox MB_ICONSTOP "请关闭已经打开的月离文件管理器，再卸载。" /SD IDOK
  SetErrorLevel 1
  Abort
remove_done:
SectionEnd
