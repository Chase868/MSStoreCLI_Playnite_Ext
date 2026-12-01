using System;
using System.Collections.Generic;
using Playnite.SDK;
using Playnite.SDK.Plugins;

namespace StoreCliInstaller
{
    public sealed class StoreCliInstallerPlugin : GenericPlugin
    {
        private static readonly Guid XboxLibraryPluginId =
            Guid.Parse("7e4fbb5e-2ae3-48d4-8ba0-6b30e7a4e287");

        public override Guid Id { get; } =
            Guid.Parse("3d9951bb-9b1c-4e4c-8a7b-2d3174d4b222");

        public StoreCliInstallerPlugin(IPlayniteAPI api) : base(api)
        {
        }

        public override IEnumerable<InstallController> GetInstallActions(GetInstallActionsArgs args)
        {
            var game = args?.Game;
            if (game == null ||
                game.PluginId != XboxLibraryPluginId ||
                game.IsInstalled ||
                game.GameId?.StartsWith("CONSOLE_", StringComparison.OrdinalIgnoreCase) == true)
            {
                yield break;
            }

            yield return new StoreCliInstallController(game, PlayniteApi);
        }
    }
}
