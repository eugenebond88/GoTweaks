# GoTweaks

An Xbox Game Bar widget for gaming handhelds. Change power limits, display settings, controller options and per-game profiles without leaving your game. Made for the Lenovo Legion Go family, and useful on other Windows handhelds too.

This is a maintained fork of [corando98/GoTweaks](https://github.com/corando98/GoTweaks).

<p>
  <img src="Screenshots/quick_settings.png" width="32%" alt="Quick tab with tiles for the most-used settings">
  <img src="Screenshots/performance.png" width="32%" alt="Power tab with TDP mode and power limit">
  <img src="Screenshots/legion.png" width="32%" alt="Legion tab with controller settings">
</p>

## Install

1. Download **`GoTweaksSetup_<version>.exe`** from the [Releases page](https://github.com/eugenebond88/GoTweaks/releases).
2. Open it. Windows will probably show **"Windows protected your PC"**. That's expected, because the installer isn't signed with a paid certificate. Choose **More info → Run anyway**.
3. Click **Yes** when Windows asks for permission, then **Install**.

That's it. To open GoTweaks later, press `Win + G` and pick it from the widget menu.

On a new install, a short setup guide opens the first time. It takes you through the most important settings, such as the Legion buttons, the power limit and the overlay. You can start it again on the **System** tab, under **Customization**.

**Update:** when a new version is out, a banner appears on the Quick tab. Tap it to install. Running a newer installer works too. Your settings are kept.

**Uninstall:** go to Windows **Settings → Apps** and uninstall **GoTweaks (full uninstall)**. This also removes your GoTweaks profiles.

### If something doesn't work

- **There is no "Run anyway" button:** Smart App Control is probably on, and it blocks apps without a paid certificate.
- **Games aren't detected:** in Game Bar, open **Settings → More settings → GoTweaks** and turn on **"Know which game or app is in focus"**.
- **The overlay or fan speed is missing:** run the installer again and tick RivaTuner Statistics Server (overlay, FPS limit) or PawnIO (fan speed, extra sensors).
- **The installer fails:** the details are in `%TEMP%\GoTweaks-Setup.log`.

## Features

**On any supported Windows PC**

- **Quick tiles:** one-tap access to your most-used settings, plus your own keyboard shortcuts
- **Power:** TDP limit, TDP Boost, AutoTDP (holds a target FPS), Sticky TDP, CPU Boost and EPP
- **Auto power mode:** switches the Windows power mode while you play, so that the CPU or the built-in GPU gets the power, whichever holds the game back. It goes by how evenly the frames come, not only by the FPS. If you keep CPU boost off, it switches boost on while a game needs it. The overlay shows the mode it is using.
- **Per-game profiles:** your settings switch automatically when a game starts
- **Display:** resolution, refresh rate, HDR and colors
- **Performance overlay:** FPS, frametime, temperatures, power, battery and more (needs RivaTuner Statistics Server)
- **Lossless Scaling:** scaling and frame generation settings (needs [Lossless Scaling](https://store.steampowered.com/app/993090/Lossless_Scaling/))
- **Gamepad navigation:** everything can be used without a mouse

**With AMD Radeon graphics**

- Radeon Super Resolution, Fluid Motion Frames, Anti-Lag, Boost, Chill and Image Sharpening
- FSR Upgrade tile (Ryzen Z2 Extreme, Z2 A, AI 9 or AI Max, with Adrenalin driver 26.12.1 or newer): games with FSR 3.1 or newer can use the FSR 4 of the graphics driver. The overlay shows when FSR 4 is running, and whether it is the Lite model.

**With an external graphics card (eGPU)**

- Eject and connect tile, and the card's own readings in the performance overlay
- Full power while the card is connected: CPU boost, your highest TDP and the best performance power mode. Your own settings come back when you disconnect the card.
- AMD features that do nothing for games on a card from another maker (RSR, Anti-Lag, Chill and so on) are hidden while it is connected. Your settings for them are kept.
- Windows Game Mode is turned off while the card is connected, if it would hold the card back (Ryzen Z2 Extreme: Game Mode puts games on the slow processor cores). Your own setting comes back when you disconnect the card. If you turn Game Mode on again in between, GoTweaks leaves it on.

**On Legion Go, Legion Go S and Legion Go 2**

- Performance modes, fan curve and battery charge limit
- Button remapping, stick deadzones, gyro, joystick as mouse and desktop controls (the controller as mouse and keyboard, paused while a game runs)
- Controller emulation: Xbox, DualSense, Switch or Steam controller (needs extra drivers, offered in the app)
- Stick lighting, vibration and touchpad settings

**On GPD Win Mini, Win 4 and Win 5**

- Fan control

Some features depend on the exact model. This fork is tested on a Legion Go 2.

![Performance overlay in the Panel style, with sample values](Screenshots/osd.png)

## Requirements

- 64-bit Windows 10 (version 1903 or later) or Windows 11
- Xbox Game Bar

## Development

See [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) for building GoTweaks and publishing releases.

## Credits

- [namquang93](https://github.com/namquang93) for the original project
- [corando98](https://github.com/corando98) for developing GoTweaks into what it is today ([donate to corando98](https://www.paypal.com/paypalme/corando98))
- Mute from the Legion Go Discord for testing and feedback
- [GameTechPlanet](https://www.youtube.com/@GameTechPlanet) for the [video overview](https://www.youtube.com/watch?v=6zoOBG9X_WU) of an earlier version
- LibreHardwareMonitor, RyzenAdj, RTSSSharedMemoryNET, AMD ADLX, VIIPER and HidHide, which GoTweaks builds on

## License

The GoTweaks source code is under the [MIT License](LICENSE). The released builds include a GPL-3.0 library and are distributed under the [GPL-3.0](COPYING). See [LICENSING.md](LICENSING.md) for details.
