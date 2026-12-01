using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using Playnite.SDK;
using Playnite.SDK.Plugins;

namespace StoreCliInstaller
{
    public sealed class StoreCliInstallerPlugin : GenericPlugin
    {
        private static readonly Guid XboxLibraryPluginId =
            Guid.Parse("7e4fbb5e-2ae3-48d4-8ba0-6b30e7a4e287");

        private readonly StoreCliInstallerSettingsViewModel settings;

        public override Guid Id { get; } =
            Guid.Parse("3d9951bb-9b1c-4e4c-8a7b-2d3174d4b222");

        public StoreCliInstallerPlugin(IPlayniteAPI api) : base(api)
        {
            settings = new StoreCliInstallerSettingsViewModel(this);
            Properties = new GenericPluginProperties
            {
                HasSettings = true
            };
        }

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return settings;
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            return new StoreCliInstallerSettingsView();
        }

        public override IEnumerable<InstallController> GetInstallActions(GetInstallActionsArgs args)
        {
            var game = args?.Game;
            if (!IsEligibleGame(game))
            {
                yield break;
            }

            yield return new StoreCliInstallController(game, PlayniteApi, settings.Settings);
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            if (args?.IsGlobalSearchRequest == true ||
                args?.Games?.Count != 1 ||
                !IsXboxLibraryPcGame(args.Games[0]))
            {
                yield break;
            }

            var selectedGame = args.Games[0];
            if (StoreCliInstallController.IsRunning(selectedGame.Id))
            {
                yield return new GameMenuItem
                {
                    Description = StoreCliInstallController.IsStoreInstallCommandRunning(selectedGame.Id)
                        ? "Open Microsoft Store downloads to cancel"
                        : "Cancel Store CLI operation",
                    Action = menuArgs =>
                    {
                        var game = menuArgs?.Games?.SingleOrDefault();
                        if (game != null)
                        {
                            StoreCliInstallController.CancelInstallation(game.Id);
                        }
                    }
                };
                yield break;
            }

            if (!settings.Settings.ShowDirectInstallMenuItem || selectedGame.IsInstalled)
            {
                yield break;
            }

            yield return new GameMenuItem
            {
                Description = "Install using Microsoft Store CLI",
                Action = menuArgs =>
                {
                    var game = menuArgs?.Games?.SingleOrDefault();
                    if (IsEligibleGame(game))
                    {
                        new StoreCliInstallController(game, PlayniteApi, settings.Settings).InstallDirect();
                    }
                }
            };
        }

        private static bool IsEligibleGame(Playnite.SDK.Models.Game game)
        {
            return IsXboxLibraryPcGame(game) && !game.IsInstalled;
        }

        private static bool IsXboxLibraryPcGame(Playnite.SDK.Models.Game game)
        {
            return game != null &&
                game.PluginId == XboxLibraryPluginId &&
                game.GameId?.StartsWith("CONSOLE_", StringComparison.OrdinalIgnoreCase) != true;
        }
    }
}
