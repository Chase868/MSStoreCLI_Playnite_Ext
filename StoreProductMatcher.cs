using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace StoreCliInstaller
{
    internal static class StoreProductMatcher
    {
        public static List<StoreProduct> Rank(
            IEnumerable<StoreProduct> products,
            string gameName,
            IEnumerable<string> gamePublishers)
        {
            var normalizedName = Normalize(gameName);
            var normalizedPublishers = (gamePublishers ?? Enumerable.Empty<string>())
                .Select(Normalize)
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return products
                .Where(product => product != null && !product.IsAddOn && !string.IsNullOrWhiteSpace(product.ProductId))
                .GroupBy(product => product.ProductId, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderByDescending(product => Normalize(product.Name) == normalizedName)
                .ThenByDescending(product => normalizedPublishers.Count > 0 &&
                    normalizedPublishers.Contains(Normalize(product.Publisher), StringComparer.OrdinalIgnoreCase))
                .ThenByDescending(product => Normalize(product.Name).StartsWith(normalizedName, StringComparison.Ordinal))
                .ThenByDescending(product => Normalize(product.Name).Contains(normalizedName))
                .ThenBy(product => product.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static bool HasExactName(StoreProduct product, string gameName)
        {
            return Normalize(product?.Name) == Normalize(gameName);
        }

        public static bool HasPublisherMatch(StoreProduct product, IEnumerable<string> publishers)
        {
            var normalizedPublisher = Normalize(product?.Publisher);
            return !string.IsNullOrEmpty(normalizedPublisher) &&
                (publishers ?? Enumerable.Empty<string>())
                    .Select(Normalize)
                    .Any(publisher => publisher == normalizedPublisher);
        }

        private static string Normalize(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var normalized = value.Normalize(NormalizationForm.FormKC);
            var builder = new StringBuilder(normalized.Length);
            foreach (var character in normalized)
            {
                if (char.IsLetterOrDigit(character))
                {
                    builder.Append(char.ToLowerInvariant(character));
                }
            }

            return builder.ToString();
        }
    }
}
