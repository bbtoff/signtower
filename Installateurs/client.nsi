!include commun.nsh
Name "SignTower Client"
OutFile "${OUT}\SignTower-Client-${VERSION}.exe"
InstallDir "$PROGRAMFILES64\SignTower\Client"
VIAddVersionKey "ProductName" "SignTower Client"
VIAddVersionKey "FileDescription" "Installateur de SignTower Client"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "SignTower"
Var Old
Var Medias
Var Texte

!define MUI_WELCOMEPAGE_TITLE "$(Bienvenue)"
!define MUI_WELCOMEPAGE_TEXT "$(Explication)"
!insertmacro MUI_PAGE_WELCOME
!define MUI_DIRECTORYPAGE_VARIABLE $Medias
!define MUI_PAGE_HEADER_TEXT "Dossier des médias"
!define MUI_PAGE_HEADER_SUBTEXT "Où garder la copie des contenus de cet écran ?"
!define MUI_DIRECTORYPAGE_TEXT_TOP "Ce PC garde une copie des images et des vidéos qu'il diffuse. L'affichage continue ainsi quand le serveur ne répond plus. Choisissez un disque avec assez de place."
!define MUI_DIRECTORYPAGE_TEXT_DESTINATION "Dossier des médias"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "SignTower est prêt"
!define MUI_FINISHPAGE_TEXT "L'affichage s'ouvre en plein écran et démarre avec la session Windows.$\r$\n$\r$\nPour le quitter : Ctrl + Maj + Q."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Ouvrir l'affichage maintenant"
!define MUI_FINISHPAGE_RUN_FUNCTION Lancer
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "French"
LangString Bienvenue ${LANG_FRENCH} "$Old"
LangString Explication ${LANG_FRENCH} "$Texte"

Function Lancer
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\SignTower.Client.exe"' ; explorer : sous le compte de l'utilisateur, sans droits d'administrateur
FunctionEnd

Function .onInit
  !insertmacro Prepare "SignTower Client"
  ReadRegStr $Medias HKLM "SOFTWARE\SignTower\Client" "Medias"
  ${If} $Medias == ""
    StrCpy $Medias "$APPDATA\SignTower Client"
  ${EndIf}
  ${If} $Old != ""
    StrCpy $Texte "La version $Old va être remplacée par la version ${VERSION}.$\r$\n$\r$\nLa connexion au serveur et les médias déjà copiés sont conservés."
    StrCpy $Old "Mise à jour de SignTower Client"
  ${Else}
    StrCpy $Texte "Cet assistant installe SignTower ${VERSION} sur le PC relié à l'écran.$\r$\n$\r$\nIl vous faudra ensuite l'adresse du serveur, l'identifiant et le mot de passe de cet écran."
    StrCpy $Old "Installation de SignTower Client"
  ${EndIf}
FunctionEnd

!macro Moteur
  ReadRegStr $0 HKLM "SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" "pv"
  ${If} $0 == ""
  ${OrIf} $0 == "0.0.0.0"
    ReadRegStr $0 HKCU "Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" "pv"
  ${EndIf}
!macroend

