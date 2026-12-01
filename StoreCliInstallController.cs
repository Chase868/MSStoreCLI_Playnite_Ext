using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace StoreCliInstaller
{
    internal sealed class StoreCliInstallController : InstallController
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly IPlayniteAPI playniteApi;
        private int installStarted;

        public StoreCliInstallController(Game game, IPlayniteAPI api) : base(game)
        {
            playniteApi = api;
            Name = "Install using Microsoft Store CLI";
        }

        public override void Install(InstallActionArgs args)
        {
            if (Interlocked.Exchange(ref installStarted, 1) != 0)
            {
                return;
            }

            Task.Run(InstallFromStore);
        }

        private void InstallFromStore()
        {
            try
            {
                var product = ResolveProduct();
                var installResult = new StoreCliClient().Install(product.ProductId);
                if (installResult.ExitCode != 0)
                {
                    throw new StoreCliException(
                        $"Store CLI failed to install {product.Name} ({product.ProductId}).",
                        installResult);
                }

                InvokeOnInstalled(new GameInstalledEventArgs());
            }
            catch (OperationCanceledException)
            {
                InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
            }
            catch (Exception exception)
            {
                Logger.Error(exception, $"Store CLI installation failed for {Game.Name}.");
                InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                ShowError(exception.Message);
            }
        }

        private StoreProduct ResolveProduct()
        {
            var cli = new StoreCliClient();
            var searchResult = cli.Search(Game.Name);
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
                    var publisherResult = cli.GetPublisherProducts(publisher);
                    if (publisherResult.ExitCode == 0)
                    {
                        products.AddRange(StoreProductTableParser.Parse(publisherResult.Output));
                    }
                    else
                    {
                        publisherErrors.Add(
                            $"{publisher}: {GetFailureDetails(publisherResult)}");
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
            var lines = candidates.Select(product =>
                $"{product.Name} | {product.ProductId} | {product.Publisher} | {product.Price}");

            var prompt =
                $"Choose the Store listing for {Game.Name} by entering its Product ID. " +
                "Only choose the base game, not an add-on." +
                Environment.NewLine + Environment.NewLine +
                string.Join(Environment.NewLine, lines);

            var result = OnUiThread(() =>
                playniteApi.Dialogs.SelectString(prompt, "Select Microsoft Store product", preferred.ProductId));

            if (!result.Result)
            {
                throw new OperationCanceledException();
            }

            var enteredId = result.SelectedString?.Trim();
            var selected = candidates.FirstOrDefault(product =>
                product.ProductId.Equals(enteredId, StringComparison.OrdinalIgnoreCase));
            if (selected == null)
            {
                throw new InvalidOperationException(
                    "Enter one of the Product IDs shown in the selection dialog.");
            }

            return selected;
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
                    $"Store CLI {operation} failed. {GetFailureDetails(result)}",
                    result);
            }
        }

        private static string GetFailureDetails(CliResult result)
        {
            var details = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
            details = details?.Trim();
            return string.IsNullOrEmpty(details)
                ? $"Exit code: {result.ExitCode}."
                : details;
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
            var details = string.IsNullOrWhiteSpace(result?.Error) ? result?.Output : result.Error;
            details = details?.Trim();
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
