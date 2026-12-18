# VOID Launcher — Windows desktop app

This folder contains the Windows launcher source. The first implementation targets Windows 10/11 and .NET 8 WPF.

## Build
Install the .NET 8 SDK on Windows, then run from this directory:

```powershell
dotnet restore
dotnet build -c Release
dotnet run
```

The app does not collect Microsoft credentials or tokens. Sign-in and game launch are delegated to the official Minecraft Launcher. The initial build provides local mod-folder inspection, safe enable/disable toggles, opening the mods folder, and launching the official launcher.

Target game: Minecraft 1.21.1 / Fabric.
