using System.Collections.Generic;
using Playnite.SDK;
using Playnite.SDK.Data;

namespace StoreCliInstaller
{
    public sealed class StoreCliInstallerSettings : ObservableObject
    {
        private bool showDirectInstallMenuItem = true;
        private bool showInstallProgressDialog;
        private bool showCommandWindow;

        public bool ShowDirectInstallMenuItem
        {
            get => showDirectInstallMenuItem;
            set => SetValue(ref showDirectInstallMenuItem, value);
        }

        public bool ShowInstallProgressDialog
        {
            get => showInstallProgressDialog;
            set => SetValue(ref showInstallProgressDialog, value);
        }

        public bool ShowCommandWindow
        {
            get => showCommandWindow;
            set => SetValue(ref showCommandWindow, value);
        }
    }

    public sealed class StoreCliInstallerSettingsViewModel : ObservableObject, ISettings
    {
        private readonly StoreCliInstallerPlugin plugin;
        private StoreCliInstallerSettings editingClone;
        private StoreCliInstallerSettings settings;

        public StoreCliInstallerSettings Settings
        {
            get => settings;
            set
            {
                settings = value;
                OnPropertyChanged();
            }
        }

        public StoreCliInstallerSettingsViewModel(StoreCliInstallerPlugin plugin)
        {
            this.plugin = plugin;
            Settings = plugin.LoadPluginSettings<StoreCliInstallerSettings>() ??
                new StoreCliInstallerSettings();
        }

        public void BeginEdit()
        {
            editingClone = Serialization.GetClone(Settings);
        }

        public void CancelEdit()
        {
            Settings = editingClone;
        }

        public void EndEdit()
        {
            plugin.SavePluginSettings(Settings);
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            return true;
        }
    }
}
