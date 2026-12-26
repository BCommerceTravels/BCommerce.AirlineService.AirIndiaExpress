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
    }
}
