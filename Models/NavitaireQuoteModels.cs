namespace BCommerce.AirlineService.AirIndiaExpress.Models
{
    // Body of POST api/nsk/v2/bookings/quote, as AIX prices infants and reprices a journey (samples "Booking_Quote_OB_INF",
    // 1.2.4, 1.5.4).

    internal sealed class NavitaireQuoteRequest
    {
        /// <summary>The INFT items; null (not sent) when no infant travels.</summary>
        public List<NavitaireSsrMarket>? Ssrs { get; init; }
        public List<NavitaireQuoteKey> Keys { get; init; } = new();
        public NavitairePassengerTypes Passengers { get; init; } = new();
        public string CurrencyCode { get; init; } = string.Empty;
        public string? PromotionCode { get; init; }
    }

    internal sealed class NavitaireSsrMarket
    {
        public NavitaireSsrMarketDesignator Market { get; init; } = new();
        public List<NavitaireSsrPassengerItem> Items { get; init; } = new();
    }

    internal sealed class NavitaireSsrMarketDesignator
    {
        public NavitaireFlightIdentifier Identifier { get; init; } = new();
        public string Destination { get; init; } = string.Empty;
        public string Origin { get; init; } = string.Empty;

        /// <summary>yyyy-MM-dd.</summary>
        public string DepartureDate { get; init; } = string.Empty;
    }

    internal sealed class NavitaireSsrPassengerItem
    {
        public string PassengerType { get; init; } = string.Empty;
        public List<NavitaireSsrRequest> Ssrs { get; init; } = new();
    }

    internal sealed class NavitaireSsrRequest
    {
        public string SsrCode { get; init; } = string.Empty;
        public int Count { get; init; }
        public NavitaireSsrDesignator Designator { get; init; } = new();
    }

    internal sealed class NavitaireSsrDesignator
    {
        public string Destination { get; init; } = string.Empty;
        public string Origin { get; init; } = string.Empty;
        public string DepartureDate { get; init; } = string.Empty;
    }

    internal sealed class NavitaireQuoteKey
    {
        public string JourneyKey { get; init; } = string.Empty;
        public string FareAvailabilityKey { get; init; } = string.Empty;
        public string StandbyPriorityCode { get; init; } = string.Empty;
        public string InventoryControl { get; init; } = "HoldSpace";
    }

    // Answer: the quoted journeys (segment fares, as in availability) and the breakdown's totals.

    internal sealed class NavitaireQuoteData
    {
        /// <summary>The journeys quoted; each segment carries its fare in <see cref="NavitaireSegment.Fares"/>.</summary>
        public List<NavitaireJourney>? Journeys { get; init; }

        public NavitaireQuoteBreakdown? Breakdown { get; init; }
    }

    internal sealed class NavitaireQuoteBreakdown
    {
        /// <summary>Everything quoted: all passengers' fares and taxes plus the infants (sample: 8892 + 1876 + 2856 + 144 = 13768).</summary>
        public decimal? TotalAmount { get; init; }

        /// <summary>Per passenger key; an adult travelling with an infant has <c>infant</c> filled.</summary>
        public Dictionary<string, NavitaireQuotePassengerTotals?>? Passengers { get; init; }
    }

    internal sealed class NavitaireQuotePassengerTotals
    {
        public NavitaireQuoteAmount? Infant { get; init; }
    }

    internal sealed class NavitaireQuoteAmount
    {
        /// <summary>The fee without taxes (INFT 1142 in the retail sample).</summary>
        public decimal Total { get; init; }

        /// <summary>Taxes on the fee (CGST + SGST 58 in the retail sample).</summary>
        public decimal Taxes { get; init; }
    }
}
