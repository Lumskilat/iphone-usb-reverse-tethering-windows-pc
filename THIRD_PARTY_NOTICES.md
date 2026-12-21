# Third-party notices

USB Share isn't one person's work, and this file says whose is whose.

**The original project — 0xaander.** The core technique comes from
[0xaander/iphone-usb-reverse-tethering-windows](https://github.com/0xaander/iphone-usb-reverse-tethering-windows),
by the author who now goes by **0xaander** and published it as Baksa (0xbaksa):
the CDC-NCM mode switch that makes an iPhone present itself as a USB Ethernet
adapter, the `usbccgp` registry settings that carry that NCM function to the
in-box `UsbNcm` driver, Internet Connection Sharing on top, and the order the
steps have to happen in, which is the part that took the archaeology. Without
that work there would be nothing here to put a window around. The copyright line
in `LICENSE` still reads `Copyright (c) 2026 Baksa (0xbaksa)`, exactly as the
original has it — the author changed their name, and a fork doesn't get to
rewrite someone else's copyright line because of that.

**This PC version — Lumskilat's fork.**
[Lumskilat/iphone-usb-reverse-tethering-windows-pc](https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc)
adds wired LAN and USB Wi-Fi adapters as the upstream connection, where the
original is built around a laptop's built-in Wi-Fi, plus this glass GUI with its
watchdog, statistics, and log, a native iPhone mode helper so Python isn't
needed, and the self-contained portable and setup packages. That's the second
line in `LICENSE`, `Copyright (c) 2026 Lumskilat (modifications)`. The core
technique is deliberately left intact. USB Share as a whole is MIT licensed.

**Synacktiv, Florian Le Minoux** —
[*iOS: a journey in the USB networking stack*](https://www.synacktiv.com/en/publications/ios-a-journey-in-the-usb-networking-stack)
(2024). The USB-level reverse engineering of the mode switch, the CDC-NCM
configuration, and the iOS 16/17 dual-interface behaviour. Both the original
project and this fork stand on that article. libimobiledevice and usbmuxd
supplied the exact `GET_MODE`/`SET_MODE` parameters and the Linux recipe, and
the original README credits them in full.

**libusb-win32 1.4.0.2** — https://github.com/mcuee/libusb-win32, release
`release_1.4.0.2`. The portable and setup builds of USB Share carry the amd64
driver package unmodified, so a new PC doesn't need internet to install the
driver: `libusb0.dll`, `libusb0.sys`, `libusb0.cat`, `libusb0.inf`,
`install-filter.exe`, and `libusb0_x86.dll` (the INF names it). Nothing was
changed, and the catalog signature stays Microsoft's.

The library and installer are under the GNU Lesser General Public License v3
(`libusb-win32/COPYING_LGPL.txt`); the kernel filter driver `libusb0.sys` is
under the GNU General Public License v3 (`libusb-win32/COPYING_GPL.txt`).
Authors are listed in `libusb-win32/AUTHORS.txt` — Stephan Meyer, Travis
Robinson, Peter Dons Tychsen, Johannes Erdfelt, Thomas Sailer, and Xiaofan
Chen. The matching upstream source for exactly this release travels inside
the app as `libusb-win32/libusb-win32-source-1.4.0.2.zip`, next to the engine
it extracts to `%LOCALAPPDATA%\UsbShare\engine\<version>\`, because a GPL
driver without its source isn't a clean bundle.

`Setup.ps1` still knows how to download the upstream release and verify its
SHA-256 (`00004c92cdb99be36e17fb2377165eb97e63b48ba895bfc04a642ea9c3e26d94`),
which is what a bare project folder or an ARM64 machine would do. The bundled
builds never reach that code: the files are already there.

**Inno Setup 6.7.4** (Jordan Russell and Martijn Laan, jrsoftware.org) built the
setup packages up to 1.3.0, with MozaikTM's Indonesian wizard translation from
the official jrsoftware/issrc repository, and `USBShare.iss` stays in the repo
so that installer's clean uninstall behaviour remains checkable. Since 1.4.0 the
installer isn't Inno: `USBShare-Setup.exe` is a
custom WPF program in `gui/installer/`, with no NuGet packages, because Inno
can't do real acrylic. It links the app's own glass theme, DWM acrylic, credits,
and language dictionary rather than copying them, it carries only the part of
the app that isn't already inside the setup itself, and it matches the SHA-256
of the reassembled app against the tested payload before it calls anything
installed. The uninstaller is that same program in `--uninstall` mode. The
portable build never needed an installer at all.
