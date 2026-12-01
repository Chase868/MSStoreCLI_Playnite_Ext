# Microsoft Store CLI Installer for Playnite

This generic Playnite plugin adds **Install using Microsoft Store CLI** as an install action for uninstalled PC games imported by Xbox library integration. It does not replace or modify the Xbox integration.

The plugin searches with `store search "<game name>" --type games`, uses the Xbox-imported publisher metadata to rank results, and filters Store add-ons out of automatic matching. If there is not one clear title-and-publisher match, it asks for a Product ID from the candidate list. It then runs `store install <product-id>`.

The CLI must be available as `store.exe` for the same Windows account running Playnite. Search and publisher lookups have a 90-second timeout. Install errors are reported in Playnite; a successful CLI exit marks the game installed.

## Build

Install the .NET SDK and run:

```powershell
dotnet build .\StoreCliInstaller.csproj -c Release
dotnet test .\tests\StoreCliInstaller.Tests.csproj -c Release
```

The build output contains the plugin assembly and `extension.yaml`. Run `.\package.ps1` to create a `.pext` package in `artifacts`.

The plugin targets Playnite's .NET Framework 4.6.2 SDK and is intended for Windows.
