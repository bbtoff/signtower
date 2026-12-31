; Programme des PC gérés (messages d'urgence et trailers). Prévu pour un déploiement silencieux :
;   SignTower-Poste-x.y.z.exe /S /SERVEUR=http://serveur:8085 /CLE=…
; Codes : 0 installé, 1 annulé ou version plus récente en place, 2 adresse ou clé non valable, 3 service non démarré.
!include commun.nsh
Name "SignTower Poste"
OutFile "${OUT}\SignTower-Poste-${VERSION}.exe"
InstallDir "$PROGRAMFILES64\SignTower\Poste"
VIAddVersionKey "ProductName" "SignTower Poste"
VIAddVersionKey "FileDescription" "Installateur de SignTower Poste"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "SignTower"
Var Old
Var Serveur
Var Cle
Var hServeur
Var hCle

!define MUI_WELCOMEPAGE_TITLE "SignTower Poste ${VERSION}"
!define MUI_WELCOMEPAGE_TEXT "Ce programme affiche les messages d'urgence et les trailers de SignTower sur ce PC.$\r$\n$\r$\nIl tourne comme un service Windows et ne montre rien tant que le serveur ne lui demande rien.$\r$\n$\r$\nPour beaucoup de PC, utilisez plutôt l'installation silencieuse : la commande est dans SignTower, onglet « Postes »."
!insertmacro MUI_PAGE_WELCOME
Page custom Connexion ConnexionValide
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "SignTower Poste est installé"
!define MUI_FINISHPAGE_TEXT "Ce PC apparaît dans SignTower, onglet « Postes », en moins d'une minute."
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "French"

; Valeur d'une option de la ligne de commande ($1), jusqu'à l'espace ou au guillemet suivant.
; GetOptions de NSIS ne convient pas : il s'arrête au premier « / », donc à « http: ».
Function Option
  Exch $2
  StrLen $3 $2
  StrCpy $4 0
  StrCpy $5 ""
  ${Do}
    StrCpy $6 $1 $3 $4
    ${If} $6 == ""
      ${ExitDo}
    ${EndIf}
    ${If} $6 == $2
      IntOp $4 $4 + $3
      StrCpy $6 $1 1 $4
      ${If} $6 == '"'
        IntOp $4 $4 + 1
      ${EndIf}
      ${Do}
        StrCpy $6 $1 1 $4
        ${If} $6 == ""
        ${OrIf} $6 == " "
        ${OrIf} $6 == '"'
          ${ExitDo}
        ${EndIf}
        StrCpy $5 "$5$6"
        IntOp $4 $4 + 1
      ${Loop}
      ${ExitDo}
    ${EndIf}
    IntOp $4 $4 + 1
  ${Loop}
  StrCpy $2 $5
  Exch $2
FunctionEnd

Function .onInit
  !insertmacro Prepare "SignTower Poste"
  ${GetParameters} $1
  Push "/SERVEUR="
  Call Option
  Pop $Serveur
  Push "/CLE="
  Call Option
  Pop $Cle
FunctionEnd

Function Connexion
  ${If} $Old != ""
  ${AndIf} ${FileExists} "$APPDATA\SignTower Poste\poste.bin"
    Abort ; mise à jour : la connexion est conservée
  ${EndIf}
  !insertmacro MUI_HEADER_TEXT "Connexion au serveur" "Ces deux valeurs sont dans SignTower, onglet « Postes »."
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateLabel} 0 0 100% 10u "Adresse du serveur (exemple : 192.168.1.10)"
  Pop $0
  ${NSD_CreateText} 0 12u 100% 13u "$Serveur"
  Pop $hServeur
  ${NSD_CreateLabel} 0 36u 100% 10u "Clé d'installation"
  Pop $0
  ${NSD_CreateText} 0 48u 100% 13u "$Cle"
  Pop $hCle
  nsDialogs::Show
FunctionEnd
Function ConnexionValide
  ${NSD_GetText} $hServeur $Serveur
  ${NSD_GetText} $hCle $Cle
  StrLen $0 $Cle
  ${If} $Serveur == ""
  ${OrIf} $0 != 40
    MessageBox MB_OK|MB_ICONEXCLAMATION "Entrez l'adresse du serveur et la clé d'installation complète (40 caractères)."
    Abort
  ${EndIf}
