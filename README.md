# GoTweaks

Tune your gaming handheld without leaving the game. GoTweaks is an Xbox Game Bar widget for power, display, controller and per-game settings, and it has its own performance overlay. It's made for the Lenovo Legion Go family. Many features work on other Windows handhelds too, but not the power limit.

Developed by [eugenebond88](https://github.com/eugenebond88), based on the awesome work of [corando98](https://github.com/corando98/GoTweaks).

**[Download the latest version](https://github.com/eugenebond88/GoTweaks/releases/latest)** · [What's new](https://github.com/eugenebond88/GoTweaks/releases) · [Report a problem](https://github.com/eugenebond88/GoTweaks/issues/new?template=bug_report.yml)

<p>
  <img src="Screenshots/quick_settings.png" width="32%" alt="Quick tab with tiles for the most-used settings">
  <img src="Screenshots/performance.png" width="32%" alt="Power tab with TDP mode and power limit">
  <img src="Screenshots/legion.png" width="32%" alt="Legion tab with controller settings">
</p>

## Highlights

- **Ready in minutes:** one installer, a short setup guide on the first start, and updates with one tap.
- **Auto power mode:** while you play, the power goes to the CPU or the built-in GPU, whichever is holding the game back. The goal is a smooth game, not only a higher FPS number.
- **Made for eGPUs too:** eject and reconnect the card from the widget. While it's connected, your handheld runs at full power.
- **An overlay that explains your FPS:** real and generated frames, 1% low, DLSS, FSR and XeSS, and whether the CPU or the GPU is the limit.
- **FSR 4 in more games:** one tile turns on the FSR 4 in AMD's graphics driver for games with FSR 3.1 or newer.
- **Your Legion buttons:** choose what they do, without Legion Space getting in the way.
- **Made for the controller:** you can use everything without a mouse.

## Install

1. Download **`GoTweaksSetup_<version>.exe`** from the [latest release](https://github.com/eugenebond88/GoTweaks/releases/latest).
2. Open it. Windows will probably show **"Windows protected your PC"**. That's expected, because the installer isn't signed with a paid certificate. Choose **More info → Run anyway**.
3. Click **Yes** when Windows asks for permission, then **Install**.

That's it. To open GoTweaks later, press `Win + G` and pick it from the widget menu. If you want it to come before all other widgets, turn on **First in Game Bar** on the **System** tab, under **Customization**.

On a new install, the setup guide opens by itself and takes you through the most important settings, such as the Legion buttons, the power limit and the overlay. You can start it again on the **System** tab, under **Customization**.

**Update:** when a new version is out, a banner appears on the Quick tab. Tap it to install. You can also check yourself under **System → About**. Your settings are kept.

**Uninstall:** go to Windows **Settings → Apps** and uninstall **GoTweaks**. This also removes your GoTweaks profiles. Within about a minute, GoTweaks also puts the Windows settings it changed back and removes the rest of itself.

### If something doesn't work

- **There is no "Run anyway" button:** Smart App Control is probably on, and it blocks apps without a paid certificate.
- **Games aren't detected:** in Game Bar, open **Settings → More settings → GoTweaks** and turn on **"Know which game or app is in focus"**.
- **The Legion buttons don't do what you chose:** turn on **Disable Legion Space** on the **Legion** tab. You can undo this at any time.
- **The overlay or FPS limit is missing:** run the installer again and tick RivaTuner Statistics Server.
- **The installer fails:** the details are in `%TEMP%\GoTweaks-Setup.log`.

Still stuck? [Report the problem](https://github.com/eugenebond88/GoTweaks/issues/new?template=bug_report.yml), or use the button under **System → About**.

## Features

### Power

- CPU boost and energy preference (EPP)
- Power limit (TDP), TDP Boost and Sticky TDP (Legion Go family)
- **AutoTDP** adjusts the power limit to hold a target FPS (Legion Go family). Only real frames count, not generated ones.
- **Auto power mode** switches the Windows power mode while you play on the built-in GPU. If you keep CPU boost off, it turns boost on while a game needs it.

### Games and display

- Per-game profiles that switch automatically when a game starts
- Resolution and refresh rate, also on an external monitor, plus HDR and colors
- Volume, and the brightness of the built-in screen
- Scaling and frame generation with [Lossless Scaling](https://store.steampowered.com/app/993090/Lossless_Scaling/) (sold separately)
- Tiles for the desktop, Task Manager, Explorer and hibernating, and for your own keyboard shortcuts

### Performance overlay

![Performance overlay in the Panel style, with sample values](Screenshots/osd.png)

- FPS, 1% low, frame time, and the input delay in games that report it
- Load, temperature, power and clock speed of the CPU and GPU, plus memory and battery
- Four styles: Panel, Bar, Text only and Classic

It needs RivaTuner Statistics Server, which the installer offers.

### AMD graphics

- Radeon Super Resolution, Fluid Motion Frames, Anti-Lag, Boost, Chill and Image Sharpening
- **FSR Upgrade** lets games with FSR 3.1 or newer use the FSR 4 in the graphics driver. It needs a Ryzen Z2 Extreme, Z2 A, AI 9 or AI Max and the Adrenalin driver 26.12.1 or newer. The overlay shows when FSR 4 is running.

### External graphics card (eGPU)

- Eject and reconnect the card with a tile, and see its own readings in the overlay
- Full power while it's connected: CPU boost, your highest TDP and the best performance power mode
- Windows Game Mode is turned off where it would slow down games on the card (Ryzen Z2 Extreme)
- AMD features that do nothing on a card from another maker are hidden

Your own settings come back when you disconnect the card.

### Legion Go, Legion Go S and Legion Go 2

- Performance modes, fan curve and battery charge limit
- Button remapping, stick deadzones, gyro and joystick as mouse
- Desktop controls: the controller as mouse and keyboard, paused while a game runs
- Controller emulation: Xbox, DualSense, Switch or Steam controller (needs extra drivers, offered in the app)
- Stick lighting, vibration and touchpad settings
- Lenovo driver updates

## Requirements

- 64-bit Windows 10 (version 1903 or later) or Windows 11
- Xbox Game Bar

GoTweaks is developed and tested on a Legion Go 2. Some features depend on the exact model. ASUS ROG handhelds aren't supported for now.

## Development

See [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) for building GoTweaks and publishing releases.

## Credits

GoTweaks is based on the awesome work of [corando98](https://github.com/corando98), who built the [version](https://github.com/corando98/GoTweaks) this app grew out of. You can thank them with a [donation](https://www.paypal.com/paypalme/corando98).

Thanks also to:

- [namquang93](https://github.com/namquang93), who started the project
- everyone who has [contributed code](https://github.com/eugenebond88/GoTweaks/graphs/contributors)
- Mute from the Legion Go Discord for testing and feedback
- [GameTechPlanet](https://www.youtube.com/@GameTechPlanet) for the [video overview](https://www.youtube.com/watch?v=6zoOBG9X_WU) of an earlier version
- the projects GoTweaks builds on: LibreHardwareMonitor, RTSSSharedMemoryNET, AMD ADLX, VIIPER and HidHide

## License

The GoTweaks source code is under the [MIT License](LICENSE). The released builds include a GPL-3.0 library and are distributed under the [GPL-3.0](COPYING). See [LICENSING.md](LICENSING.md) for details.
