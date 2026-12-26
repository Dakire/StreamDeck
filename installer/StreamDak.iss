; Installateur de StreamDak (Inno Setup 6). Lancé par build.ps1, qui passe ces définitions :
;   /DAppVersion=1.0.0            version (SemVer, Directory.Build.props)
;   /DSourceDir=<dossier>         sortie de « dotnet publish » (win-x64)
;   /DFlavor=self-contained|framework-dependent   (texte du nom du fichier)
;   /DFrameworkDependent=1        (variante sans runtime : le runtime .NET Desktop 10 doit être installé)
;   /DOutputDir=<dossier>         où écrire le Setup.exe
;   /DLicenseFile=<fichier>       (facultatif) licence affichée avant l'installation (texte UTF-8 avec BOM, écrit par build.ps1) ; jamais en mode silencieux
;   /DRedistDir=<dossier>         (facultatif) contient MicrosoftEdgeWebview2Setup.exe, vérifié par build.ps1
;   /DSignTool=1                  (facultatif) signe l'installateur et le désinstallateur avec l'outil « signtool » défini par /S
; Les données de l'utilisateur (profils, réglages, secrets, profil WebView2, journal) vivent dans %AppData%\StreamDak : ce script n'y écrit jamais,
; sauf pour proposer de les supprimer à la désinstallation (jamais en mode silencieux, jamais par défaut).

#ifndef AppVersion
  #error AppVersion est obligatoire (/DAppVersion=x.y.z)
#endif
#ifndef SourceDir
  #error SourceDir est obligatoire (/DSourceDir=...)
#endif
#ifndef Flavor
  #define Flavor "self-contained"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif

; Version des propriétés du fichier : Windows n'accepte que des nombres (x.y.z), sans suffixe de pré-version (« 0.2.0-alpha » → « 0.2.0 »)
#if Pos("-", AppVersion) > 0
  #define AppVersionNumeric Copy(AppVersion, 1, Pos("-", AppVersion) - 1)
#else
  #define AppVersionNumeric AppVersion
#endif