FunctionEnd

Section "Poste"
  nsExec::Exec '"$SYSDIR\sc.exe" stop SignTowerPoste'
  Pop $0
  Sleep 2500
  nsExec::Exec '"$SYSDIR\taskkill.exe" /F /IM SignTower.Poste.exe'
  Pop $0
  Sleep 500
  SetOutPath "$INSTDIR"
  File /r "${SRC}\poste\*.*"

  ; La clé de ce PC n'est lisible que par Windows. Les vidéos sont lues par la personne connectée, jamais modifiées.
  StrCpy $3 "$APPDATA\SignTower Poste"
  CreateDirectory "$3\videos"
  nsExec::Exec '"$SYSDIR\icacls.exe" "$3" /setowner *S-1-5-32-544 /T'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$3" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$3\videos" /grant *S-1-5-32-545:(OI)(CI)RX'
  Pop $0
  ${If} $Serveur != ""
  ${OrIfNot} ${FileExists} "$3\poste.bin"
    ExecWait '"$INSTDIR\SignTower.Poste.exe" --configurer "$Serveur" "$Cle"' $0
    ${If} $0 != 0
      DetailPrint "Adresse ou clé non valable."
      SetErrorLevel 2
      MessageBox MB_OK|MB_ICONSTOP "L'adresse du serveur ou la clé d'installation n'est pas valable." /SD IDOK
      Quit
    ${EndIf}
  ${EndIf}

  nsExec::Exec '"$SYSDIR\sc.exe" query SignTowerPoste'
  Pop $0
  ${If} $0 != 0
    nsExec::ExecToLog '"$SYSDIR\sc.exe" create SignTowerPoste binPath= "\"$INSTDIR\SignTower.Poste.exe\"" start= auto DisplayName= "SignTower Poste"'
    Pop $0
    nsExec::Exec '"$SYSDIR\sc.exe" description SignTowerPoste "Affiche les messages d$\'urgence et les trailers de SignTower."'
    Pop $0
    nsExec::Exec '"$SYSDIR\sc.exe" failure SignTowerPoste reset= 86400 actions= restart/5000/restart/15000/restart/60000'
    Pop $0
  ${EndIf}
  WriteUninstaller "$INSTDIR\Desinstaller.exe"
  WriteRegStr HKLM "${UNINST}\SignTower Poste" "DisplayName" "SignTower Poste"
  WriteRegStr HKLM "${UNINST}\SignTower Poste" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINST}\SignTower Poste" "Publisher" "SignTower"
  WriteRegStr HKLM "${UNINST}\SignTower Poste" "DisplayIcon" "$INSTDIR\SignTower.Poste.exe"
  WriteRegStr HKLM "${UNINST}\SignTower Poste" "UninstallString" '"$INSTDIR\Desinstaller.exe"'
  WriteRegStr HKLM "${UNINST}\SignTower Poste" "QuietUninstallString" '"$INSTDIR\Desinstaller.exe" /S'
  WriteRegDWORD HKLM "${UNINST}\SignTower Poste" "NoModify" 1
  WriteRegDWORD HKLM "${UNINST}\SignTower Poste" "NoRepair" 1
  nsExec::ExecToLog '"$SYSDIR\sc.exe" start SignTowerPoste'
  Pop $0
  ${If} $0 != 0
    SetErrorLevel 3
    MessageBox MB_OK|MB_ICONEXCLAMATION "Le service SignTower Poste n'a pas démarré. Redémarrez ce PC." /SD IDOK
  ${EndIf}
SectionEnd

Section "Uninstall"
  SetRegView 64
  SetShellVarContext all
  nsExec::Exec '"$SYSDIR\sc.exe" stop SignTowerPoste'
  Pop $0
  Sleep 2500
  nsExec::Exec '"$SYSDIR\taskkill.exe" /F /IM SignTower.Poste.exe'
  Pop $0
  nsExec::Exec '"$SYSDIR\sc.exe" delete SignTowerPoste'
  Pop $0
  Sleep 500
  RMDir /r "$PROGRAMFILES64\SignTower\Poste"
  RMDir /r "$APPDATA\SignTower Poste"
  DeleteRegKey HKLM "${UNINST}\SignTower Poste"
SectionEnd
