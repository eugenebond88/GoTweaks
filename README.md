# GoTweaks Widget

A powerful Game Bar widget for controlling gaming settings with your controller. Designed for handheld gaming PCs with deep integration for Legion Go, AMD Radeon GPUs, and performance tuning.

[![Video Overview](https://img.youtube.com/vi/6zoOBG9X_WU/0.jpg)](https://www.youtube.com/watch?v=6zoOBG9X_WU)

*Video by [GameTechPlanet](https://www.youtube.com/@GameTechPlanet) - Note: Installation has been simplified and the widget has received many updates since this video.*

## Features

### Quick Settings
Customizable dashboard with quick-access tiles for your most-used settings.

- One-tap toggles for TDP Mode, Profile, Overlay, Lossless Scaling
- Custom keyboard shortcut tiles with add/remove functionality
- Device-specific tiles that appear when supported hardware is detected

![Screenshot: Quick Settings](Screenshots/quick_settings.png)

---

### Performance Control
Fine-tune power and CPU settings for optimal performance or battery life.

**TDP Management:**
- **Custom TDP** - Adjust system power limits with real-time monitoring
- **Sticky TDP** - Automatically restore TDP if changed by other apps
- **TDP Boost** - Per-game boost with separate SPPT/FPPT controls

**AutoTDP (Beta):**
- Automatically adjusts TDP to maintain your target FPS
- Smart algorithm finds the minimum power needed
- Real-time status shown in OSD overlay

**CPU Controls:**
- **CPU Boost** - Enable or disable CPU boost
- **CPU EPP** - Energy Performance Preference (0-100)
- **Min/Max CPU State** - Control CPU clock speed range

![Screenshot: Performance Tab](Screenshots/performance.png)

---

### Per-Game Profiles
Automatically apply your preferred settings when each game launches.

- Automatic profile switching on game detection
- Saves all performance settings per game:
  - TDP, TDP Boost, CPU settings
  - AMD Radeon features
  - Lossless Scaling configuration
  - Legion Go controller settings (if applicable)

![Screenshot: Profiles Tab](Screenshots/profiles.png)

---

### Legion Go Support
Comprehensive support for Legion Go and Legion Go S with automatic device detection.

**Performance Modes:**
- Quiet, Balanced, Performance, and Custom modes
- Custom TDP with fine-grained control (SPL, SPPL, FPPT)
- Fan Full Speed toggle

**Controller Settings:**
- **Button Remapping** - Customize M2, M3, Y1, Y2, Y3 buttons
- **Remap type** - Remap to Keyboard shortcuts, keys, gamepad actions, mouse buttons.
- **Joystick to Mouse** - Emulate a mouse using either the left or rigth stick
- **Desktop Controls** - Maps the controls to mouse, left mouse button, and right click, similar to Rog Ally. 
- **Nintendo Layout** - Swap button layout
- **Stick Deadzones** - Adjust left/right stick deadzones (0-50%)
- **Gyroscope Settings:**
  - Enable/disable with target selection
  - Sensitivity X/Y adjustment
  - Invert axes options
  - Activation mode (Hold/Toggle) with button selection
- **Vibration Mode** - Configure vibration behavior
- **Touchpad Haptics** - Toggle haptic feedback

**RGB Lighting:**
- Light mode, color, brightness, and speed control
- Power light toggle

**Other:**
- Touchpad toggle
- Battery charge limit

![Screenshot: Legion Go Tab](Screenshots/legion.png)

![Screenshot: Controller Settings](Screenshots/legion_controller.png)

---

### AMD Radeon Features
GPU-based enhancements for AMD graphics cards.

**Upscaling & Frame Generation:**
- **Radeon Super Resolution (RSR)** - GPU upscaling with sharpness control
- **AMD Fluid Motion Frames (AFMF)** - Frame generation

**Performance:**
- **Radeon Anti-Lag** - Reduce input latency
- **Radeon Boost** - Dynamic resolution scaling

**Power Saving:**
- **Radeon Chill** - Reduce power when idle with min/max FPS control

**Image Quality:**
- **Image Sharpening** - Enhance visual clarity
- **Display Color Controls** - Brightness, contrast, saturation, color temperature

![Screenshot: AMD Features Tab](Screenshots/amd.png)

---

### Lossless Scaling Integration
Control Lossless Scaling directly from the widget.

- Launch and manage Lossless Scaling
- Configure scaling type and factor
- Frame generation modes (LSFG2, LSFG3)
- Auto-scaling with delay configuration
- Anime4K and FSR optimization options
- Per-profile configurations

![Screenshot: Scaling Tab](Screenshots/scaling.png)

---

### Graphics Settings
Display and resolution management.

- Resolution control with auto-detection
- Refresh rate adjustment
- HDR toggle (when supported)

![Screenshot: Graphics Tab](Screenshots/graphics.png)

---

### Performance Overlay (OSD)
Real-time on-screen display powered by RivaTuner Statistics Server.

**Multiple Detail Levels:**
- Off, Minimal, Standard, Detailed

**Metrics Displayed:**
- FPS and frametime graph
- CPU/GPU usage and temperatures
- Power consumption
- Memory and VRAM usage
- Battery level and status
- Fan speed (supported devices)
- TDP Limits (SPL/SPPT/FPPT) or current performance mode
- AutoTDP status (in detailed mode)

![Screenshot: OSD Overlay](Screenshots/osd.png)

---

### Controller Navigation
Designed for full gamepad control - no mouse needed.

- D-pad navigation between all controls
- Visual focus indicators
- Automatic scroll to focused items
- Works with Xbox, PlayStation, and other controllers

---

## Installation

1. Download `GoTweaksSetup_<version>.exe` from [Releases](https://github.com/eugenecooper/GoTweaks/releases) and open it.
2. If Windows shows "Windows protected your PC", choose **More info** → **Run anyway**. The setup is not signed with a paid certificate, so Windows does not know it.
3. Approve the administrator prompt and click **Install**.

The setup:
- closes Game Bar and GoTweaks if they are open
- trusts the GoTweaks certificate on this PC and installs the widget
- sets up the helper, which starts with admin rights at every sign-in
- offers RivaTuner Statistics Server and PawnIO if they are missing

To update, run a newer setup. Your profiles and settings are kept.

If the setup fails, the details are in `%TEMP%\GoTweaks-Setup.log`.

**Silent install** (from an elevated prompt): `GoTweaksSetup_<version>.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART`

### Open the Widget

Press `Win + G` and choose **GoTweaks** in the widget menu.

### Enable Game Detection

Required for per-game profiles and AutoTDP:

1. Open Xbox Game Bar → **Settings** → **More Settings**
2. Find the **GoTweaks** widget
3. Enable **"Know which game or app is in focus"**

### Uninstall

In Windows **Settings** → **Apps**, uninstall **GoTweaks (full uninstall)**. This makes hidden controllers visible again and removes the helper, the widget, your GoTweaks profiles and the certificate. RTSS, PawnIO, HidHide and other shared programs stay installed.

### Building It Yourself

Needs Visual Studio or Build Tools with the UWP workload, the Windows 10.0.26100 SDK and [Inno Setup 6](https://jrsoftware.org/isinfo.php):

```powershell
.\scripts\Build.ps1 -BumpVersion -Installer
```

The files end up in `dist`.

### Publishing a Release

1. On GitHub, open **Actions** → **Build and release** → **Run workflow**. It raises the version, builds and signs everything, and creates a draft release.
2. Download the setup from the draft and try it.
3. Edit the draft if needed and click **Publish release**. The app then offers the update to existing users.

Do not mark it as a pre-release and keep all three files attached: the in-app update checks need the `.msixbundle` and the `.zip`, and skip pre-releases.

The signing key is the repository secret `SIGNING_CERT_PFX` (a base64-encoded .pfx without a password). Its subject must stay `CN=dg`, or Windows treats the app as a different one.

### Removing Legion Space OEM Widget
Legion Space widget if undesired can be removed using the following command from a Powershell admin shell, 

```reg delete "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\GamingConfiguration" /v OEMGameBarwidget /f```
Now you can remove the widget by goings to Settings->Apps->Uninstall LegionGoWidget
To ReAdd: 
```reg add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\GamingConfiguration" /v OEMGameBarwidget /t REG_SZ /d "LegionGoGameBarWidget_ra2g5j82mn5h8" /f```


---

## Requirements

- Windows 10/11
- Xbox Game Bar
- **Optional:**
  - [RivaTuner Statistics Server](https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download/) (required for OSD overlay)
  - [PawnIO](https://github.com/SuporteTI/PawnIO) (required for extended sensors like fan speed, GPU power draw on some devices)
  - AMD GPU (for Radeon features)
  - Legion Go/Go S (for device-specific features)
  - Lossless Scaling (for scaling integration)

### Smart App Control

**Important:** Windows Smart App Control may interfere with this application. If you experience issues with the app not working correctly, you may need to disable Smart App Control in Windows Security settings.

Note: Other gaming software like ASUS Armoury Crate (for ROG Ally) also faces similar compatibility issues with Smart App Control.

---

## Technology

100% free and open source. Built with C#.

### Libraries
- **LibreHardwareMonitor** - Hardware sensors and monitoring
- **RyzenAdj** - AMD TDP control
- **RTSSSharedMemoryNET** - Custom implementation with frametime graph support, optimized for low CPU and memory usage
- **ADLX** - AMD Display Library for Radeon features

---

## Credits

Original project by [namquang93](https://github.com/namquang93).

**Special Thanks:**
- **Mute** (Legion Go Discord) - For always being available for testing and providing valuable user feedback
- **[GameTechPlanet](https://www.youtube.com/@GameTechPlanet)** - For the opportunity to showcase the app and covering the widget's use cases
- **The Community** - For reporting issues and helping make this app better for everyone

## Support Development
- Donations are always appreciated, do not feel obligated to donate. Anything helps
- [Donate](https://www.paypal.com/paypalme/corando98)

## License

This project is open source. See LICENSE file for details.





