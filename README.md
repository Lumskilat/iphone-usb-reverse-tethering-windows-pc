<div align="center">

<img src="docs/logo.png" alt="USBShare logo" width="128" height="128">

# USBShare

**iPhone USB reverse tethering on Windows** — share your PC's internet with an iPhone over a single USB cable.

[![Release](https://img.shields.io/github/v/release/Lumskilat/iphone-usb-reverse-tethering-windows-pc?label=release&color=2ea44f)](https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/latest)
[![License: MIT](https://img.shields.io/github/license/Lumskilat/iphone-usb-reverse-tethering-windows-pc?color=007ec6)](LICENSE)
[![Platform: Windows 10/11 64-bit](https://img.shields.io/badge/platform-Windows%2010%2F11%2064--bit-6b7280)](https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/latest)
[![.NET 10 WPF](https://img.shields.io/badge/.NET-10%20%C2%B7%20WPF-512bd4)](gui/)
[![Bahasa: ID / EN](https://img.shields.io/badge/bahasa-ID%20%2F%20EN-0f766e)](#bahasa-indonesia)

<a href="https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/latest"><img src="https://img.shields.io/badge/Download-latest_release-0f766e?style=for-the-badge" alt="Download the latest release"></a>

</div>

USBShare shares a Windows PC's internet connection with an iPhone over a single USB cable. No hotspot, no Python install, and no command line for everyday use: plug the phone in, press **Start**, and the iPhone gets a `192.168.137.x` address routed through the PC. It works from wired LAN/Ethernet or a USB Wi-Fi adapter, not just a laptop's built-in Wi-Fi.

The app itself is Indonesian first, with English one click away. This README is in English so more people can use it; a short Indonesian version of the steps is [at the bottom](#bahasa-indonesia).

![USBShare connected, with the built-in driver install guide open on the right. Demo data.](docs/usbshare-app.png)

*The screenshot uses the app's demo mode, so the numbers in the graph are sample data, not a speed measurement.*

> **This is a modified fork.** The original project and the core technique belong to **[0xaander](https://github.com/0xaander/iphone-usb-reverse-tethering-windows)** — the author was previously known as Baksa (`@0xbaksa`), which is why the `LICENSE` still carries that name and why you may find older links under it. Those old links no longer resolve. This fork, the Windows app, and the packaging are by [Lumskilat](https://github.com/Lumskilat), under the [MIT License](LICENSE).

## Download

Get the latest build from [Releases](https://github.com/Lumskilat/iphone-usb-reverse-tethering-windows-pc/releases/latest).

| File | Pick it when |
|---|---|
| `USBShare-Portable.exe` | You just want to try it. One file, nothing to install, .NET included. |
| `USBShare-Setup.exe` | You want shortcuts and a proper entry in Windows' installed apps. The uninstaller leaves no files, shortcuts, registry entries, or app data behind, and it asks before removing the driver. |

Portable and installed versions share one data folder, so uninstalling also clears the portable version's logs and settings.

**Requirements:** Windows 10 or 11, 64-bit, administrator rights, an iPhone, and a data-capable USB cable. The builds aren't code-signed yet, so SmartScreen will warn you before they run.

## Install and first use

This is the order that was tested on real hardware, starting from Apple's stock driver. The same six steps also live inside the app, under **How to install the driver**, right below the driver buttons.

1. **Plug the iPhone in** with a data cable and unlock it. If it asks "Trust This Computer?", tap **Trust**.
2. **Open USBShare and press Install driver once.** Windows may ask twice first: SmartScreen, because the build is unsigned (*More info → Run anyway*), and UAC, because driver and internet-sharing changes need administrator rights. The app installs the signed libusb filter scoped to the iPhone device only, applies the two `usbccgp` registry settings, detaches Apple's lower filter, restarts the device, and waits until the phone actually answers. Nothing is downloaded at this step.
3. **If the log mentions a pending system reboot, deal with that before pressing Start.** After a clean driver removal, Windows can hold the iPhone device pending a reboot: the filter registers and its service runs, but Windows refuses to activate the new driver stack, and no amount of waiting gets through it. Unplug the iPhone, wait a full five seconds, then replug it unlocked — that cleared it on the test PC. If it still doesn't answer, restart Windows once, which always works.
4. **Press Start.** On the tested PC the session connected in 19.0 seconds: the USB adapter appears, Internet Connection Sharing turns on for the right uplink, the iPhone gets a DHCP lease, and the traffic graph starts moving. Keep the phone unlocked until it's connected.
5. **Check the phone itself.** Open anything that needs the internet. Turning Wi-Fi and mobile data off for a moment is the surest way to confirm the connection really comes from the cable.
6. **Press Stop before unplugging.** Stop is what turns internet sharing off everywhere and returns the USB configuration index to its safe value, so the next plug-in doesn't inherit a strange state. It took 9.0 seconds on the test PC, most of it Windows tearing sharing down.

Installing the driver is a one-time step per PC. After that, everyday use is plug in, Start, Stop.

**If it gets stuck, don't unplug first.** Press **Copy report** in the log panel and paste the result into an issue. The report names the exact stage that stopped, the device state, and the timing of every step, which is usually enough to tell a pending reboot apart from a missing filter. Unplugging first throws that evidence away.

## What the app adds

The proven PowerShell engine from the original project still does the delicate work, because the mode-switch order was found by experiment and every other order fails. The app orchestrates it, watches it, and shows what's happening:

- **A Windows 11 glass interface** — real Desktop Acrylic, dark and light themes, and Indonesian or English that you can switch while the app is running.
- **A driver install guide inside the app.** The button sits under Install/Repair driver and Uninstall driver and stays clickable even before the iPhone is plugged in, which is exactly when people need it. It widens the window to the right, so the dashboard stays visible while you read.
- **A reconnect watchdog.** The old loop treated one failed check as "iPhone gone," turned connection sharing off, and waited for you to unplug the cable, so a brief iOS USB reset became a permanent disconnect. The watchdog needs three bad samples over at least eight seconds, works out what actually happened, and recovers the session with backoff. While the phone stays plugged in, it doesn't give up.
- **Live traffic graphs and a readable log** — download and upload over the last two minutes, session totals, reconnect count, per-stage timing, and a diagnostics report you can copy in one click.
- **Redacted diagnostics and an update check** — since 1.5.2, the copied report, copied log, and exported log are redacted automatically (iPhone serial, MAC addresses, Windows username, iPhone name) before they leave the app. The app can also check GitHub once a day for a newer release and show a popup; that check contacts `api.github.com`, sends no personal data, can be turned off in the app, and never downloads or installs anything itself — the Download button just opens the release page in your browser.
- **Driver install and removal from inside the app**, with no Python anywhere in the GUI path. `USBShare.exe` carries the libusb mode tool itself.
- **Internet from LAN or a USB Wi-Fi adapter.** The original project is built around a laptop's built-in Wi-Fi; this fork reworked the sharing logic so desktop PCs and dongle setups work too.

| Upstream connection | Original (0xaander) | This fork (Lumskilat) |
|---|---|---|
| Built-in Wi-Fi (laptop) | Supported | Supported |
| Wired LAN / Ethernet (desktop PC) | Not covered | Supported |
| USB Wi-Fi adapter (dongle) | Not covered | Supported |
| CDC-NCM mode switch and `usbccgp` configuration | The original work | Kept intact |

## Tested on real hardware, honestly

Version 1.5.1 was tested end to end on one Windows 11 PC and one iPhone, starting from a completely clean driver state. The app installed the driver, one unplug-and-replug cleared the pending-reboot status, and Start connected in 19.0 seconds. The iPhone leased `192.168.137.199`, the internet worked on the phone itself for roughly 13 minutes of real use, and Stop from that healthy session left sharing off on every connection with the USB index back at its safe value.

That's one PC and one iPhone, not a guarantee for every combination of PC, adapter, cable, iPhone, and iOS version. Reports from other machines are genuinely welcome, especially with a copied diagnostics report attached.

## Why this is possible

An iPhone will happily take a network from a USB Ethernet adapter. It just doesn't present itself as one when plugged into a computer. It waits for the host to ask.

[Synacktiv's research](https://www.synacktiv.com/en/publications/ios-a-journey-in-the-usb-networking-stack) showed that macOS Internet Sharing sends **one proprietary vendor control request** to the phone:

```
bmRequestType=0xC0  bRequest=0x52  wValue=0  wIndex=<mode>  wLength=1     (mode 3 = CDC-NCM)
```

The phone answers `[0]`, drops off the bus, and re-enumerates with an **extra USB configuration containing a standard CDC-NCM Ethernet function**. From then on it behaves like any USB NIC: link up, DHCP request, routes via the gateway that answers. Linux gained this years ago via `usbmuxd` (`USBMUXD_DEFAULT_DEVICE_MODE=3`). Nothing about it is Mac-specific.

So the work reduces to two things Windows doesn't do by default: send that request, and bring up the resulting interface with the in-box `UsbNcm` driver. Getting there meant working through a short list of Windows obstacles, and that detective work is the original author's:

| # | Obstacle | Root cause | Fix |
|---|----------|-----------|-----|
| 1 | User space can't reach the phone's control endpoint | Parent device owned by `usbccgp`, which exposes no control-transfer API | `libusb-win32` **filter driver** (Microsoft WHQL catalog) on the iPhone composite device only |
| 2 | Windows keeps selecting USB configuration 1, and the documented `OriginalConfigurationValue` knob is ignored | **Apple's own `AppleLowerFilter.sys`** sits under `usbccgp`, forces config 1 and zeroes the value | Detach it from the iPhone's device key; the knob works immediately |
| 3 | Device fails to start after the switch, or the switch is rejected | The phone honours the switch **only from its initial mode**, and the NCM config index is out of range in that mode | Ordered sequence: index 2, restart, verify `GET_MODE 3:3:3:0`, write index 4, `SET_MODE 3`. Every other order fails |
| 4 | `UsbNcm` binds but `CM_PROB_FAILED_START` | The phone emits **no Interface Association Descriptor**, so `usbccgp` splits NCM control and data apart | Enable `usbccgp`'s CDC enumeration (`EnumeratorClass = 02 00 00`) so it groups by the Union descriptor the phone does provide |
| 5 | The sequence dies mid-way around "Trust This Computer?" | The photo-import driver opens a session, iOS asks for trust, then **resets its USB connection after the answer** | Disable the PTP interface during a session, so nothing else opens one |
| 6 | The first attempt after a fresh plug-in sometimes loses the adapter | iOS performs one USB reset shortly after a new connection | Detect it and recover by cause — this is what the watchdog now handles |

After that it's boring: an `Ethernet N` adapter appears, Internet Connection Sharing NATs the PC's connection onto it and serves DHCP, and the phone leases `192.168.137.x`.

On iOS 16 and later the phone exposes **two** NCM functions. The second has no interrupt endpoint and is Apple's RemoteXPC channel; it fails to start on Windows, and that's fine. The first one is the tether.

## What driver installation changes

Everything is scoped to the iPhone device, and the app's **Uninstall driver** button (or `Uninstall.ps1`) puts it back.

| Change | Where | Reverted on driver uninstall |
|---|---|---|
| libusb-win32 filter driver on the iPhone composite device | `libusb0` service, `System32\drivers\libusb0.sys`, `UpperFilters` on the device key | Yes |
| `EnumeratorClass = 02 00 00` (REG_BINARY) | `HKLM\SYSTEM\CCS\Control\Class\{88bae032-…}\<usbccgp instance>` | Yes |
| `OriginalConfigurationValue` / `AltConfigurationValue`, managed at runtime | The iPhone's `Device Parameters` key | Yes |
| `AppleLowerFilter` detached from the iPhone device | `LowerFilters` on the device key | Yes |
| Photo-import (PTP/WPD) interface disabled during sessions | `Apple iPhone` under Portable Devices | Yes |

Apple Devices sync (usbmux) isn't touched. Photo import over USB is off while the driver is installed, because that's the session that makes iOS reset the connection. The driver is a Microsoft-catalogued filter scoped to one device, and the rest is documented `usbccgp` registry behaviour: no kernel patching, no test-signing, no Secure Boot changes. Internet Connection Sharing is a NAT with no inbound rules, so the phone isn't reachable from the upstream network.

## Command line, if you prefer it

The original scripts still work, and they're the better tool for diagnosing a machine that behaves oddly. One honest caveat: the standalone script path still uses Python 3 with `pyusb` for the mode tool, because `USBShare.exe` isn't there to carry it. The app needs neither.

```
Setup.ps1                one-time setup (self-elevating; -Native uses the app's built-in mode tool)
USB Share.cmd            plug-and-go: wait for phone, share, live counters, re-arm on unplug
USB Share.cmd menu       interactive menu
USB Share.cmd on | off   one-shot
USB Share.cmd status     device state, usbccgp index, raw GET_MODE bytes, adapter, share, lease
USB Share.cmd watch      live rx/tx until Ctrl+C
Uninstall.ps1            reverts everything Setup and the script changed
```

`-Verbose` on `USB-Share.ps1` prints the raw tool output and registry writes. Only one instance runs at a time. `iphone_mode.py get|set <mode>` is the standalone switch tool (`3:3:3:0` = initial, `5:3:3:0` = switched).

## Limits and known issues

- **Unsigned builds.** SmartScreen will warn you, and the publisher name in the file properties isn't a digital signature.
- **A clean driver removal can leave Windows pending a reboot.** The app names that state immediately now, but it can't clear it for you: replug first, restart Windows if that isn't enough.
- A Windows Update refresh of Apple's driver package may re-attach `AppleLowerFilter`. The symptom is the sequence failing early; press **Repair driver**.
- USB Restricted Mode: if the phone has been locked for over an hour, unlock it once after plugging in, otherwise the port is charge-only and Windows sees no device.
- The GUI is 64-bit Windows 10/11. It hasn't been tested on ARM64, whatever older versions of this README may have implied.
- One PC and one iPhone so far, as described above. Descriptors may differ across models, and `USB Share.cmd status` shows the mode bytes and NCM functions if you need to dig.

## Credits

- **[0xaander](https://github.com/0xaander/iphone-usb-reverse-tethering-windows)**, previously Baksa (`@0xbaksa`): the original project, the Windows integration, and the mode-switch sequence this fork deliberately leaves intact. The original README, including the story of building it on a flight to Bangkok, lives in that repository.
- **Synacktiv, Florian Le Minoux**: [*iOS: a journey in the USB networking stack*](https://www.synacktiv.com/en/publications/ios-a-journey-in-the-usb-networking-stack) (2024). The USB-level reverse engineering of the mode switch, the CDC-NCM configuration, and the iOS 16/17 dual-interface behaviour. This whole thing exists because of that article.
- **libimobiledevice / usbmuxd**: [`usb.c`](https://github.com/libimobiledevice/usbmuxd/blob/master/src/usb.c) and [issue #205](https://github.com/libimobiledevice/usbmuxd/issues/205), for the exact `GET_MODE`/`SET_MODE` parameters, plus [libimobiledevice #1348](https://github.com/libimobiledevice/libimobiledevice/issues/1348) for the Linux recipe.
- **libusb-win32**: [mcuee / dontech](https://github.com/mcuee/libusb-win32), the signed filter driver that makes user-space control transfers possible without replacing Apple's driver. `libusb0.dll` is redistributed under its LGPL licence; see [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md).
- **Microsoft docs**: [Configuring Usbccgp.sys to select a non-default configuration](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/selecting-the-configuration-for-a-multiple-interface--composite--usb-d) and [Enumeration of interface collections](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/support-for-interface-collections).

## Repo layout

```
gui/              the Windows app (WPF, .NET 10), its installer, and packaging scripts
Setup.ps1         one-time driver setup, self-elevating and self-verifying
Uninstall.ps1     reverts everything Setup and the engine changed
USB-Share.ps1     the engine: auto | menu | on | off | status | watch
USB Share.cmd     double-click launcher for the engine
iphone_mode.py    standalone GET_MODE / SET_MODE tool for the script path
libusb0.dll       libusb-win32 user-mode library (LGPL)
docs/             screenshots used in this README
```

## Bahasa Indonesia

USBShare membagikan internet PC Windows ke iPhone lewat satu kabel USB, tanpa hotspot dan tanpa Python. Aplikasinya sendiri berbahasa Indonesia lebih dulu, dan panduan ini juga ada di dalam aplikasi lewat tombol **Cara install driver**.

1. Colok iPhone pakai kabel data, buka kuncinya, ketuk **Percayai** kalau diminta.
2. Buka USBShare, tekan **Install driver** sekali saja. SmartScreen mungkin memperingatkan karena file-nya belum bertanda tangan (*More info → Run anyway*), dan UAC perlu diizinkan.
3. Kalau log-nya menyebut pending reboot, cabut iPhone-nya, tunggu lima detik penuh, colok lagi dalam keadaan tidak terkunci. Masih belum menjawab? Restart Windows sekali.
4. Tekan **Mulai**. Di PC yang diuji, 19 detik sampai terhubung.
5. Cek internetnya di HP.
6. Tekan **Berhenti** sebelum mencabut kabel.

Kalau macet, jangan cabut dulu. Tekan **Salin laporan** di panel Log, lalu tempel hasilnya waktu minta bantuan — isinya menyebut persis macetnya di mana.

Proyek aslinya milik [0xaander](https://github.com/0xaander/iphone-usb-reverse-tethering-windows), yang dulu bernama Baksa. Fork ini menambahkan aplikasinya, penjaga sambungan otomatis, dan dukungan internet dari LAN atau adapter Wi-Fi USB.

---

## License

[MIT](LICENSE). The `LICENSE` file keeps the original line, Copyright (c) 2026 Baksa (0xbaksa) — that's the author's former name, and it's left exactly as written — plus Lumskilat for the modifications. `libusb0.dll` is a third-party component under its own license; see [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md).
