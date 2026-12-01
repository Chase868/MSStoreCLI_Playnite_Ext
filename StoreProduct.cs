using System;
using System.Linq;

namespace StoreCliInstaller
{
    internal sealed class StoreProduct
    {
        public string Name { get; set; }

        public string ProductId { get; set; }

        public string Publisher { get; set; }

        public string Categories { get; set; }

        public string Price { get; set; }

        public string GamePass { get; set; }

        public bool IsAddOn
        {
            get
            {
                return (Categories ?? string.Empty)
                    .Split(',')
                    .Any(category => category.Trim().Equals("Add-on", StringComparison.OrdinalIgnoreCase));
            }
        }
    }
}
