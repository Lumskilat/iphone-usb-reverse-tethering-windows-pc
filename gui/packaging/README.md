# Packaging

`build-release.ps1` makes the portable exe, which goes in `<project>\dist\`
by default (pass `-OutputDir` for somewhere else), and the payload the installer
carries, which goes in `payload\` here as one zip plus `payload.json`. Staging
lives in Temp and gets deleted, and `payload\` holds one version at a time, so
the project folder doesn't collect self-contained copies of itself.

Since 1.4.0 the script doesn't build an installer by default. The setup UI is
becoming a glass installer of its own, because Inno can't do real acrylic, so
the app side produces the two pieces any installer needs and stops there.
`-Inno` still runs the whole 1.3.0 path when somebody wants to check its
behaviour. **`INSTALLER-NOTES.md` is the file to read first** if you're building
the installer: the files to install, every path the app creates, the registry
key an upgrade has to reuse, and the clean-uninstall behaviour the Inno script
proved, including the driver question and `/REMOVEDRIVER=1`.

Credit strings live in `gui\src\UsbShare\Core\Credits.cs` and the `About*`
keys in `Loc.cs`. The original project is 0xaander's (formerly Baksa), this PC
version is Lumskilat's fork, and the LICENSE line for the original author stays
exactly as the original has it.

- `INSTALLER-NOTES.md` — everything the glass installer needs to know.
- `payload\` — `USBShare-<version>-payload.zip` and `payload.json`, rebuilt on
  demand and git-ignored.
- `USBShare.iss` — the Inno Setup script, unchanged since 1.3.0 and carrying the
  old credit strings; `INSTALLER-NOTES.md` lists what has to change there if
  that path ever ships again. Driver installation stays in the
  app; the uninstaller removes the app, shortcuts, registry entry, data
  folder, and Temp leftovers, and asks before touching the driver.
- `Indonesian.isl` — MozaikTM's wizard translation, from
  `jrsoftware/issrc` at tag `is-6_7_4`
  (`Files/Languages/Unofficial/Indonesian.isl`, SHA-256
  `eda27ca7d4b0bd666d7ed0cc91a856842a0101d7cff12417998cfd1e12c92fba`).
  Indonesian isn't in the Inno installer, which is why this file is here.
- `third-party/libusb-win32-source-1.4.0.2.zip` — the upstream source for the
  exact libusb-win32 release the app carries (240,754 bytes, SHA-256
  `9508e8c63950dcbe589748a6b2662962edb46535bcd3eaeb4974a83c6c6b3a85`). The
  kernel driver is GPL, so its source travels with it.
- `README-PAKET.md` — the Indonesian README that ships in the finished folder
  and inside the installer.

Inno Setup itself isn't installed system-wide. The official 6.7.4 installer
from `github.com/jrsoftware/issrc/releases` was verified against the release
digest (`a5499293…e8c`) and its Authenticode signature, then run with
`/PORTABLE=1 /CURRENTUSER` into `<project>\tools\inno-setup-6.7.4\`
(the script's default `-InnoDir`). No
administrator rights, no registry entry, and deleting that folder removes it.
