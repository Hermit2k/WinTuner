# WinTuner — Windows 10/11 CPU, GPU & DNS Tuner

🇬🇧 **English** | [🇻🇳 Tiếng Việt](README.vi.md)

**WinTuner** is a lightweight, open-source, single-file C# Windows utility that automatically detects your hardware (Intel/AMD CPU, NVIDIA GPU, and active Wi-Fi/LAN/USB network adapters) to control thermals, apply NVIDIA VF-curve Undervolt/Overclock via MSI Afterburner, and switch DNS + DoH in 1 click.

- **Zero background bloat:** Portable executable (~80 KB), no background services installed.
- **Bilingual UI (`EN / VI`):** Automatically matches your Windows language on first launch, with an instant live **`🌐 EN / VI`** toggle in the top-right corner.
- **100% Transparent & Easy to Build:** Single C# source file ([WinTuner.cs](WinTuner.cs)) — compiles natively on any Windows 10/11 PC using the built-in `.NET Framework 4.x` compiler (`build.bat`), no Visual Studio required.

---

## Features

### 1. System-Wide 1-Click Presets
- **Cool Gaming:** Caps CPU to base clock (disables Turbo Boost to cut heat drastically) + activates balanced GPU Undervolt (`Profile 3`).
- **Office & Battery:** Caps CPU to ~80% + closes MSI Afterburner so discrete laptop GPUs (Optimus) can fully sleep.
- **Factory Default:** Restores CPU Full Turbo + closes MSI Afterburner.

### 2. CPU Clock & Power Tuning (Intel & AMD — Windows 10/11)
- Automatically reads your CPU name and base clock from Windows to calculate real clock estimates.
- 4 quick presets (**Ultra Cool**, **Cool & Gaming**, **Balanced Cool**, **Factory Default**) plus collapsible **Advanced CPU Tuning** (Max Processor State %, Turbo Boost Mode `0–4`, Windows Power Overlay, and optional apply-on-battery DC).
- Built-in **2-second CPU Load Test** to verify actual peak clock under load.

### 3. Automatic NVIDIA GPU Undervolt / Overclock (via MSI Afterburner)
- **7-layer MSI Afterburner auto-detection:** Checks saved path, running process, 32/64-bit Registry & Uninstall entries, Start Menu/Desktop shortcuts, and all fixed drives (`C:`, `D:`, `E:`...), plus a manual **`📂 Browse .exe...`** picker for portable/custom installs.
- **Reads your GPU's actual stock `[Defaults] VFCurve`** directly from MSI Afterburner's `VEN_10DE*.cfg` (with fallback to existing profiles & `VirtualStore`), then **auto-generates 5 graduated safe presets** (`P1` Ultra Cool → `P5` High Perf, conservative `+120 MHz` offset).
- **Manual UV / OC Panel:**
  - Pick exact hardware voltage steps (`mV`), Core clock (`MHz`, step `15 MHz`), and VRAM offset (`-500` to `+2000 MHz`).
  - Live safety indicator showing exact OC delta vs. stock clock at the chosen voltage.
  - Always preserves your 5 default presets and creates a one-time `*.wintuner_orig.bak` backup before writing.
- **Smart Alerts:** Automatically warns if MSI Afterburner is missing, if no NVIDIA GPU is present, or if the stock VF curve hasn't been exported yet (with exact 1-time `Ctrl+F` init instructions and automatic dGPU wake-up on Optimus laptops).

### 4. Multi-Provider Network & DNS Switcher (Wi-Fi · Ethernet · USB Tethering)
- 1-click selector with **IPv4 + IPv6 + DNS-over-HTTPS (DoH on Windows 11)** across Wi-Fi, wired Ethernet, and phone USB tethering:
  - **AdGuard Unfiltered (`94.140.14.140` — Gaming / Steam friendly ★)**
  - **AdGuard AdBlock (`94.140.14.14`)**
  - **Cloudflare (`1.1.1.1`)**, **Google (`8.8.8.8`)**, **OpenDNS (`208.67.222.222`)**
- **Default ISP** 1-click DHCP reset (useful for hotel/cafe Wi-Fi captive portals).

---

## Requirements
- **Windows 10 / Windows 11 (64-bit)** (Administrator privileges required for Windows Power Plans, DNS/DoH, and MSI Afterburner profile config).
- **MSI Afterburner** *(optional — only needed for NVIDIA GPU Undervolt/OC)*. Official download: https://www.msi.com/Landing/afterburner/graphics-cards
  - *First-time VF Curve setup (if WinTuner asks):* Click **Open Afterburner ↗** → press **`Ctrl+F`** (Curve Editor) → nudge any dot slightly → click **Apply (`✓`)** → click **Save (`💾`)** to **Profile 1** → click **↻ Recheck** in WinTuner.

---

## Download or Build from Source
- **Pre-built binary:** Download `WinTuner.exe` from the [Releases](https://github.com/Hermit2k/WinTuner/releases) page.
- **Build from source (no IDE needed):**
  1. Clone or download this repository.
  2. Double-click **`build.bat`** — Windows's built-in `csc.exe` compiles `WinTuner.exe` in ~1 second.

---

## Safety & Disclaimer
- Because the pre-built `.exe` is unsigned, Windows SmartScreen may show an *"Unknown publisher"* prompt. You can inspect [WinTuner.cs](WinTuner.cs) directly and run `build.bat` yourself for 100% peace of mind.
- Every GPU has different silicon quality (silicon lottery). If a manual OC crashes a game, simply click **Stop / Sleep GPU** (closes MSI Afterburner) or restart Windows to immediately revert to stock clocks.
- Released under the **MIT License** — use at your own discretion.
