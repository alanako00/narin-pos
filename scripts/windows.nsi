Unicode true
!include "LogicLib.nsh"
!include "x64.nsh"
!include "MUI2.nsh"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\NarinPOS31"
Name "Narin POS Desktop 3.1.1 Pilot"
OutFile "${OUT}"
InstallDir "$LOCALAPPDATA\Programs\NarinPOS31"
RequestExecutionLevel user
SetCompressor /FINAL zlib
VIProductVersion "3.1.1.0"
VIAddVersionKey "ProductName" "Narin POS Desktop"
VIAddVersionKey "FileDescription" "Narin POS offline Windows installer"
VIAddVersionKey "FileVersion" "3.1.1"
VIAddVersionKey "ProductVersion" "3.1.1"
VIAddVersionKey "LegalCopyright" "Narin POS"
BrandingText "Narin POS Desktop 3.1.1   |   Offline pilot"
!define MUI_ICON "..\src\Market.Desktop\narin.ico"
!define MUI_WELCOMEPAGE_TITLE "Install Narin POS Desktop 3.1.1"
!define MUI_WELCOMEPAGE_TEXT "Close any running register and make a verified backup before upgrading.$\r$\n$\r$\nThis native Windows app includes Microsoft .NET and SQLite. Store data stays in LocalAppData\NarinPOS. Opening an older store upgrades its database.$\r$\n$\r$\nUse a test computer until hardware and recovery have been verified."
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ${IfNot} ${IsNativeAMD64}
  ${AndIfNot} ${IsNativeARM64}
  ${AndIfNot} ${IsNativeIA32}
    MessageBox MB_OK|MB_ICONSTOP "This installer requires x86, x64 or ARM64 Windows."
    Abort
  ${EndIf}
  IfFileExists "$LOCALAPPDATA\Programs\NarinPOS3\NarinPOS.exe" 0 +3
    MessageBox MB_OK|MB_ICONSTOP "Back up your store and uninstall Desktop 3.0 in Installed Apps before installing 3.1.1. Keep the separate NarinPOS data folder."
    Abort
  StrCpy $INSTDIR "$LOCALAPPDATA\Programs\NarinPOS31"
FunctionEnd

Section "Register"
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  ${If} ${IsNativeARM64}
    File /r "${BUNDLE}\app\win-arm64\*"
  ${ElseIf} ${IsNativeIA32}
    File /r "${BUNDLE}\app\win-x86\*"
  ${Else}
    File /r "${BUNDLE}\app\win-x64\*"
  ${EndIf}
  File "${BUNDLE}\README.txt"
  File "${BUNDLE}\User-guide.txt"
  File "${BUNDLE}\Installation.txt"
  SetOutPath "$INSTDIR\notices"
  File /r "${BUNDLE}\notices\*"
  SetOutPath "$INSTDIR"
  CreateDirectory "$SMPROGRAMS\Narin POS Desktop"
  CreateShortcut "$SMPROGRAMS\Narin POS Desktop\Narin POS Desktop.lnk" "$INSTDIR\NarinPOS.exe" ""
  CreateShortcut "$SMPROGRAMS\Narin POS Desktop\User guide.lnk" "$INSTDIR\User-guide.txt"
  CreateShortcut "$SMPROGRAMS\Narin POS Desktop\Installation and recovery.lnk" "$INSTDIR\Installation.txt"
  CreateShortcut "$DESKTOP\Narin POS Desktop.lnk" "$INSTDIR\NarinPOS.exe" ""
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "${ARP}" "DisplayName" "Narin POS Desktop 3.1.1 Pilot"
  WriteRegStr HKCU "${ARP}" "DisplayVersion" "3.1.1"
  WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\NarinPOS.exe"
  WriteRegStr HKCU "${ARP}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegDWORD HKCU "${ARP}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  StrCmp $INSTDIR "$LOCALAPPDATA\Programs\NarinPOS31" +2
  Abort
  Delete "$DESKTOP\Narin POS Desktop.lnk"
  Delete "$SMPROGRAMS\Narin POS Desktop\Narin POS Desktop.lnk"
  Delete "$SMPROGRAMS\Narin POS Desktop\User guide.lnk"
  Delete "$SMPROGRAMS\Narin POS Desktop\Installation and recovery.lnk"
  RMDir "$SMPROGRAMS\Narin POS Desktop"
  !include "${MANIFEST}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  DeleteRegKey HKCU "${ARP}"
SectionEnd
