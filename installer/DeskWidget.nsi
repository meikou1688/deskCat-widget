Unicode true
!include "MUI2.nsh"
!include "FileFunc.nsh"
!include "LogicLib.nsh"

!define APPNAME "桌面小工具"
!define APPID "DeskWidget"
; 1.0.0 的安裝程式把這份腳本當成 Windows-1252 讀取，捷徑名稱因此變成亂碼。
; 這是當時寫進去的亂碼名稱，用來在安裝與移除時清掉舊捷徑。
!define BADNAME "${U+00E6}${U+00A1}${U+0152}${U+00E9}${U+009D}${U+00A2}${U+00E5}${U+00B0}${U+008F}${U+00E5}${U+00B7}${U+00A5}${U+00E5}${U+2026}${U+00B7}"
!ifndef VERSION
  !define VERSION "1.0.1"
!endif
!define PUBLISHER "Meikou Live Studio"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APPID}"
!define RUNKEY "Software\Microsoft\Windows\CurrentVersion\Run"

Name "${APPNAME}"
OutFile "${OUTFILE}"
InstallDir "$LOCALAPPDATA\Programs\${APPID}"
InstallDirRegKey HKCU "${UNINSTKEY}" "InstallLocation"
RequestExecutionLevel user
SetCompressor /SOLID lzma
ManifestDPIAware true
BrandingText "${PUBLISHER}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=0 "ProductName" "${APPNAME}"
VIAddVersionKey /LANG=0 "CompanyName" "${PUBLISHER}"
VIAddVersionKey /LANG=0 "LegalCopyright" "© 2026 ${PUBLISHER}. All rights reserved."
VIAddVersionKey /LANG=0 "FileDescription" "${APPNAME} 安裝程式"
VIAddVersionKey /LANG=0 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=0 "ProductVersion" "${VERSION}"

!define MUI_ICON "${SRC}\Assets\app.ico"
!define MUI_UNICON "${SRC}\Assets\app.ico"
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_BITMAP "${SRC}\installer\header.bmp"
!define MUI_HEADERIMAGE_BITMAP_STRETCH FitControl
!define MUI_WELCOMEFINISHPAGE_BITMAP "${SRC}\installer\welcome.bmp"
!define MUI_WELCOMEFINISHPAGE_BITMAP_STRETCH FitControl
!define MUI_ABORTWARNING

!define MUI_WELCOMEPAGE_TEXT "這個精靈會把 ${APPNAME} ${VERSION} 安裝到你的電腦。$\r$\n$\r$\n安裝不需要系統管理員權限，只會安裝在你的使用者帳號下。$\r$\n$\r$\n讀取 CPU 溫度需要另外的驅動程式，安裝後可以在小工具的設定裡選擇是否啟用；不啟用時其他功能都能正常使用。$\r$\n$\r$\n© 2026 ${PUBLISHER}"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\DeskWidget.exe"
!define MUI_FINISHPAGE_RUN_TEXT "立即啟動 ${APPNAME}"
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "TradChinese"

Section "${APPNAME}（必要）" SecMain
  SectionIn RO
  ; 先關閉正在執行的小工具，檔案才能更新
  nsExec::Exec 'taskkill /IM DeskWidget.exe /F'
  Sleep 800
  SetOutPath "$INSTDIR"
  File /r "${PUBLISH}\*.*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  Delete "$SMPROGRAMS\${BADNAME}.lnk"
  Delete "$DESKTOP\${BADNAME}.lnk"
  CreateShortCut "$SMPROGRAMS\${APPNAME}.lnk" "$INSTDIR\DeskWidget.exe"

  WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "${APPNAME}"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\DeskWidget.exe"
  WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINSTKEY}" "EstimatedSize" "$0"
SectionEnd

Section "桌面捷徑" SecDesktop
  CreateShortCut "$DESKTOP\${APPNAME}.lnk" "$INSTDIR\DeskWidget.exe"
SectionEnd

Section /o "開機時自動啟動" SecAutoStart
  WriteRegStr HKCU "${RUNKEY}" "${APPID}" '"$INSTDIR\DeskWidget.exe"'
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} "小工具本體與說明。"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "在桌面建立捷徑。"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecAutoStart} "登入 Windows 時自動啟動小工具。之後也可以在小工具的設定裡更改。"
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Section "Uninstall"
  nsExec::Exec 'taskkill /IM DeskWidget.exe /F'
  Sleep 800

  ; 如果啟用過「自動用系統管理員身分啟動」，會有一個排程工作，移除它需要權限確認
  nsExec::Exec 'schtasks /Query /TN "${APPID}"'
  Pop $0
  ${If} $0 == 0
    nsExec::Exec 'schtasks /Delete /TN "${APPID}" /F'
    Pop $0
    ${If} $0 != 0
      ExecShellWait "runas" "schtasks.exe" '/Delete /TN "${APPID}" /F' SW_HIDE
    ${EndIf}
  ${EndIf}

  DeleteRegValue HKCU "${RUNKEY}" "${APPID}"
  Delete "$SMPROGRAMS\${APPNAME}.lnk"
  Delete "$DESKTOP\${APPNAME}.lnk"
  Delete "$SMPROGRAMS\${BADNAME}.lnk"
  Delete "$DESKTOP\${BADNAME}.lnk"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKCU "${UNINSTKEY}"

  MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 "要一併刪除便利貼、提醒與設定嗎？$\r$\n選「否」會保留，之後重新安裝還能繼續使用。" IDNO keepdata
    RMDir /r "$APPDATA\${APPID}"
  keepdata:

  ; PawnIO 驅動程式可能也被其他軟體使用，所以不會自動移除
  MessageBox MB_OK|MB_ICONINFORMATION "${APPNAME} 已經移除。$\r$\n$\r$\n如果你安裝過 PawnIO 驅動程式，它不會被一併移除，因為其他軟體可能也在使用。需要移除時，請到 Windows 的「已安裝的應用程式」解除安裝 PawnIO。"
SectionEnd
