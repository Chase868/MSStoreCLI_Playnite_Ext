using System.IO;
using System.Threading;
using StoreCliInstaller;
using Xunit;

namespace StoreCliInstaller.Tests;

public sealed class StoreProductTests
{
    [Fact]
    public void Parse_RejoinsWrappedCellsAndKeepsProductId()
    {
        const string output = """
            ┌───────────────────────────┬──────────────┬───────────────────────────┬───────────────────────────┬────────┬──────────┐
            │ Name                      │ Product ID   │ Publisher                 │ Categories                │ Price  │ Gamepass │
            ├───────────────────────────┼──────────────┼───────────────────────────┼───────────────────────────┼────────┼──────────┤
            │ Minecraft Dungeons:       │ 9NGG3CWJMC7V │                           │ Add-on                    │ $5.99  │ No       │
            │ Jungle Awakens for        │              │                           │                           │        │          │
            │ Windows                   │              │                           │                           │        │          │
            │ Dune: Awakening           │ 9PJ6FV3130QZ │ Funcom                    │ Action & adventure        │ $34.99 │ Yes      │
            └───────────────────────────┴──────────────┴───────────────────────────┴───────────────────────────┴────────┴──────────┘
            """;

        var products = StoreProductTableParser.Parse(output);

        Assert.Equal(2, products.Count);
        Assert.Equal("Minecraft Dungeons: Jungle Awakens for Windows", products[0].Name);
        Assert.Equal("9NGG3CWJMC7V", products[0].ProductId);
        Assert.True(products[0].IsAddOn);
        Assert.False(products[1].IsAddOn);
    }

    [Fact]
    public void Rank_PrioritizesExactTitleAndPublisherAndExcludesAddOns()
    {
        var products = new[]
        {
            Product("Dune: Awakening Deluxe Edition", "EDITION", "Funcom"),
            Product("Dune: Awakening", "WRONG-PUBLISHER", "Other"),
            Product("Dune: Awakening", "ADDON", "Funcom", "Add-on"),
            Product("Dune: Awakening", "EXACT", "Funcom")
        };

        var ranked = StoreProductMatcher.Rank(products, "Dune: Awakening", new[] { "Funcom" });

        Assert.Equal(new[] { "EXACT", "WRONG-PUBLISHER", "EDITION" },
            ranked.Select(product => product.ProductId));
        Assert.True(StoreProductMatcher.HasPublisherMatch(ranked[0], new[] { "Funcom" }));
    }

    [Fact]
    public void FailureDetails_IncludeBothOutputStreamsOrExitCode()
    {
        var detailedFailure = new CliResult(23, "install output", "install error");
        var emptyFailure = new CliResult(9, string.Empty, string.Empty);

        Assert.Equal("install error" + Environment.NewLine + "install output" +
            Environment.NewLine + "Exit code: 23.",
            detailedFailure.GetFailureDetails());
        Assert.Equal("Exit code: 9.", emptyFailure.GetFailureDetails());
    }

    [Fact]
    public void Install_DoesNotLaunchProcessWhenCancellationIsAlreadyRequested()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var processStarted = false;

        Assert.Throws<OperationCanceledException>(() =>
            new StoreCliClient().Install(
                "9WZDNCRFHV60",
                cancellation.Token,
                () => processStarted = true));
        Assert.False(processStarted);
    }

    [Theory]
    [InlineData("Embark.arc-raiders_kd876xf6dde24", "Embark.arc-raiders")]
    [InlineData("Vendor.Game_Name_1234567890", "Vendor.Game_Name")]
    [InlineData("invalid-family", null)]
    [InlineData("Vendor.Game_1234;Write-Output bad", null)]
    public void GetPackageName_ParsesValidPackageFamilyNames(string packageFamilyName, string expected)
    {
        Assert.Equal(expected, StoreAppInstallInfoLocator.GetPackageName(packageFamilyName));
    }

    [Fact]
    public void CalculateInstallSize_IncludesFilesInSubdirectories()
    {
        var installDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(installDirectory, "nested"));

        try
        {
            File.WriteAllBytes(Path.Combine(installDirectory, "root.bin"), new byte[3]);
            File.WriteAllBytes(Path.Combine(installDirectory, "nested", "game.bin"), new byte[5]);

            Assert.Equal(8UL, StoreAppInstallInfoLocator.CalculateInstallSize(installDirectory));
        }
        finally
        {
            Directory.Delete(installDirectory, true);
        }
    }

    [Theory]
    [InlineData("Downloading: 5%", 5)]
    [InlineData("Downloading: 100%", 100)]
    [InlineData("Downloading: 101%", -1)]
    [InlineData("Installing: 50%", -1)]
    public void TryParseInstallProgress_ParsesOnlyValidDownloadPercentages(string line, int expected)
    {
        var parsed = StoreCliClient.TryParseInstallProgress(line, out var percent);

        Assert.Equal(expected >= 0, parsed);
        if (parsed)
        {
            Assert.Equal(expected, percent);
        }
    }

    private static StoreProduct Product(
        string name,
        string productId,
        string publisher,
        string categories = "Action & adventure")
    {
        return new StoreProduct
        {
            Name = name,
            ProductId = productId,
            Publisher = publisher,
            Categories = categories
        };
    }
}
