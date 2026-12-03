# Microsoft Store CLI Installer for Playnite

This generic Playnite plugin adds **Install using Microsoft Store CLI** as an install action for uninstalled PC games imported by Xbox library integration. It does not replace or modify the Xbox integration.

The plugin searches with `store search "<game name>" --type games`, uses the Xbox-imported publisher metadata to rank results, and filters Store add-ons out of automatic matching. If there is not one clear title-and-publisher match, it asks for a Product ID from the candidate list. It then runs `store install <product-id>`.

The CLI must be available as `store.exe` for the same Windows account running Playnite. Search and publisher lookups have a 90-second timeout. Nonzero exit codes and process errors are reported in Playnite; a successful CLI exit marks the game installed. After installation, the add-on uses the Xbox game's package-family ID to find its registered Windows app package, sets Playnite's install directory, and measures the package folder size. If Windows does not expose a matching package or the folder cannot be scanned, the install still succeeds and the lookup failure is logged.

The regular Playnite **Install** action remains available and keeps Playnite's action chooser. The add-on can also provide **Install using Microsoft Store CLI** directly in the game's right-click menu, bypassing that chooser. Product selection may still be requested if the Store match is ambiguous.

## Build

Install the .NET SDK and run:

```powershell
dotnet build .\StoreCliInstaller.csproj -c Release
dotnet test .\tests\StoreCliInstaller.Tests.csproj -c Release
```

The build output contains the plugin assembly and `extension.yaml`. Run `.\package.ps1` to create a `.pext` package in `artifacts`.

## Load in Playnite for testing

Build the plugin, then open Playnite settings and go to **For developers**. Add the build output folder to **External extensions**:

```text
C:\Users\Chase\Documents\store-install\bin\Release\net462\
```

If you built with `.\package.ps1`, use the corresponding `artifacts\build\` folder instead. Use the corresponding absolute path if the project is in a different folder. Add the output folder containing `StoreCliInstaller.dll` and `extension.yaml`, not the `.pext` file. Restart Playnite so it loads the extension.

To test it, use an uninstalled PC game imported by Xbox library integration. The standard **Install** action still shows Playnite's chooser; the direct right-click command runs the CLI path without that chooser. The Store CLI must be available as `store.exe` to the same Windows account running Playnite. Close Playnite before rebuilding into an external-extension folder because its loaded plugin DLL may be locked. This external-extension workflow is for development; `.\package.ps1` creates the `.pext` distribution package.

In the add-on settings, **Show the direct Store CLI install command in the game's right-click menu** controls the direct command. **Show a progress dialog** displays the download percentage emitted by the Store CLI and provides a Cancel button; phases without percentage output remain indeterminate. Canceling stops the Store CLI process and opens Microsoft Store's **Downloads and updates** page, but does not itself cancel the Store-managed installation. To cancel the actual install, choose **Cancel** for the game in that Store page. For a direct install without the progress dialog, right-click the game and choose **Open Microsoft Store downloads to cancel**. Windows restricts the Store install-cancellation API to Microsoft-developed apps, so this manual Store UI step is required.

Enable **Show the Store CLI install command window (debug)** to display the install command's console output. Product searches remain captured in the background so the plugin can parse their results. In debug mode, the progress dialog (if enabled) remains indeterminate because install output is sent to the console instead.

The plugin targets Playnite's .NET Framework 4.6.2 SDK and is intended for Windows.
