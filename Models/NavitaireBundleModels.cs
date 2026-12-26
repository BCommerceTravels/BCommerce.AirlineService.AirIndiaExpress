namespace BCommerce.AirlineService.AirIndiaExpress.Models
{
    // Bundles (design doc §12): priced for the booking in state after trip/sell, one journey per call, and sold on that
    // journey at booking. Shapes as AIX sends them (sample 9. Bundles, steps 4 and 5; the 2027 IX test answers).

    /// <summary>Body of POST api/nsk/v1/booking/bundle/availability.</summary>
    internal sealed class NavitaireBundleAvailabilityRequest
    {
        /// <summary>Empty: every bundle on sale.</summary>
        public string BundleCode { get; init; } = string.Empty;
        public string CurrencyCode { get; init; } = string.Empty;
        public string JourneyKey { get; init; } = string.Empty;
        public string ResidentCountry { get; init; } = string.Empty;
        public List<string> PassengerKeys { get; init; } = new();

        /// <summary>Only the bundles valid for this fare, route and passengers.</summary>
        public bool FilterBundles { get; init; } = true;
    }

    /// <summary>One bundle of the availability answer (the answer's data is a list of these).</summary>
    internal sealed class NavitaireBundleOffer
    {
        public string? BundleCode { get; init; }

        /// <summary>False for an entry that cannot be sold (sample: DEL, no price and no contents).</summary>
        public bool HasPrice { get; init; }

        /// <summary>Per journey key; one entry, the journey asked for.</summary>
        public Dictionary<string, NavitaireBundleJourneyPrices?>? PricesByJourney { get; init; }
    }

    internal sealed class NavitaireBundleJourneyPrices
    {
        public string? JourneyKey { get; init; }

        /// <summary>One row per sold passenger type (ADT, CHD).</summary>
        public List<NavitaireBundlePrice?>? Prices { get; init; }
    }

    internal sealed class NavitaireBundlePrice
    {
        public string? PassengerType { get; init; }

        /// <summary>The bundle's price for one passenger of this type on this journey.</summary>
        public decimal TotalPrice { get; init; }

        public decimal TaxTotal { get; init; }

        /// <summary>What the bundle holds; their own prices are the stand-alone prices, not charged again.</summary>
        public List<NavitaireBundleIncludedSsr?>? IncludedSsrs { get; init; }
    }

    internal sealed class NavitaireBundleIncludedSsr
    {
        public string? SsrCode { get; init; }
        public List<NavitaireBundleSsrDetail?>? LegSsrs { get; init; }
        public List<NavitaireBundleSsrDetail?>? SegmentSsrs { get; init; }
        public NavitaireBundleSsrDetail? JourneySsr { get; init; }
    }

    /// <summary>The part of an included SSR the tier shows: its display name.</summary>
    internal sealed class NavitaireBundleSsrDetail
    {
        public string? Name { get; init; }
    }

    /// <summary>POST api/nsk/v1/booking/journeys/{journeyKey}/bundles.</summary>
    internal sealed class NavitaireSellBundleRequest
    {
        public string BundleCode { get; init; } = string.Empty;
        public List<string> PassengerKeys { get; init; } = new();

        /// <summary>Never asks AIX to waive the bundle's price: the price paid is the one offered.</summary>
        public bool ForceWaveOnSell { get; init; }

        public string CurrencyCode { get; init; } = string.Empty;
    }
}
