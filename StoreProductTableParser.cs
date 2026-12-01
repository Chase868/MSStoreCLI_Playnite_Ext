using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace StoreCliInstaller
{
    internal static class StoreProductTableParser
    {
        private static readonly Regex AnsiEscape = new Regex(@"\x1B\[[0-?]*[ -/]*[@-~]", RegexOptions.Compiled);

        public static IReadOnlyList<StoreProduct> Parse(string output)
        {
            var products = new List<StoreProduct>();
            if (string.IsNullOrWhiteSpace(output))
            {
                return products;
            }

            string[] headers = null;
            StoreProduct current = null;
            var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawLine in output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                var line = AnsiEscape.Replace(rawLine, string.Empty).Trim();
                if (line.Length == 0 || (!line.Contains("│") && !line.Contains("|")))
                {
                    continue;
                }

                var delimiter = line.Contains("│") ? '│' : '|';
                var cells = SplitCells(line, delimiter);
                if (cells.Length == 0)
                {
                    continue;
                }

                if (cells.Any(cell => cell.Equals("Product ID", StringComparison.OrdinalIgnoreCase)))
                {
                    headers = cells;
                    columns.Clear();
                    for (var index = 0; index < headers.Length; index++)
                    {
                        columns[headers[index]] = index;
                    }

                    current = null;
                    continue;
                }

                if (headers == null ||
                    !columns.TryGetValue("Name", out var nameIndex) ||
                    !columns.TryGetValue("Product ID", out var idIndex) ||
                    !columns.TryGetValue("Publisher", out var publisherIndex) ||
                    !columns.TryGetValue("Categories", out var categoriesIndex))
                {
                    continue;
                }

                if (cells.Length != headers.Length)
                {
                    continue;
                }

                var productId = cells[idIndex].Trim();
                if (!string.IsNullOrEmpty(productId))
                {
                    current = new StoreProduct
                    {
                        Name = cells[nameIndex].Trim(),
                        ProductId = productId,
                        Publisher = cells[publisherIndex].Trim(),
                        Categories = cells[categoriesIndex].Trim(),
                        Price = GetOptionalCell(cells, columns, "Price"),
                        GamePass = GetOptionalCell(cells, columns, "Gamepass")
                    };
                    products.Add(current);
                }
                else if (current != null)
                {
                    current.Name = AppendContinuation(current.Name, cells[nameIndex]);
                    current.Publisher = AppendContinuation(current.Publisher, cells[publisherIndex]);
                    current.Categories = AppendContinuation(current.Categories, cells[categoriesIndex]);
                    current.Price = AppendContinuation(current.Price, GetOptionalCell(cells, columns, "Price"));
                    current.GamePass = AppendContinuation(current.GamePass, GetOptionalCell(cells, columns, "Gamepass"));
                }
            }

            return products;
        }

        private static string[] SplitCells(string line, char delimiter)
        {
            var cells = line.Split(delimiter);
            if (cells.Length >= 2 && string.IsNullOrWhiteSpace(cells[0]))
            {
                cells = cells.Skip(1).ToArray();
            }

            if (cells.Length >= 2 && string.IsNullOrWhiteSpace(cells[cells.Length - 1]))
            {
                cells = cells.Take(cells.Length - 1).ToArray();
            }

            return cells.Select(cell => cell.Trim()).ToArray();
        }

        private static string GetOptionalCell(
            string[] cells,
            IDictionary<string, int> columns,
            string columnName)
        {
            return columns.TryGetValue(columnName, out var index) ? cells[index].Trim() : string.Empty;
        }

        private static string AppendContinuation(string value, string continuation)
        {
            continuation = continuation?.Trim();
            if (!string.IsNullOrEmpty(continuation))
            {
                return string.IsNullOrEmpty(value) ? continuation : value + " " + continuation;
            }

            return value;
        }
    }
}
