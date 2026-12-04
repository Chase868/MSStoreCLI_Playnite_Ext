using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace StoreCliInstaller
{
    internal sealed class StoreCliInstallController : InstallController
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly ConcurrentDictionary<Guid, StoreCliInstallController> RunningInstalls =
            new ConcurrentDictionary<Guid, StoreCliInstallController>();
        private readonly IPlayniteAPI playniteApi;
        private readonly StoreCliInstallerSettings settings;
        private readonly CancellationTokenSource installCancellation = new CancellationTokenSource();
        private int installStarted;
        private int storeInstallCommandRunning;
        private int storeCancellationRequested;

        public StoreCliInstallController(
            Game game,
            IPlayniteAPI api,
            StoreCliInstallerSettings settings) : base(game)
        {
            playniteApi = api;
            this.settings = settings;
            Name = "Install using Microsoft Store CLI";
        }

        public override void Install(InstallActionArgs args)
        {
            StartInstallation(false);
        }

        public void InstallDirect()
        {
            StartInstallation(true);
        }

        public override void Dispose()
        {
            if (IsStoreInstallCommandActive && !IsApplicationClosing())
            {
                Interlocked.Exchange(ref storeCancellationRequested, 1);
            }

            installCancellation.Cancel();
            base.Dispose();
        }

        public static bool IsRunning(Guid gameId)
        {
            return RunningInstalls.ContainsKey(gameId);
        }

        public static bool IsStoreInstallCommandRunning(Guid gameId)
        {
            return RunningInstalls.TryGetValue(gameId, out var controller) &&
                controller.IsStoreInstallCommandActive;
        }

        public static bool CancelInstallation(Guid gameId)
        {
            if (!RunningInstalls.TryGetValue(gameId, out var controller))
            {
                return false;
            }

            if (controller.IsStoreInstallCommandActive)
            {
                Interlocked.Exchange(ref controller.storeCancellationRequested, 1);
                controller.installCancellation.Cancel();
                return true;
            }

            controller.installCancellation.Cancel();
            return true;
        }

        private bool IsStoreInstallCommandActive =>
            Interlocked.CompareExchange(ref storeInstallCommandRunning, 0, 0) != 0;

        private void StartInstallation(bool directInstall)
        {
            if (Interlocked.Exchange(ref installStarted, 1) != 0 ||
                !RunningInstalls.TryAdd(Game.Id, this))
            {
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    InstallFromStore(directInstall);
                }
                finally
                {
                    RunningInstalls.TryRemove(Game.Id, out _);
                }
            });
        }

        private void InstallFromStore(bool directInstall)
        {
            try
            {
                var cli = new StoreCliClient(settings.ShowCommandWindow);
                var product = ResolveProduct(cli);
                var installResult = settings.ShowInstallProgressDialog
                    ? InstallWithProgressDialog(product, cli)
                    : RunStoreInstallCommand(processStarted =>
                        cli.Install(product.ProductId, installCancellation.Token, processStarted));
                if (installResult.ExitCode != 0)
                {
                    throw new StoreCliException(
                        $"Store CLI failed to install {product.Name} ({product.ProductId}).",
                        installResult);
                }

                var installInfo = GetInstalledAppInfo();
                if (!directInstall)
                {
                    var installData = installInfo?.InstallDirectory == null
                        ? null
                        : new GameInstallationData
                        {
                            InstallDirectory = installInfo.InstallDirectory
                        };
                    InvokeOnInstalled(installData == null
                        ? new GameInstalledEventArgs()
                        : new GameInstalledEventArgs(installData));
                }

                MarkGameInstalled(installInfo);
            }
            catch (OperationCanceledException)
            {
                if (Interlocked.Exchange(ref storeCancellationRequested, 0) != 0)
                {
                    OpenStoreDownloadsForCancellation();
                }

                if (!directInstall)
                {
                    InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                }
            }
            catch (Exception exception)
            {
                Logger.Error(exception, $"Store CLI installation failed for {Game.Name}.");
                if (!directInstall)
                {
                    InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                }

                ShowError(exception.Message);
            }
        }

        private CliResult InstallWithProgressDialog(StoreProduct product, StoreCliClient cli)
        {
            CliResult installResult = null;
            var progressText = $"Installing {Game.Name} using Microsoft Store CLI...";
            var progressResult = OnUiThread(() =>
                playniteApi.Dialogs.ActivateGlobalProgress(
                    progressArgs =>
                    {
                        progressArgs.IsIndeterminate = true;
                        progressArgs.Text = progressText;
                        progressArgs.ProgressMaxValue = 100;
                        using (progressArgs.CancelToken.Register(() =>
                        {
                            if (IsStoreInstallCommandActive)
                            {
                                Interlocked.Exchange(ref storeCancellationRequested, 1);
                            }
                        }))
                        using (var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                            installCancellation.Token,
                            progressArgs.CancelToken))
                        {
                            installResult = RunStoreInstallCommand(processStarted =>
                                cli.Install(product.ProductId, percent =>
                                {
                                    progressArgs.CurrentProgressValue = percent;
                                    progressArgs.IsIndeterminate = false;
                                    progressArgs.Text = $"Downloading {Game.Name}: {percent}%";
                                }, linkedCancellation.Token, processStarted));
                        }
                    },
                    new GlobalProgressOptions(progressText, true)
                    {
                        IsIndeterminate = true
                    }));

            if (progressResult.Canceled)
            {
                throw new OperationCanceledException();
            }

            if (progressResult.Error != null)
            {
                ExceptionDispatchInfo.Capture(progressResult.Error).Throw();
            }

            return installResult ?? throw new InvalidOperationException(
                "The Store CLI installation did not return a result.");
        }

        private CliResult RunStoreInstallCommand(Func<Action, CliResult> install)
        {
            try
            {
                return install(() => Interlocked.Exchange(ref storeInstallCommandRunning, 1));
            }
            finally
            {
                Interlocked.Exchange(ref storeInstallCommandRunning, 0);
            }
        }

        private void OpenStoreDownloadsForCancellation()
        {
            if (IsApplicationClosing())
            {
                return;
            }

            OnUiThread(() => playniteApi.Dialogs.ShowMessage(
                $"Playnite cannot cancel the Microsoft Store install directly. Click OK to open Downloads and updates, then find {Game.Name} and choose Cancel there. Closing store.exe by itself does not cancel the Store installation.",
                "Cancel Microsoft Store installation"));

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "ms-windows-store://downloadsandupdates",
                    UseShellExecute = true
                });
            }
            catch (Exception exception) when (
                exception is Win32Exception || exception is InvalidOperationException)
            {
                Logger.Error(exception, "Could not open Microsoft Store Downloads and updates.");
                ShowError(
                    $"The Microsoft Store installation may still be running. Open Microsoft Store > Downloads and updates and cancel {Game.Name} there.");
                return;
            }
        }

        private static bool IsApplicationClosing()
        {
            var dispatcher = Application.Current?.Dispatcher;
            return dispatcher == null ||
                dispatcher.HasShutdownStarted ||
                dispatcher.HasShutdownFinished;
        }

        private StoreAppInstallInfo GetInstalledAppInfo()
        {
            string installDirectory;
            try
            {
                installDirectory = StoreAppInstallInfoLocator.FindInstallDirectory(Game.GameId);
            }
            catch (Exception exception) when (
                exception is Win32Exception ||
                exception is IOException ||
                exception is InvalidOperationException ||
                exception is TimeoutException)
            {
                Logger.Error(exception, $"Could not locate the installed Store package for {Game.Name}.");
                return null;
            }

            if (string.IsNullOrWhiteSpace(installDirectory))
            {
                Logger.Warn($"Could not find an installed Store package matching {Game.GameId} for {Game.Name}.");
                return null;
            }

            ulong? installSize = null;
            try
            {
                installSize = StoreAppInstallInfoLocator.CalculateInstallSize(installDirectory);
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is SecurityException ||
                exception is OverflowException)
            {
                Logger.Error(exception, $"Could not measure the install size for {Game.Name}.");
            }

            return new StoreAppInstallInfo(installDirectory, installSize);
        }

        private void MarkGameInstalled(StoreAppInstallInfo installInfo)
        {
            OnUiThread(() =>
            {
                var databaseGame = playniteApi.Database.Games.Get(Game.Id);
                if (databaseGame == null)
                {
                    throw new InvalidOperationException(
                        $"Playnite could not find {Game.Name} in its game database after installation.");
                }

                databaseGame.IsInstalled = true;
                if (installInfo != null)
                {
                    databaseGame.InstallDirectory = installInfo.InstallDirectory;
                    if (installInfo.InstallSize.HasValue)
                    {
                        databaseGame.InstallSize = installInfo.InstallSize.Value;
                        databaseGame.LastSizeScanDate = DateTime.Now;
                    }
                }

                playniteApi.Database.Games.Update(databaseGame);
                return true;
            });
        }

        private StoreProduct ResolveProduct(StoreCliClient cli)
        {
            var searchResult = cli.Search(Game.Name, installCancellation.Token);
            EnsureSuccess(searchResult, "search");

            var publishers = GetGamePublishers();
            var products = StoreProductTableParser.Parse(searchResult.Output).ToList();
            var exactMatches = GetExactMatches(products, publishers);

            var hasExactPublisherMatch = exactMatches.Any(product =>
                StoreProductMatcher.HasPublisherMatch(product, publishers));
            if (!hasExactPublisherMatch && publishers.Count > 0)
            {
                var publisherErrors = new List<string>();
                foreach (var publisher in publishers.Take(3))
                {
                    var publisherResult = cli.GetPublisherProducts(publisher, installCancellation.Token);
                    if (publisherResult.ExitCode == 0)
                    {
                        products.AddRange(StoreProductTableParser.Parse(publisherResult.Output));
                    }
                    else
                    {
                        publisherErrors.Add(
                            $"{publisher}: {publisherResult.GetFailureDetails()}");
                    }
                }

                exactMatches = GetExactMatches(products, publishers);
                if (exactMatches.Count == 0 && publisherErrors.Count > 0)
                {
                    Logger.Warn(
                        $"Store publisher lookup failed for {Game.Name}: {string.Join("; ", publisherErrors)}");
                }
            }

            if (exactMatches.Count == 1 &&
                publishers.Count > 0 &&
                StoreProductMatcher.HasPublisherMatch(exactMatches[0], publishers))
            {
                return exactMatches[0];
            }

            var rankedProducts = StoreProductMatcher.Rank(products, Game.Name, publishers);
            if (rankedProducts.Count == 0)
            {
                throw new StoreCliException(
                    $"No Microsoft Store game listing matched '{Game.Name}'. Check that the Store CLI can search this title.",
                    searchResult);
            }

            return SelectProduct(rankedProducts.Take(10).ToList(), exactMatches);
        }

        private List<StoreProduct> GetExactMatches(
            IEnumerable<StoreProduct> products,
            IEnumerable<string> publishers)
        {
            var exactMatches = products
                .Where(product => !product.IsAddOn && StoreProductMatcher.HasExactName(product, Game.Name))
                .GroupBy(product => product.ProductId, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();

            if (publishers.Count() == 0)
            {
                return exactMatches;
            }

            var publisherMatches = exactMatches
                .Where(product => StoreProductMatcher.HasPublisherMatch(product, publishers))
                .ToList();

            return publisherMatches.Count > 0 ? publisherMatches : exactMatches;
        }

        private StoreProduct SelectProduct(
            List<StoreProduct> candidates,
            List<StoreProduct> exactMatches)
        {
            var preferred = exactMatches.FirstOrDefault() ?? candidates[0];
            var enteredId = OnUiThread(() => ShowProductSelectionDialog(candidates, preferred.ProductId));
            if (enteredId == null)
            {
                throw new OperationCanceledException();
            }

            enteredId = enteredId.Trim();
            var selected = candidates.FirstOrDefault(product =>
                product.ProductId.Equals(enteredId, StringComparison.OrdinalIgnoreCase));
            if (selected == null)
            {
                throw new InvalidOperationException(
                    "Enter one of the Product IDs shown in the selection dialog.");
            }

            return selected;
        }

        private string ShowProductSelectionDialog(List<StoreProduct> candidates, string preferredProductId)
        {
            var nameWidth = Math.Min(45, candidates.Max(product => product.Name.Length));
            var candidateText = string.Join(
                Environment.NewLine,
                candidates.Select(product =>
                    $"{product.Name.PadRight(nameWidth)}  {product.ProductId}  {product.Publisher}  {product.Price}"));

            var window = playniteApi.Dialogs.CreateWindow(new WindowCreationOptions
            {
                ShowMinimizeButton = false,
                ShowMaximizeButton = false
            });
            window.Title = "Select Microsoft Store product";
            window.Width = 800;
            window.Height = 500;
            window.MinWidth = 640;
            window.MinHeight = 360;
            window.Owner = playniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var layout = new Grid
            {
                Margin = new Thickness(16)
            };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var instructions = new TextBlock
            {
                Text = $"Choose the Microsoft Store listing for {Game.Name}. Select and copy the Product ID if needed. Only choose the base game, not an add-on.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(instructions, 0);
            layout.Children.Add(instructions);

            var candidatesBox = new TextBox
            {
                Text = candidateText,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"),
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(candidatesBox, 1);
            layout.Children.Add(candidatesBox);

            var productIdLabel = new TextBlock
            {
                Text = "Product ID:",
                Margin = new Thickness(0, 0, 0, 4)
            };
            Grid.SetRow(productIdLabel, 2);
            layout.Children.Add(productIdLabel);

            var productIdBox = new TextBox
            {
                Text = preferredProductId,
                Margin = new Thickness(0, 0, 0, 12)
            };
            Grid.SetRow(productIdBox, 3);
            layout.Children.Add(productIdBox);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var confirmButton = new Button
            {
                Content = "Install",
                IsDefault = true,
                MinWidth = 80,
                Margin = new Thickness(0, 0, 8, 0)
            };
            confirmButton.Click += (_, _) => window.DialogResult = true;
            buttons.Children.Add(confirmButton);

            var cancelButton = new Button
            {
                Content = "Cancel",
                IsCancel = true,
                MinWidth = 80
            };
            buttons.Children.Add(cancelButton);
            Grid.SetRow(buttons, 4);
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.Children.Add(buttons);

            window.Content = layout;
            window.Loaded += (_, _) =>
            {
                productIdBox.Focus();
                productIdBox.SelectAll();
            };

            return window.ShowDialog() == true ? productIdBox.Text : null;
        }

        private List<string> GetGamePublishers()
        {
            return (Game.Publishers ?? new List<Company>())
                .Select(publisher => publisher.Name)
                .Where(publisher => !string.IsNullOrWhiteSpace(publisher))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void EnsureSuccess(CliResult result, string operation)
        {
            if (result.ExitCode != 0)
            {
                throw new StoreCliException(
                    $"Store CLI {operation} failed.",
                    result);
            }
        }

        private void ShowError(string message)
        {
            var text = message;
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                playniteApi.Dialogs.ShowErrorMessage(text, "Microsoft Store CLI");
            }
            else
            {
                dispatcher.Invoke(() =>
                    playniteApi.Dialogs.ShowErrorMessage(text, "Microsoft Store CLI"));
            }
        }

        private static T OnUiThread<T>(Func<T> action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                return action();
            }

            return dispatcher.Invoke(action);
        }
    }

    internal sealed class StoreCliException : Exception
    {
        public StoreCliException(string message, CliResult result) : base(FormatMessage(message, result))
        {
        }

        private static string FormatMessage(string message, CliResult result)
        {
            var details = result?.GetFailureDetails();
            if (string.IsNullOrEmpty(details))
            {
                return message;
            }

            const int maximumDetailsLength = 1200;
            if (details.Length > maximumDetailsLength)
            {
                details = details.Substring(0, maximumDetailsLength) + "...";
            }

            return message + Environment.NewLine + Environment.NewLine + details;
        }
    }
}
