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
