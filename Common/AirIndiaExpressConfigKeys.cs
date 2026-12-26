namespace BCommerce.AirlineService.AirIndiaExpress.Common
{
    /// <summary>Optional supplier config keys (SuppConfigList), with their defaults (design doc §5, §12).</summary>
    internal static class AirIndiaExpressConfigKeys
    {
        /// <summary>Display name per bundle code: "VLPR:Xpress Biz,VLPS:Xpress Value" (FareOffers, design doc §12).</summary>
        internal const string BundleNames = "BundleNames";

        /// <summary>Comma list of dotREZ fare types: R retail, MC corporate, SC SME.</summary>
        internal const string FareTypes = "FareTypes";

        /// <summary>Comma list of product classes to search.</summary>
        internal const string ProductClasses = "ProductClasses";

        /// <summary>dotREZ promotion code, e.g. a corporate code.</summary>
        internal const string PromoCode = "PromoCode";

        /// <summary>Check-in allowance per product class: "EC:15,EP:15,LT:0 Kg".</summary>
        internal const string BaggageByProductClass = "BaggageByProductClass";

        /// <summary>Keep only the N cheapest results (same key as CoreFares / GetFares).</summary>
        internal const string ResultCount = "showresultcount";

        /// <summary>Spec 4.6.2: retail fares.</summary>
        internal static readonly IReadOnlyList<string> DefaultFareTypes = new[] { "R" };

        /// <summary>Spec 4.6.2: the retail product classes (Regular, Sale, Round Trip, Family, Promotional).</summary>
        internal static readonly IReadOnlyList<string> DefaultProductClasses = new[] { "EC", "EP", "NT", "FM", "BT" };
    }
}
