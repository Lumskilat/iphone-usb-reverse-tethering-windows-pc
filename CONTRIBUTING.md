# Contributing

Thanks for looking. Issues and pull requests are welcome in English or Indonesian — write in whichever is easier, and don't apologise for either.

This is a fork. The technique at the centre of it — the CDC-NCM mode switch, the `usbccgp` settings, the ICS wiring, and the order those steps happen in — is [0xaander](https://github.com/0xaander/iphone-usb-reverse-tethering-windows)'s work, and this fork leaves it intact on purpose. What the fork adds is the Windows app around it. Keep that distinction in mind when you change something, and keep it in the credits.

## Building

You need the .NET 10 SDK on Windows. There are no NuGet packages in the app, so a clean clone builds without a restore dance.

```powershell
cd gui
.\build.ps1                  # Debug build, then the self-test
.\screenshot.ps1             # demo screenshots: ID dark, EN dark, ID light
.\publish.ps1                # one self-contained .exe in dist\
.\publish.ps1 -Mode Keduanya # self-contained and small, side by side
```

Release builds live in `gui\packaging\` (`build-release.ps1`, `build-installer.ps1`). Paths are relative to the clone: output goes to `<project>\dist`, and the portable Inno Setup is expected in `<project>\tools\inno-setup-6.7.4`. Both `dist/` and `tools/` are gitignored, and `-OutputDir` / `-InnoDir` override either one. Don't hardcode a drive letter into a script — the next person to clone this won't have your folders.

`USBShare.exe --selftest` is the test suite. It plays the watchdog through momentary glitches, iOS resets, unplugs, adapters that come back with a new GUID, dropped ICS, vanished Wi-Fi, leases that never arrive, and backoff up to its ceiling, plus the engine parser, statistics, language completeness, theme contrast, and XAML layout. Run it before you open a pull request, and add a check when you fix something it should have caught.

What the self-test can't prove is the part that matters most: the real engine, the driver, and a real iPhone.

## Rules that aren't up for trade

- **The mode-switch sequence in `USB-Share.ps1` stays as it is.** It came out of experiment on hardware, and steps that look redundant are usually there because Windows did something surprising once. Speed it up around the edges if you like — polling intervals, repeated probes, fixed sleeps — but don't reorder the switch, the registry writes, and the device restart.
- **The disconnect watchdog keeps its patience.** Three bad samples in a row *and* at least eight seconds since the first, before the app admits a drop. The original loop declared the phone gone on a single failed check, switched ICS off itself, and then waited for a physical unplug, so one slow probe killed a healthy session. That's the bug this app exists to fix; a faster-feeling reconnect that brings it back isn't an improvement.
- **While an iPhone is plugged in, the app doesn't give up.** Failures back off — 5, 10, 20, 40, then 60 seconds — and then keep trying.
- **Uninstalling from Control Panel leaves nothing behind.** No app folder, no shortcuts, no registry keys in either view, no data in any profile, no temp leftovers. Driver removal is asked about in an interactive uninstall and happens silently only with `/REMOVEDRIVER=1`, because taking someone's driver away unasked isn't ours to decide. If you touch the installer, prove the clean uninstall again by installing, running it until data exists, then uninstalling and checking every trace.
- **Credits and the licence don't move.** The `LICENSE` line `Copyright (c) 2026 Baksa (0xbaksa)` is the original author's former name and stays exactly as written; human-readable text names [0xaander](https://github.com/0xaander/iphone-usb-reverse-tethering-windows), Synacktiv, and libusb-win32. The self-test checks some of this, which is deliberate.
- **No "bypass", no "stealth".** This shares your own PC's connection with your own phone over a cable you plugged in, with UAC prompts and a visible log. Describe it that way in code, docs, and release notes.

## Evidence, not vibes

Claims about tethering need a real iPhone. Demo mode (`--demo`) proves layout, language, and animation; it proves nothing about connecting, and its numbers are invented. If your change touches the engine, the driver, ICS, or reconnection, include the log from a real session in the pull request — the app's **Salin laporan** button gives you exactly that, timing lines and all.

Say what you tested on, and say what you didn't. "One PC, one iPhone, from a clean driver" is a perfectly good sentence, and it's the one in the README today. A change that you couldn't test on hardware can still be worth merging, as long as the pull request doesn't pretend otherwise.

Visual changes need a capture of the real window, not an offscreen render. Offscreen rendering can't see DWM's own caption buttons or real acrylic, and this project has already shipped a bug that hid in exactly that gap. Long real names, both themes, both languages.

## Small things that help

- Indonesian is the app's first language and English switches live, so new UI text needs both. The self-test fails on a missing key.
- Animations stay calm and short, and they become instant under reduced motion, transparency off, or high contrast.
- Don't stack large builds in the repo or the release. Publish the small build by default, the self-contained one when it's a deliverable.
- Text that goes to GitHub shouldn't pass through PowerShell on the way. That's where the mojibake in an earlier release came from.

## Bahasa Indonesia

Singkatnya: build pakai .NET 10 lewat `gui\build.ps1`, jalankan `USBShare.exe --selftest` sebelum membuka pull request, dan jangan korbankan urutan mode switch atau kesabaran watchdog demi kecepatan. Uninstall harus bersih tanpa jejak, kredit 0xaander dan baris LICENSE-nya tidak diubah, dan klaim soal tethering butuh log dari iPhone asli — mode demo cuma membuktikan tampilan. Tulis saja apa yang sudah kamu uji dan apa yang belum; itu jauh lebih membantu daripada klaim besar.
