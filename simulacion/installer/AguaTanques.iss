; Instalador de Agua Tanques (Inno Setup 6).
; No lo compiles a mano: usa scripts\build-installer.ps1, que publica la app y pasa la versión y las rutas.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif
; Se pueden cambiar desde fuera para probar el instalador sin tocar la app instalada.
#ifndef AppName
  #define AppName "Agua Tanques"
#endif
#ifndef AppKey
  #define AppKey "AguaTanques"
#endif
#define AppExe "AguaTanques.Desktop.exe"
#define Repo "https://github.com/JUANJOPROGRAM/CircuitSimulatorAgua"

[Setup]
AppId={#AppKey}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
AppPublisherURL={#Repo}
AppUpdatesURL={#Repo}/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\artifacts
; El actualizador de la app busca exactamente este nombre en cada versión de GitHub.
OutputBaseFilename=AguaTanquesSetup-{#AppVersion}
SetupIconFile=..\src\AguaTanques.Desktop\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=yes

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear un icono en el escritorio"; GroupDescription: "Accesos directos:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Abrir {#AppName} ahora"; Flags: nowait postinstall skipifsilent
; Actualización desde la propia app (/UPDATE): se vuelve a abrir sola.
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: IsAppUpdate

[Code]
var
  Instalado: Boolean;

function IsAppUpdate: Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/UPDATE') = 0 then
      Result := True;
end;

// La app lanza este instalador y se cierra; aquí se espera a que termine de cerrarse.
function InitializeSetup: Boolean;
var
  Tries: Integer;
begin
  Tries := 0;
  if IsAppUpdate then
    while CheckForMutexes('AguaTanques.Running') and (Tries < 60) do
    begin
      Sleep(500);
      Tries := Tries + 1;
    end;
  Result := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    Instalado := True;
end;

// Si la actualización no se completa, se vuelve a abrir la versión que ya estaba: la app no desaparece sin más.
procedure DeinitializeSetup;
var
  Carpeta: String;
  Codigo: Integer;
begin
  if IsAppUpdate and not Instalado then
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppKey}_is1', 'InstallLocation', Carpeta) then
      if FileExists(AddBackslash(Carpeta) + '{#AppExe}') then
        Exec(AddBackslash(Carpeta) + '{#AppExe}', '', Carpeta, SW_SHOWNORMAL, ewNoWait, Codigo);
end;
