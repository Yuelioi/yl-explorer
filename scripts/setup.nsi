
Unicode True
RequestExecutionLevel user
Name "月离文件管理器"
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"

!ifndef PRODUCT_VERSION
  !define PRODUCT_VERSION "0.2.0"
!endif
!ifndef TEST_BUILD
  !define APP_KEY "Software\YueliExplorer\Install"
  !define REMOVE_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\YueliExplorer"
!else
  !define APP_KEY "Software\YueliExplorer.SetupTest\Install"
  !define REMOVE_KEY "Software\YueliExplorer.SetupTest\Uninstall"
!endif

InstallDir "$LOCALAPPDATA\Programs\YueliExplorer"
InstallDirRegKey HKCU "${APP_KEY}" "Path"
OutFile "${SETUP_OUTPUT}"
Icon "..\src\YueliExplorer\app.ico"
UninstallIcon "..\src\YueliExplorer\app.ico"
VIProductVersion "0.2.0.0"
VIAddVersionKey "ProductName" "月离文件管理器"
VIAddVersionKey "FileDescription" "月离文件管理器安装程序"
VIAddVersionKey "LegalCopyright" "Yueli"
VIAddVersionKey "FileVersion" "${PRODUCT_VERSION}"
SetCompressor /SOLID lzma

!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "English"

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
FunctionEnd

Section "月离文件管理器"
  SetOutPath "$INSTDIR"
  SetOverwrite on
  ClearErrors
  File "/oname=YueliExplorer.exe" "${PUBLISH_DIR}\YueliExplorer.exe"
  IfErrors install_error
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  IfErrors install_error
  WriteRegStr HKCU "${APP_KEY}" "Path" "$INSTDIR"
  WriteRegStr HKCU "${REMOVE_KEY}" "DisplayName" "月离文件管理器"
  WriteRegStr HKCU "${REMOVE_KEY}" "DisplayVersion" "${PRODUCT_VERSION}"
  WriteRegStr HKCU "${REMOVE_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${REMOVE_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${REMOVE_KEY}" "DisplayIcon" "$INSTDIR\YueliExplorer.exe"
  WriteRegDWORD HKCU "${REMOVE_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${REMOVE_KEY}" "NoRepair" 1
!ifndef TEST_BUILD
  CreateShortcut "$SMPROGRAMS\月离文件管理器.lnk" "$INSTDIR\YueliExplorer.exe"
!endif
  Goto install_done
install_error:
  MessageBox MB_ICONSTOP "安装未完成。请关闭已经打开的月离文件管理器，再重试。" /SD IDOK
  SetErrorLevel 1
  Abort
install_done:
SectionEnd

Section "Uninstall"
  IfFileExists "$INSTDIR\YueliExplorer.exe" check_route restore_failed
check_route:
  ClearErrors
  ExecWait '"$INSTDIR\YueliExplorer.exe" --restore-explorer-if-current' $0
  IfErrors restore_failed
  StrCmp $0 0 remove_files restore_failed
restore_failed:
  MessageBox MB_ICONSTOP "无法核对文件夹接管状态，卸载已停止。请重新安装到原目录，并在软件内恢复原设置后重试。" /SD IDOK
  SetErrorLevel 1
  Abort
remove_files:
  ClearErrors
  Delete "$INSTDIR\YueliExplorer.exe"
  IfErrors app_busy
  Delete "$INSTDIR\Uninstall.exe"
  ReadRegStr $1 HKCU "${APP_KEY}" "Path"
  StrCmp $1 "$INSTDIR" 0 metadata_done
!ifndef TEST_BUILD
  Delete "$SMPROGRAMS\月离文件管理器.lnk"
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
