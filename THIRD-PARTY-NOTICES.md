# Third-Party Notices

The GoTweaks source code is under the MIT License (see [`LICENSE`](LICENSE)).
The released builds are distributed under the GPL-3.0 (see
[`LICENSING.md`](LICENSING.md)). They also contain the third-party components
below, each under its own terms. The full license texts are in the
[`licenses`](licenses) folder, which the installer also copies to the PC.

---

## VIIPER (`libviiper.dll`) — GNU General Public License v3.0

GoTweaks distributes `libviiper.dll`, which is built from a **fork of VIIPER**
(originally by **Alia5**, https://github.com/Alia5/VIIPER) and is licensed under
the **GNU General Public License, version 3.0**.

- Full license text: [`licenses/VIIPER-GPLv3.txt`](licenses/VIIPER-GPLv3.txt)
- Copyright © the VIIPER authors (Alia5 and contributors)

`libviiper.dll` is built from VIIPER's `./clib/` package, which statically links
the GPL-3.0 core (device backends and USBIP server). It is therefore a GPL-3.0
work — the MIT terms VIIPER offers for its *generated client libraries* do not
apply to this DLL.

### Written offer of source (GPL-3.0 §6)

The complete corresponding source for the version of `libviiper.dll` shipped
with this release of GoTweaks — including the fork's modifications and the
build scripts used to produce it — is publicly available at:

  https://github.com/eugenecooper/VIIPER

The shipped `libviiper.dll` was built from commit
[`024aef3`](https://github.com/eugenecooper/VIIPER/tree/024aef3a5659fb54d9675929d05f155f47049c4c)
on the `viiper-controller` branch. The repository is a copy of
https://github.com/corando98/VIIPER, where the fork was developed.

> Compliance: GoTweaks resolves issue #84 via full GPL-3.0 compliance. Because
> the shipped binaries link this GPL-3.0 `libviiper.dll`, the **distributed
> combined work is conveyed under GPL-3.0** (see `COPYING` and `LICENSING.md`).
> GoTweaks' own source files remain individually MIT-licensed; the aggregate
> distribution is GPL-3.0, with complete corresponding source available from
> this repository and the VIIPER fork above.

---

## Libraries and tools

| Component | Files | License | Source |
|---|---|---|---|
| RyzenAdj | `libryzenadj.dll` | [LGPL-3.0](licenses/LGPL-3.0.txt) | https://github.com/FlyGoat/RyzenAdj |
| RTSSSharedMemoryNET | `RTSSSharedMemoryNET.dll` | [LGPL-3.0](licenses/LGPL-3.0.txt) | https://github.com/spencerhakim/RTSSSharedMemoryNET |
| PawnIO modules | `RyzenSMU.bin`, `LpcIO.bin` (inside `XboxGamingBarHelper.exe`), and the modules inside `LibreHardwareMonitorLib.dll` | [LGPL-2.1](licenses/LGPL-2.1.txt) | https://github.com/namazso/PawnIO.Modules |
| LibreHardwareMonitorLib 0.9.5-pre472 | `LibreHardwareMonitorLib.dll` | [MPL-2.0](licenses/MPL-2.0.txt) | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/4534276fb6b9484c5959ab042aeaadfe8eb5eac8 |
| RAMSPDToolkit-NDD 1.3.2 | `RAMSPDToolkit-NDD.dll` | [MPL-2.0](licenses/MPL-2.0.txt) | https://github.com/Blacktempel/RAMSPDToolkit/tree/558228f480aa30fc02ed09631e2176a977e9a3a8 |
| HidSharp 2.1.0 | `HidSharp.dll` | [Apache-2.0](licenses/Apache-2.0.txt) ([notice](licenses/HidSharp-NOTICE.txt)) | https://www.nuget.org/packages/HidSharp/2.1.0 |
| PresentMon 2.4.1 | `PresentMon.exe` | [MIT](licenses/PresentMon-MIT.txt) | https://github.com/GameTechDev/PresentMon |
| AMD ADLX | `ADLXCSharpBind.dll` | [MIT](licenses/ADLX-MIT.txt) | https://github.com/GPUOpen-LibrariesAndSDKs/ADLX |
| GamepadMotionHelpers | `GamepadMotion.dll` | [MIT](licenses/GamepadMotionHelpers-MIT.txt) | https://github.com/JibbSmart/GamepadMotionHelpers |
| InpOutx64 1.5.0 | `inpoutx64.dll` | [MIT](licenses/InpOut-MIT.txt) | https://www.highrez.co.uk/downloads/inpout32/ |
| NLog 6.0.4 | `NLog.dll` | [BSD-3-Clause](licenses/NLog-BSD-3-Clause.txt) | https://github.com/NLog/NLog |
| Nefarius.Drivers.HidHide 1.8.59 | `Nefarius.Drivers.HidHide.dll` | [MIT](licenses/Nefarius.Drivers.HidHide-MIT.txt) | https://github.com/nefarius/Nefarius.Drivers.HidHide |
| Nefarius.Utilities.DeviceManagement 4.0.0 | `Nefarius.Utilities.DeviceManagement.dll` | [MIT](licenses/Nefarius.Utilities.DeviceManagement-MIT.txt) | https://github.com/nefarius/Nefarius.Utilities.DeviceManagement |
| .NET libraries | `System.*.dll`, `Microsoft.Bcl.AsyncInterfaces.dll`, `Microsoft.Win32.Registry.dll` | [MIT](licenses/dotnet-MIT.txt) | https://github.com/dotnet/runtime |

`libryzenadj.dll` and `RTSSSharedMemoryNET.dll` are separate files, so you can
replace them with your own build. Their exact versions weren't recorded when they
were added.

## Microsoft components

These come from Microsoft and are distributed under Microsoft's own terms.

| Component | Files | Terms |
|---|---|---|
| Xbox Game Bar SDK 7.3.2506120 | `Microsoft.Gaming.XboxGameBar.*` | https://www.nuget.org/packages/Microsoft.Gaming.XboxGameBar/7.3.2506120/License |
| Windows UI Library 2.8.7 | `Microsoft.UI.Xaml.*` | https://www.nuget.org/packages/Microsoft.UI.Xaml/2.8.7/License |
| WebView2 1.0.2849.39 | `Microsoft.Web.WebView2.Core.*`, `WebView2Loader.dll` | [BSD-style](licenses/WebView2-BSD.txt) |
| Universal Windows Platform 6.2.9 | `clrcompression.dll`, `Microsoft.NET.Native.*` | https://github.com/Microsoft/dotnet/blob/master/releases/UWP/LICENSE.TXT |
| Visual C++ runtime | `Microsoft.VCLibs.*` | https://visualstudio.microsoft.com/license-terms/ |

## Images

- The controller button icons and most controller pictures are from
  [handheld-controller-glyphs](https://github.com/victor-borges/handheld-controller-glyphs)
  by victor-borges, under the [MIT License](licenses/handheld-controller-glyphs-MIT.txt).
  Some were changed for GoTweaks.
- The device pictures in `XboxGamingBar/Assets/DeviceViews` and the Desktop and
  Page button icons are Lenovo artwork. They belong to Lenovo and are **not**
  covered by the licenses of this project.

## Source code based on other projects

These parts of the GoTweaks source say that they are based on other projects:

| Part of GoTweaks | Based on | License |
|---|---|---|
| `PawnIO/PawnIOWrapper.cs` | [ZenStates-Core](https://github.com/irusanov/ZenStates-Core) | [GPL-3.0](COPYING) |
| Legion Go 2 fan control | [LeGo2-Fan-Control](https://github.com/Rodpad/LeGo2-Fan-Control) | [GPL-3.0](COPYING) |
| `LegionGoSController.cs` | [hhd](https://github.com/hhd-dev/hhd) | [LGPL-2.1](licenses/LGPL-2.1.txt) |

## Only in the source repository

`WinRing0x64.dll` ([BSD](licenses/WinRing0-BSD.txt), © OpenLibSys.org) is in the
repository but not in the released builds.

---

GoTweaks can also install or link to other programs, such as usbip-win2, HidHide,
PawnIO and RTSS. They aren't part of GoTweaks and come with their own licenses.
