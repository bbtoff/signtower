Unicode true
Target amd64-unicode
SetCompressor /SOLID lzma
SetCompressorDictSize 32
RequestExecutionLevel admin
ManifestDPIAware true
!include MUI2.nsh
!include nsDialogs.nsh
!include LogicLib.nsh
!include FileFunc.nsh
!include WordFunc.nsh
!include x64.nsh
!define MUI_ICON "..\signtower.ico"
!define MUI_UNICON "..\signtower.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "..\Marque\bandeau.bmp"
!define MUI_WELCOMEFINISHPAGE_BITMAP_STRETCH AspectFitHeight
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "..\Marque\entete.bmp"
!define MUI_HEADERIMAGE_BITMAP_STRETCH AspectFitHeight
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "..\Marque\bandeau.bmp"
!define MUI_ABORTWARNING
!define UNINST "Software\Microsoft\Windows\CurrentVersion\Uninstall"
VIProductVersion "${VERSION}.0"
BrandingText "SignTower ${VERSION}"
; Le registre 64 bits, comme les programmes.
!macro Prepare NAME
  SetRegView 64
  SetShellVarContext all
  ReadRegStr $Old HKLM "${UNINST}\${NAME}" "DisplayVersion"
  ${If} $Old != ""
    ${VersionCompare} "$Old" "${VERSION}" $0
    ${If} $0 == 1
      MessageBox MB_OKCANCEL|MB_ICONEXCLAMATION "La version $Old, plus récente, est déjà installée. Installer quand même la version ${VERSION} ?" /SD IDCANCEL IDOK +2
      Abort
    ${EndIf}
  ${EndIf}
!macroend
