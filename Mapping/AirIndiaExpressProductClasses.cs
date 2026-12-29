namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>AIX product classes (spec 4.7). dotREZ returns only the code; the names come from the spec.</summary>
    internal static class AirIndiaExpressProductClasses
    {
        /// <summary>Family fare: valid only for 2 or more passengers.</summary>
        internal const string Family = "FM";

        /// <summary>Round trip fare: valid only on round trip bookings.</summary>
        internal const string RoundTrip = "NT";

        internal const int FamilyMinimumPassengers = 2;

        /// <summary>The longest product class code put into a fare rules path (spec 4.7 codes are two letters).</summary>
        private const int MaxCodeLength = 4;

        private static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["LT"] = "Economy Lite",
            ["EC"] = "Economy Regular",
            [Family] = "Economy Friends & Family",
            [RoundTrip] = "Economy Round Trip",
            ["EP"] = "Economy Sale Fare",
            ["BT"] = "Economy Promotional Fare",
            ["OF"] = "Economy Flex",
            ["HF"] = "Premium Flex",
            ["FS"] = "Corporate Full Flex",
            ["SM"] = "SME"
        };

        /// <summary>The spec name, or the code itself for a class the spec does not list (e.g. CL, FP).</summary>
        internal static string Name(string? productClass)
        {
            var code = (productClass ?? string.Empty).Trim().ToUpperInvariant();
            return Names.TryGetValue(code, out var name) ? name : code;
        }

        /// <summary>
        /// The product class as a code safe to put into a path: 1–4 letters or digits, upper case. Null for anything else
        /// (empty, a space, a slash, a spec name), so a caller never builds a path from it.
        /// </summary>
        internal static string? CodeOf(string? productClass)
        {
            var code = (productClass ?? string.Empty).Trim().ToUpperInvariant();
            return code.Length is > 0 and <= MaxCodeLength && code.All(char.IsAsciiLetterOrDigit) ? code : null;
        }

        /// <summary>
        /// The code of a class shown by <see cref="Name"/>: the spec name read back to its code, or a code shown as itself.
        /// Null when the text is neither (a FareOffers tier's bundle label). Used for keys cached without the class.
        /// </summary>
        internal static string? CodeOfName(string? shown)
        {
            var text = (shown ?? string.Empty).Trim();
            var named = Names.FirstOrDefault(pair => string.Equals(pair.Value, text, StringComparison.OrdinalIgnoreCase));
            return named.Key != null ? named.Key : CodeOf(text);
        }
    }
}
