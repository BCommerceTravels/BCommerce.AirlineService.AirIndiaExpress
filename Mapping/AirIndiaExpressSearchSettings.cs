using System.Globalization;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.Shared.DTOs;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>
    /// The supplier settings search uses besides the login (design doc §5), and the optional display names of bundles by
    /// code (design doc §12; empty or null: AIX's own names are used).
    /// </summary>
    internal sealed record AirIndiaExpressSearchSettings(
        string Currency,
        IReadOnlyList<string> FareTypes,
        IReadOnlyList<string> ProductClasses,
        string? PromoCode,
        IReadOnlyDictionary<string, string> BaggageByProductClass,
        int? ResultCount,
        IReadOnlyDictionary<string, string>? BundleNames = null)
    {
        private const char ListSeparator = ',';
        private const char PairSeparator = ':';

        /// <summary>Null when no supplier currency is configured (the search is then not sent: fail closed).</summary>
        internal static AirIndiaExpressSearchSettings? From(ProviderSessionData? sessionData)
        {
            var currency = sessionData?.SupplierCurrency?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(currency))
            {
                return null;
            }

            var config = sessionData?.SuppConfigList;
            return new AirIndiaExpressSearchSettings(
                currency,
                CodeList(Get(config, AirIndiaExpressConfigKeys.FareTypes)) ?? AirIndiaExpressConfigKeys.DefaultFareTypes,
                CodeList(Get(config, AirIndiaExpressConfigKeys.ProductClasses)) ?? AirIndiaExpressConfigKeys.DefaultProductClasses,
                Get(config, AirIndiaExpressConfigKeys.PromoCode)?.Trim() is { Length: > 0 } promo ? promo : null,
                BaggageMap(Get(config, AirIndiaExpressConfigKeys.BaggageByProductClass)),
                int.TryParse(Get(config, AirIndiaExpressConfigKeys.ResultCount), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0 ? count : null,
                BaggageMap(Get(config, AirIndiaExpressConfigKeys.BundleNames)));
        }

        private static string? Get(IDictionary<string, string>? config, string key) =>
            config != null && config.TryGetValue(key, out var value) ? value : null;

        /// <summary>"R, mc" → ["R", "MC"]; null when the value has no code (the default then applies).</summary>
        internal static IReadOnlyList<string>? CodeList(string? value)
        {
            var codes = (value ?? string.Empty)
                .Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(code => code.ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            return codes.Count > 0 ? codes : null;
        }

        /// <summary>"EC:15, LT:0 Kg" → {EC: "15", LT: "0 Kg"}; entries without a class or a value are ignored.</summary>
        internal static IReadOnlyDictionary<string, string> BaggageMap(string? value)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in (value ?? string.Empty).Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = entry.Split(PairSeparator, 2, StringSplitOptions.TrimEntries);
                if (parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0)
                {
                    map[parts[0]] = parts[1];
                }
            }

            return map;
        }
    }
}
