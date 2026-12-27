# Development

## Building

Needs Visual Studio or Build Tools with the UWP workload, the Windows 10.0.26100 SDK and [Inno Setup 6](https://jrsoftware.org/isinfo.php):

```powershell
.\scripts\Build.ps1 -BumpVersion -Installer
```

The files end up in `dist`.

## Publishing a release

1. On GitHub, open **Actions** → **Build and release** → **Run workflow**. It raises the version, builds and signs everything, and creates a draft release.
2. Download the setup from the draft and try it.
3. The draft lists the commits since the last release. Rewrite that list for users, then click **Publish release**.

Keep the setup attached under its name (`GoTweaksSetup_<version>.exe`): the app looks for that file and only installs it if it is signed with the same key as the installed version. If the key ever changes, people have to install that version by hand.

For a beta, tick **Set as a pre-release**. The app does not offer pre-releases as updates, so people have to download them from the Releases page. Keep the tag as `v0.3.xxxx` without "beta", because the app cannot read other version formats.

The signing key is the repository secret `SIGNING_CERT_PFX` (a base64-encoded .pfx without a password). Its subject must stay `CN=dg`, or Windows treats the app as a different one.

## Silent install

From an elevated prompt:

```powershell
.\GoTweaksSetup_<version>.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```