Section "Client"
  ; Lancé par le service de mise à jour (/MAJ) : l'affichage est rouvert à la fin. À la main : la clé du serveur est redemandée.
  ${GetParameters} $1
  ClearErrors
  ${GetOptions} $1 "/MAJ" $2
  ${IfNot} ${Errors}
    WriteRegStr HKLM "SOFTWARE\SignTower\Client" "Rouvrir" "1"
  ${Else}
    DeleteRegValue HKLM "SOFTWARE\SignTower\Client" "CleServeur"
  ${EndIf}
  nsExec::Exec '"$SYSDIR\sc.exe" stop SignTowerClientMaj'
  Pop $0
  Sleep 1500
  nsExec::Exec '"$SYSDIR\taskkill.exe" /F /IM SignTower.Client.exe'
  Pop $0
  Sleep 700
  SetOutPath "$INSTDIR"
  File /r "${SRC}\client\*.*"

  CreateDirectory "$Medias"
  ; La session de l'écran n'est pas administratrice : les utilisateurs doivent pouvoir écrire ici.
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$Medias" /grant *S-1-5-32-545:(OI)(CI)M'
  Pop $0
  WriteRegStr HKLM "SOFTWARE\SignTower\Client" "Medias" "$Medias"

  !insertmacro Moteur
  ${If} $0 == ""
  ${OrIf} $0 == "0.0.0.0"
    DetailPrint "Installation du moteur d'affichage de Microsoft (WebView2)…"
    InitPluginsDir
    nsExec::ExecToLog `"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "[Net.ServicePointManager]::SecurityProtocol='Tls12'; $$ProgressPreference='SilentlyContinue'; Invoke-WebRequest -UseBasicParsing 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile '$PLUGINSDIR\webview2.exe'; $$s=Get-AuthenticodeSignature '$PLUGINSDIR\webview2.exe'; if ($$s.Status -ne 'Valid' -or $$s.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { exit 1 }"`
    Pop $0
    ${If} $0 == 0
      ExecWait '"$PLUGINSDIR\webview2.exe" /silent /install'
    ${EndIf}
    !insertmacro Moteur
    ${If} $0 == ""
      MessageBox MB_OK|MB_ICONEXCLAMATION "Le moteur d'affichage de Microsoft (WebView2) n'a pas pu être téléchargé. Connectez ce PC à internet et relancez cet installateur, ou installez « WebView2 Runtime » depuis le site de Microsoft." /SD IDOK
    ${EndIf}
  ${EndIf}

  ; Service de mise à jour. L'affichage n'écrit que dans « demandes » : le reste est réservé aux administrateurs.
  StrCpy $3 "$APPDATA\SignTower Client Maj"
  CreateDirectory "$3"
  nsExec::Exec '"$SYSDIR\icacls.exe" "$3" /setowner *S-1-5-32-544 /T' ; un dossier créé d'avance par quelqu'un d'autre ne doit pas rester à lui
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$3" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX'
  Pop $0
  CreateDirectory "$3\demandes"
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$3\demandes" /grant *S-1-5-32-545:(OI)(CI)M'
  Pop $0
  nsExec::Exec '"$SYSDIR\sc.exe" query SignTowerClientMaj'
  Pop $0
  ${If} $0 != 0
    nsExec::ExecToLog '"$SYSDIR\sc.exe" create SignTowerClientMaj binPath= "\"$INSTDIR\SignTower.Client.exe\" --service" start= auto DisplayName= "SignTower Client, mises à jour"'
    Pop $0
    nsExec::Exec '"$SYSDIR\sc.exe" description SignTowerClientMaj "Installe les mises à jour de SignTower Client demandées depuis la page Écrans."'
    Pop $0
    nsExec::Exec '"$SYSDIR\sc.exe" failure SignTowerClientMaj reset= 86400 actions= restart/10000/restart/60000/restart/300000'
    Pop $0
  ${EndIf}

  ; Le serveur appelle cet écran sur le port 8087, seulement tant qu'il affiche son code PIN.
  nsExec::Exec '"$SYSDIR\netsh.exe" advfirewall firewall delete rule name="SignTower Client"'
  Pop $0
  nsExec::ExecToLog '"$SYSDIR\netsh.exe" advfirewall firewall add rule name="SignTower Client" dir=in action=allow protocol=TCP localport=8087 program="$INSTDIR\SignTower.Client.exe" remoteip=10.0.0.0/8,172.16.0.0/12,192.168.0.0/16 profile=any'
  Pop $0

  CreateShortCut "$SMPROGRAMS\SignTower.lnk" "$INSTDIR\SignTower.Client.exe"
  CreateShortCut "$DESKTOP\SignTower.lnk" "$INSTDIR\SignTower.Client.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Run" "SignTower" '"$INSTDIR\SignTower.Client.exe"'
  WriteUninstaller "$INSTDIR\Desinstaller.exe"
  WriteRegStr HKLM "${UNINST}\SignTower Client" "DisplayName" "SignTower Client"
  WriteRegStr HKLM "${UNINST}\SignTower Client" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINST}\SignTower Client" "Publisher" "SignTower"
  WriteRegStr HKLM "${UNINST}\SignTower Client" "DisplayIcon" "$INSTDIR\SignTower.Client.exe"
  WriteRegStr HKLM "${UNINST}\SignTower Client" "UninstallString" '"$INSTDIR\Desinstaller.exe"'
  WriteRegDWORD HKLM "${UNINST}\SignTower Client" "NoModify" 1
  WriteRegDWORD HKLM "${UNINST}\SignTower Client" "NoRepair" 1
  nsExec::ExecToLog '"$SYSDIR\sc.exe" start SignTowerClientMaj'
  Pop $0
SectionEnd

Section "Uninstall"
  SetRegView 64
  SetShellVarContext all
  nsExec::Exec '"$SYSDIR\sc.exe" stop SignTowerClientMaj'
  Pop $0
  nsExec::Exec '"$SYSDIR\sc.exe" delete SignTowerClientMaj'
  Pop $0
  Sleep 1500
  RMDir /r "$APPDATA\SignTower Client Maj"
  nsExec::Exec '"$SYSDIR\taskkill.exe" /F /IM SignTower.Client.exe'
  Pop $0
  Sleep 700
  RMDir /r "$PROGRAMFILES64\SignTower\Client"
  Delete "$SMPROGRAMS\SignTower.lnk"
  Delete "$DESKTOP\SignTower.lnk"
  DeleteRegValue HKLM "Software\Microsoft\Windows\CurrentVersion\Run" "SignTower"
  DeleteRegKey HKLM "${UNINST}\SignTower Client"
  DeleteRegKey HKLM "SOFTWARE\SignTower\Client"
  nsExec::Exec '"$SYSDIR\netsh.exe" advfirewall firewall delete rule name="SignTower Client"'
  Pop $0
SectionEnd
