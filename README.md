# Be Good Launcher

A small launcher for Windows. It installs the horror game **Be Good**, keeps it up to date and repairs damaged files.

The launcher is open source (MIT). The game it downloads is a separate program, is not open source, and is not part of this repository or of the launcher file. The MIT license here covers only the files in this repository. It gives no rights to the game, its code, art, sounds or story, or to the name "Be Good": all rights to those are reserved.

## What it does

- Installs itself into a folder you choose, with a Start menu shortcut and an entry in the list of Windows apps.
- Downloads the game from the [releases of CerberusX1/BeGood](https://github.com/CerberusX1/BeGood/releases). An update downloads only the pieces that changed, and every piece is checked with SHA-256.
- "Verify game files" finds damaged or missing files and repairs only those.
- Updates itself.
- Changes the graphics settings of the game.
- Installs Microsoft's Visual C++ runtime if the PC does not have it. Windows asks first.

## Download

Be Good is sold on [itch.io](https://cerberusx1.itch.io/be-good), and the launcher (`BeGoodSetup.exe`) comes with it. Windows 10 or 11, 64-bit.

## What it changes on your PC, and how to remove it

The launcher lists its changes before you install. To remove everything, open Windows Settings > Apps, choose "Be Good" and Uninstall. Your saved games stay in `%LOCALAPPDATA%\BeGood\Saved`; delete that folder too if you do not want them.

## Privacy policy

The launcher collects no personal data and has no analytics, ads or accounts. It connects only to GitHub (`github.com`, `raw.githubusercontent.com` and the servers GitHub sends its downloads from) to read the newest version number, the list of changes, the game's picture and the game files. As with every download, GitHub sees your IP address: see [GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement).

The game is a separate program with its own online features.

## Build

No tools to install: it uses the C# compiler that comes with Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Each push is built by GitHub Actions: [`.github/workflows/build.yml`](.github/workflows/build.yml).

| File | What it is |
|---|---|
| `BeGoodLauncher.cs` | Window, install, uninstall, self-update, start |
| `LauncherDelta.cs`, `DeltaCore.cs` | Piece-by-piece download, check and repair |
| `GraphicsOptions.cs` | Graphics settings |
| `MakeDelta.cs` | For the developer: cuts a new game version into pieces |
| `UpdateServer.cs` | For the developer: a local server to test updates |

## Code signing policy

The launcher is not signed yet. An application to the SignPath Foundation is planned. See [CODE_SIGNING.md](CODE_SIGNING.md).