#define AppName "StreamDak"
#define AppExe "StreamDak.exe"
#define AppId "{{7C1D5F0A-3B6E-4E52-9A1B-5D2F8C4E9A71}"

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=StreamDak
AppPublisherURL=https://github.com/Dakire/StreamDeck
AppSupportURL=https://github.com/Dakire/StreamDeck/issues
AppUpdatesURL=https://github.com/Dakire/StreamDeck/releases
VersionInfoVersion={#AppVersionNumeric}
VersionInfoTextVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription=Installation de {#AppName}

; Installation pour l'utilisateur courant par défaut (aucun droit administrateur), pour tous les utilisateurs si l'utilisateur le choisit
DefaultDirName={autopf}\{#AppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousAppDir=yes
UsePreviousTasks=yes
DisableProgramGroupPage=yes
DefaultGroupName={#AppName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041

; Mise à jour sur place : même AppId, même dossier ; l'application en cours est fermée proprement (gestionnaire de redémarrage de Windows)
CloseApplications=yes
CloseApplicationsFilter={#AppExe}
RestartApplications=no

OutputDir={#OutputDir}
OutputBaseFilename=StreamDak-{#AppVersion}-{#Flavor}-Setup
SetupIconFile=..\Assets\icon.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
; Langue de Windows ; la question n'est posée que si elle n'est pas proposée
ShowLanguageDialog=auto
#ifdef LicenseFile
; Un seul fichier, français puis anglais. Inno Setup saute cette page avec /SILENT et /VERYSILENT : la mise à jour intégrée et winget ne sont pas arrêtés
LicenseFile={#LicenseFile}
#endif
Compression=lzma2/ultra
SolidCompression=yes
#ifdef SignTool
SignTool=signtool
SignedUninstaller=yes
#endif

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"

[CustomMessages]
french.Shortcuts=Raccourcis :
english.Shortcuts=Shortcuts:
german.Shortcuts=Verknüpfungen:
spanish.Shortcuts=Accesos directos:
italian.Shortcuts=Collegamenti:
french.DesktopIcon=Créer un raccourci sur le Bureau
english.DesktopIcon=Create a desktop shortcut
german.DesktopIcon=Verknüpfung auf dem Desktop erstellen
spanish.DesktopIcon=Crear un acceso directo en el escritorio
italian.DesktopIcon=Crea un collegamento sul desktop
french.StartupGroup=Démarrage :
english.StartupGroup=Startup:
german.StartupGroup=Autostart:
spanish.StartupGroup=Inicio:
italian.StartupGroup=Avvio:
french.AutoStart=Lancer {#AppName} à l'ouverture de session Windows
english.AutoStart=Start {#AppName} when signing in to Windows
german.AutoStart={#AppName} beim Anmelden bei Windows starten
spanish.AutoStart=Iniciar {#AppName} al iniciar sesión en Windows
italian.AutoStart=Avvia {#AppName} all'accesso a Windows
french.InstallingWebView=Installation du composant Microsoft WebView2…
english.InstallingWebView=Installing the Microsoft WebView2 component…
german.InstallingWebView=Microsoft WebView2-Komponente wird installiert…
spanish.InstallingWebView=Instalando el componente Microsoft WebView2…
italian.InstallingWebView=Installazione del componente Microsoft WebView2…
french.LaunchApp=Lancer {#AppName}
english.LaunchApp=Launch {#AppName}
german.LaunchApp={#AppName} starten
spanish.LaunchApp=Iniciar {#AppName}
italian.LaunchApp=Avvia {#AppName}
french.NeedRuntime=Cette variante de {#AppName} a besoin du runtime « .NET Desktop 10 » (x64), introuvable sur cet ordinateur.%n%nOuvrir la page de téléchargement de Microsoft ? Prends « .NET Desktop Runtime », x64, installe-le, puis relance cette installation.%n%nL'installateur « self-contained » l'embarque : rien d'autre à installer.
english.NeedRuntime=This variant of {#AppName} needs the “.NET Desktop 10” runtime (x64), which was not found on this computer.%n%nOpen the Microsoft download page? Get “.NET Desktop Runtime”, x64, install it, then run this setup again.%n%nThe “self-contained” installer includes it: nothing else to install.
german.NeedRuntime=Diese Variante von {#AppName} benötigt die Laufzeit „.NET Desktop 10“ (x64), die auf diesem Computer nicht gefunden wurde.%n%nDie Downloadseite von Microsoft öffnen? Wähle „.NET Desktop Runtime“, x64, installiere sie und starte dieses Setup erneut.%n%nDas „self-contained“-Setup benötigt nichts weiter.
spanish.NeedRuntime=Esta variante de {#AppName} necesita el entorno «.NET Desktop 10» (x64), que no se encontró en este equipo.%n%n¿Abrir la página de descarga de Microsoft? Elige «.NET Desktop Runtime», x64, instálalo y vuelve a ejecutar este instalador.%n%nEl instalador «self-contained» no necesita nada más.
italian.NeedRuntime=Questa variante di {#AppName} richiede il runtime «.NET Desktop 10» (x64), che non è stato trovato su questo computer.%n%nAprire la pagina di download di Microsoft? Scegli «.NET Desktop Runtime», x64, installalo e riavvia questa installazione.%n%nIl programma di installazione «self-contained» non richiede altro.
french.NeedWebView=Le composant Microsoft WebView2 est introuvable : les pages web et les badges de notifications ne s'afficheront pas.%nInstalle-le depuis https://developer.microsoft.com/microsoft-edge/webview2/ (Windows 11 l'inclut).
english.NeedWebView=The Microsoft WebView2 component was not found: web pages and notification badges will not be shown.%nInstall it from https://developer.microsoft.com/microsoft-edge/webview2/ (Windows 11 includes it).
german.NeedWebView=Die Microsoft WebView2-Komponente wurde nicht gefunden: Webseiten und Benachrichtigungszähler werden nicht angezeigt.%nInstalliere sie von https://developer.microsoft.com/microsoft-edge/webview2/ (in Windows 11 enthalten).
spanish.NeedWebView=No se encontró el componente Microsoft WebView2: las páginas web y los contadores de notificaciones no se mostrarán.%nInstálalo desde https://developer.microsoft.com/microsoft-edge/webview2/ (Windows 11 lo incluye).
italian.NeedWebView=Il componente Microsoft WebView2 non è stato trovato: le pagine web e i contatori delle notifiche non verranno mostrati.%nInstallalo da https://developer.microsoft.com/microsoft-edge/webview2/ (Windows 11 lo include).
french.DeleteData=Supprimer aussi tes profils, réglages et secrets enregistrés ?
english.DeleteData=Also delete your saved profiles, settings and secrets?
german.DeleteData=Auch deine gespeicherten Profile, Einstellungen und Geheimnisse löschen?
spanish.DeleteData=¿Eliminar también tus perfiles, ajustes y secretos guardados?
italian.DeleteData=Eliminare anche i tuoi profili, le impostazioni e i segreti salvati?
french.KeepData=Choisis « Non » pour les garder (une réinstallation les retrouvera).
english.KeepData=Choose “No” to keep them (reinstalling will find them again).
german.KeepData=Wähle „Nein“, um sie zu behalten (eine Neuinstallation findet sie wieder).
spanish.KeepData=Elige «No» para conservarlos (una reinstalación los recuperará).
italian.KeepData=Scegli «No» per conservarli (una reinstallazione li ritroverà).

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; GroupDescription: "{cm:Shortcuts}"; Flags: unchecked
Name: "autostart"; Description: "{cm:AutoStart}"; GroupDescription: "{cm:StartupGroup}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
#ifdef RedistDir
Source: "{#RedistDir}\MicrosoftEdgeWebview2Setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: not WebView2Installed
#endif

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Même valeur que « Paramètres › Démarrer avec Windows » (AutoStart.cs) : le registre fait foi
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
#ifdef RedistDir
Filename: "{tmp}\MicrosoftEdgeWebview2Setup.exe"; Parameters: "/silent /install"; StatusMsg: "{cm:InstallingWebView}"; Flags: waituntilterminated; Check: not WebView2Installed
#endif
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Les fichiers posés sont retirés par le journal de l'installateur ; le dossier, seulement s'il est vide : il peut contenir des fichiers de l'utilisateur
Type: dirifempty; Name: "{app}"

[Code]
const
  WebView2Guid = '{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  DotNetDownloadPage = 'https://dotnet.microsoft.com/download/dotnet/10.0';
  DotNetDesktopKey = 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App';

function WebView2Installed(): Boolean;
var
  Version: String;
begin
  Result :=
    (RegQueryStringValue(HKLM32, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\' + WebView2Guid, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0')) or
    (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\' + WebView2Guid, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'));
end;

function DotNetDesktop10Installed(): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
  Found: TFindRec;
begin
  Result := False;
  // Installation habituelle : inscrite au registre
  if RegGetValueNames(HKLM64, DotNetDesktopKey, Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Copy(Names[I], 1, 3) = '10.' then Result := True;
  // Runtime posé sans inscription (SDK, archive) : le dossier standard de l'hôte .NET
  if (not Result) and FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), Found) then
  begin
    Result := True;
    FindClose(Found);
  end;
end;

function InitializeSetup(): Boolean;
#ifdef FrameworkDependent
var
  ErrorCode: Integer;
#endif
begin
  Result := True;
#ifdef FrameworkDependent
  // Variante sans le runtime : il doit déjà être là (aucun téléchargement n'est lancé sans que l'utilisateur le décide)
  if not DotNetDesktop10Installed() then
  begin
    Log('Runtime .NET Desktop 10 (x64) introuvable : installation arrêtée. ' + DotNetDownloadPage);
    // Mode silencieux (mise à jour, déploiement) : ni question ni navigateur, le code de retour dit l'échec
    if not WizardSilent() then
      if SuppressibleMsgBox(CustomMessage('NeedRuntime'), mbConfirmation, MB_YESNO, IDNO) = IDYES then
        ShellExec('open', DotNetDownloadPage, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    Result := False;
  end;
#endif
end;

#ifndef RedistDir
procedure CurStepChanged(CurStep: TSetupStep);
begin
  // Installateur construit sans le programme d'installation de WebView2 (hors ligne) : on prévient plutôt que de laisser des cadres vides
  if (CurStep = ssPostInstall) and (not WebView2Installed()) then
    SuppressibleMsgBox(CustomMessage('NeedWebView'), mbInformation, MB_OK, IDOK);
end;
#endif

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  DataDir := ExpandConstant('{userappdata}\{#AppName}');
  // Jamais en mode silencieux (une mise à jour passe par l'installateur, pas par le désinstallateur) et jamais sans demander
  if (not UninstallSilent()) and DirExists(DataDir) then
    if MsgBox(CustomMessage('DeleteData') + #13#10#13#10 + DataDir + #13#10#13#10 +
        CustomMessage('KeepData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(DataDir, True, True, True);
end;
