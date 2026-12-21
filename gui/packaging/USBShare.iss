; USB Share installer (Inno Setup 6.7.4).
;
; Prinsipnya dua. Pertama, installer tidak memasang driver: filter libusb
; menuntut iPhone tercolok, jadi installer yang gagal karena iPhone tidak ada
; adalah installer buruk. Halaman akhir menawarkan membuka aplikasinya, dan
; tombol Install driver di dalam aplikasi yang mengerjakan driver-nya.
; Kedua, uninstall benar-benar bersih. Folder aplikasi, shortcut, entri
; registry, data yang aplikasi buat sendiri (engine, log, pengaturan), dan
; sisa Temp semuanya hilang. Satu-satunya pengecualian adalah driver sistem,
; dan itu ditanyakan, bukan diputuskan diam-diam.
;
; Kompilasi lewat build-release.ps1, yang mengirimkan SourceDir dan OutputDir.

#ifndef Version
  #define Version "1.3.0"
#endif
#ifndef SourceDir
  #define SourceDir "payload"
#endif
#ifndef OutputDir
  #define OutputDir "out"
#endif

[Setup]
AppId={{69B17B49-07C0-460D-8081-0FDF085875EA}
AppName=USB Share
AppVersion={#Version}
AppVerName=USB Share {#Version}
AppPublisher=Lumskilat
AppPublisherURL=https://github.com/Lumskilat
AppSupportURL=https://github.com/Lumskilat
AppCopyright=MIT License, Copyright (c) 2026 Baksa (0xbaksa)
VersionInfoVersion={#Version}.0
VersionInfoProductName=USB Share
VersionInfoDescription=USB Share Setup
VersionInfoCompany=Lumskilat
DefaultDirName={autopf}\USB Share
DefaultGroupName=USB Share
DisableProgramGroupPage=yes
LicenseFile={#SourceDir}\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=USBShare-Setup
SetupIconFile=..\src\UsbShare\Assets\app.ico
UninstallDisplayIcon={app}\USBShare.exe
UninstallDisplayName=USB Share
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Aplikasi yang sedang jalan ditutup lewat Restart Manager dulu; kode di
; bawah jadi jaring pengaman kalau cara itu tidak cukup.
CloseApplications=yes
CloseApplicationsFilter=USBShare.exe
RestartApplications=no
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage

[Languages]
Name: "id"; MessagesFile: "Indonesian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\USBShare.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\USB Share"; Filename: "{app}\USBShare.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\USB Share"; Filename: "{app}\USBShare.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\USBShare.exe"; Description: "{cm:OpenForDriver}"; Flags: nowait postinstall skipifsilent

[CustomMessages]
id.OpenForDriver=Buka USB Share sekarang untuk memasang driver (colok iPhone dulu)
en.OpenForDriver=Open USB Share now to install the driver (plug the iPhone in first)
id.DriverQuestion=Driver filter libusb untuk iPhone masih terpasang di PC ini.%n%nCopot sekalian? Kalau ya, Uninstall.ps1 dijalankan: berbagi internet dimatikan, filter libusb dicabut, filter Apple dikembalikan, lalu layanan dan file driver dibuang. Impor foto lewat kabel berfungsi lagi sesudahnya. iPhone boleh tetap tercolok, dan restart Windows biasanya tidak perlu.%n%nKalau tidak, USB Share tetap terhapus bersih, tapi driver-nya tertinggal dan harus dicopot manual nanti.
en.DriverQuestion=The libusb filter driver for the iPhone is still installed on this PC.%n%nRemove it too? If yes, Uninstall.ps1 runs: internet sharing is turned off, the libusb filter is detached, Apple's filter is restored, and the driver service and file are deleted. Photo import over the cable will work again afterwards. The iPhone can stay plugged in, and restarting Windows usually isn't needed.%n%nIf no, USB Share is still removed completely, but the driver stays behind and would need removing manually later.
id.DriverFailed=Driver-nya tidak selesai dicopot (kode %1). USB Share tetap akan dihapus bersih; driver libusb masih ada di PC ini.
en.DriverFailed=The driver wasn't fully removed (code %1). USB Share will still be removed completely; the libusb driver remains on this PC.

[Messages]
id.FinishedLabel=USB Share sudah terpasang.%n%nDriver iPhone belum dipasang oleh installer ini, dan itu disengaja: filter-nya menuntut iPhone tercolok. File driver-nya sudah ada di dalam aplikasi, jadi tidak perlu internet. Colok iPhone dengan kabel data, buka USB Share, setujui permintaan administrator, lalu tekan Install driver. Sekali saja per PC.
en.FinishedLabel=USB Share is installed.%n%nThe iPhone driver wasn't installed by this installer, on purpose: the filter needs the iPhone plugged in. The driver files are already inside the app, so no internet is needed. Plug the iPhone in with a data cable, open USB Share, approve the administrator prompt, then press Install driver. Once per PC.
id.FinishedLabelNoIcons=USB Share sudah terpasang.%n%nDriver iPhone belum dipasang oleh installer ini, dan itu disengaja: filter-nya menuntut iPhone tercolok. File driver-nya sudah ada di dalam aplikasi, jadi tidak perlu internet. Colok iPhone dengan kabel data, buka USB Share, setujui permintaan administrator, lalu tekan Install driver. Sekali saja per PC.
en.FinishedLabelNoIcons=USB Share is installed.%n%nThe iPhone driver wasn't installed by this installer, on purpose: the filter needs the iPhone plugged in. The driver files are already inside the app, so no internet is needed. Plug the iPhone in with a data cable, open USB Share, approve the administrator prompt, then press Install driver. Once per PC.

[Code]
{ --- Menutup aplikasi yang sedang jalan ---------------------------------- }

{ Hanya proses dari folder yang sedang dipasang atau dicopot. Salinan
  portable atau build dev di tempat lain bukan urusan uninstaller ini, dan
  taskkill /IM akan membunuh ketiganya tanpa membedakan. }
procedure CloseInstalledApp(AppDir: String);
var
  Locator, WMI, Procs, Proc: Variant;
  I, RC, Pid: Integer;
  Exe, Path: String;
begin
  Exe := Lowercase(AppDir + '\USBShare.exe');
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    WMI := Locator.ConnectServer('.', 'root\cimv2');
    Procs := WMI.ExecQuery(
      'SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name = ''USBShare.exe''');
    for I := 0 to Procs.Count - 1 do
    begin
      Proc := Procs.ItemIndex(I);
      Path := '';
      if not VarIsNull(Proc.ExecutablePath) then
      begin
        Path := Proc.ExecutablePath;
        Path := Lowercase(Path);
      end;
      if Path = Exe then
      begin
        Pid := Proc.ProcessId;
        { Sopan dulu: WM_CLOSE memberi aplikasi kesempatan berhenti sendiri.
          Paksa hanya kalau dia masih ada sesudah tenggang. }
        Exec(ExpandConstant('{sys}\taskkill.exe'), '/PID ' + IntToStr(Pid),
             '', SW_HIDE, ewWaitUntilTerminated, RC);
        Sleep(1500);
        Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /PID ' + IntToStr(Pid),
             '', SW_HIDE, ewWaitUntilTerminated, RC);
        Sleep(300);
      end;
    end;
  except
    { WMI tidak menjawab. Restart Manager sudah mencoba lebih dulu, dan Inno
      akan melaporkan sendiri file yang masih terkunci. }
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseInstalledApp(WizardDirValue);
  Result := '';
end;

{ --- Driver: ditanyakan, tidak pernah diam-diam --------------------------- }

function DriverInstalled: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\libusb0');
end;

{ Interaktif menanyakan. Senyap tidak mencopot driver kecuali diberi
  /REMOVEDRIVER=1, karena uninstall senyap yang diam-diam mengubah driver
  sistem adalah kejutan, dan kejutan bukan fitur. }
function ShouldRemoveDriver: Boolean;
begin
  Result := False;
  if not DriverInstalled then
    Exit;
  if UninstallSilent then
    Result := ExpandConstant('{param:REMOVEDRIVER|0}') = '1'
  else
    Result := MsgBox(CustomMessage('DriverQuestion'), mbConfirmation, MB_YESNO) = IDYES;
end;

procedure RemoveDriver;
var
  RC: Integer;
  Script, LogFile: String;
begin
  { Aplikasinya mungkin belum pernah dibuka di PC ini, jadi engine-nya
    dikeluarkan dulu lewat mode yang memang disediakan untuk itu. }
  Exec(ExpandConstant('{app}\USBShare.exe'), '--extract-engine',
       '', SW_HIDE, ewWaitUntilTerminated, RC);
  Script := ExpandConstant('{localappdata}\UsbShare\engine\{#Version}\Uninstall.ps1');
  if not FileExists(Script) then
  begin
    if not UninstallSilent then
      MsgBox(FmtMessage(CustomMessage('DriverFailed'), ['engine']), mbError, MB_OK);
    Exit;
  end;
  LogFile := ExpandConstant('{tmp}\usbshare-driver-uninstall.log');
  { Lewat cmd dengan stdin dari NUL: Uninstall.ps1 mengakhiri dirinya dengan
    "press any key" hanya kalau stdin bukan alihan, dan konsol tersembunyi
    yang menunggu tombol akan menggantung selamanya. }
  Exec(ExpandConstant('{cmd}'),
       '/C powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + Script +
       '" <NUL >"' + LogFile + '" 2>&1',
       '', SW_HIDE, ewWaitUntilTerminated, RC);
  if (RC <> 0) and (not UninstallSilent) then
    MsgBox(FmtMessage(CustomMessage('DriverFailed'), [IntToStr(RC)]), mbError, MB_OK);
end;

{ --- Membersihkan jejak ---------------------------------------------------- }

{ Semua yang aplikasi tulis selama dipakai, untuk satu profil. Diperiksa dari
  kodenya, bukan ditebak: folder data di Local, ekstraksi native .NET di
  Temp, dan file kerja engine di Temp. Aplikasi tidak menulis registry dan
  tidak menyentuh Roaming. }
procedure DeleteDataForLocal(LocalDir: String);
var
  Temp: String;
  Patterns: array[0..5] of String;
  I: Integer;
  Find: TFindRec;
begin
  DelTree(LocalDir + '\UsbShare', True, True, True);
  Temp := LocalDir + '\Temp';
  DelTree(Temp + '\.net\USBShare', True, True, True);
  DelTree(Temp + '\.net\USBShare-Portable', True, True, True);
  Patterns[0] := 'usbshare-mode-*';
  Patterns[1] := 'usbshare-setup-*';
  Patterns[2] := 'usbshare-selftest.log';
  Patterns[3] := 'usbshare.png';
  Patterns[4] := 'usbshare-driver-uninstall.log';
  Patterns[5] := 'libusb-win32-bin-1.4.0.2.zip';
  for I := 0 to 5 do
    if FindFirst(Temp + '\' + Patterns[I], Find) then
    begin
      try
        repeat
          if (Find.Attributes and FILE_ATTRIBUTE_DIRECTORY) = 0 then
            DeleteFile(Temp + '\' + Find.Name);
        until not FindNext(Find);
      finally
        FindClose(Find);
      end;
    end;
  DelTree(Temp + '\libusb-win32-bin-1.4.0.2', True, True, True);
end;

{ Pemasangan per-mesin, jadi datanya bisa ada di profil siapa pun yang pernah
  membukanya, termasuk administrator lain yang menyetujui UAC. Menghapus
  profil yang sedang uninstall saja akan meninggalkan sisanya, dan itu persis
  yang tidak boleh terjadi. Yang disentuh hanya folder UsbShare persis dan
  pola Temp milik aplikasi ini. }
procedure DeleteAllData;
var
  Users: String;
  Find: TFindRec;
begin
  DeleteDataForLocal(ExpandConstant('{localappdata}'));
  Users := ExpandConstant('{sd}\Users');
  if FindFirst(Users + '\*', Find) then
  begin
    try
      repeat
        if ((Find.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and
           (Find.Name <> '.') and (Find.Name <> '..') then
          DeleteDataForLocal(Users + '\' + Find.Name + '\AppData\Local');
      until not FindNext(Find);
    finally
      FindClose(Find);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DriverToo: Boolean;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Ditanya dulu, aplikasinya ditutup, baru driver-nya. Mencopot driver di
      bawah sesi yang sedang jalan hanya mengundang watchdog memasang ICS
      lagi di tengah pembongkaran. Semua ini sebelum file apa pun dihapus,
      karena script driver keluar dari .exe yang sebentar lagi hilang. }
    DriverToo := ShouldRemoveDriver;
    CloseInstalledApp(ExpandConstant('{app}'));
    if DriverToo then
      RemoveDriver;
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    DeleteAllData;
    { Folder aplikasi dan grup Start Menu biasanya sudah dihapus Inno. Ini
      menyapu yang tertinggal karena file buatan sendiri di dalamnya, supaya
      "bersih" tidak bergantung pada kesopanan masa lalu. }
    DelTree(ExpandConstant('{app}'), True, True, True);
    DelTree(ExpandConstant('{group}'), True, True, True);
  end;
end;
