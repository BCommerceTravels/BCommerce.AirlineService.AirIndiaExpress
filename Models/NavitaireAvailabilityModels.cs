namespace BCommerce.AirlineService.AirIndiaExpress.Models
{
    // Body of POST api/nsk/v4/availability/search/simple (AIX samples 1.2.2 / 1.5.2).

    internal sealed class NavitaireAvailabilityRequest
    {
        public string Origin { get; init; } = string.Empty;
        public string Destination { get; init; } = string.Empty;

        /// <summary>yyyy-MM-dd.</summary>
        public string BeginDate { get; init; } = string.Empty;

        /// <summary>yyyy-MM-dd of the return; null for one-way (then not sent).</summary>
        public string? EndDate { get; init; }

        public NavitairePassengerTypes Passengers { get; init; } = new();
        public NavitaireAvailabilityCodes Codes { get; init; } = new();
        public NavitaireAvailabilityFilters Filters { get; init; } = new();
        public string TaxesAndFees { get; init; } = "Taxes";
        public int NumberOfFaresPerJourney { get; init; } = 10;
    }

    internal sealed class NavitairePassengerTypes
    {
        public List<NavitairePassengerCount> Types { get; init; } = new();
    }

    internal sealed class NavitairePassengerCount
    {
        public string Type { get; init; } = string.Empty;
        public int Count { get; init; }
    }

    internal sealed class NavitaireAvailabilityCodes
    {
        public string CurrencyCode { get; init; } = string.Empty;
        public string? PromotionCode { get; init; }
    }

    internal sealed class NavitaireAvailabilityFilters
    {
        public List<string> FareTypes { get; init; } = new();
        public List<string> ProductClasses { get; init; } = new();
        public string CompressionType { get; init; } = "CompressByProductClass";
        public string Loyalty { get; init; } = "MonetaryOnly";
        public string Type { get; init; } = "All";
        public int MaxConnections { get; init; } = 2;
    }

    // Answer: data of the envelope.

    internal sealed class NavitaireAvailabilityData
    {
        public List<NavitaireAvailabilityResult>? Results { get; init; }
        public Dictionary<string, NavitaireFareAvailability>? FaresAvailable { get; init; }
        public string? CurrencyCode { get; init; }
    }

    internal sealed class NavitaireAvailabilityResult
    {
        public List<NavitaireTrip>? Trips { get; init; }
    }

    /// <summary>One direction of travel (0 outbound, 1 return).</summary>
    internal sealed class NavitaireTrip
    {
        public Dictionary<string, List<NavitaireJourney>?>? JourneysAvailableByMarket { get; init; }
    }

    internal sealed class NavitaireJourney
    {
        public int Stops { get; init; }
        public NavitaireDesignator? Designator { get; init; }
        public string? JourneyKey { get; init; }
        public List<NavitaireSegment>? Segments { get; init; }

        /// <summary>Alternative fares for this journey (one per product class with CompressByProductClass).</summary>
        public List<NavitaireJourneyFare>? Fares { get; init; }
    }

    internal sealed class NavitaireDesignator
    {
        public string? Origin { get; init; }
        public string? Destination { get; init; }

        /// <summary>Local time at the origin.</summary>
        public DateTime? Departure { get; init; }

        /// <summary>Local time at the destination.</summary>
        public DateTime? Arrival { get; init; }
    }

    internal sealed class NavitaireSegment
    {
        public NavitaireDesignator? Designator { get; init; }
        public NavitaireFlightIdentifier? Identifier { get; init; }
        public string? SegmentKey { get; init; }
        public bool International { get; init; }
        public List<NavitaireLeg>? Legs { get; init; }

        /// <summary>Only in a quote answer: the fare sold on this segment (availability sends fares in faresAvailable).</summary>
        public List<NavitaireFare>? Fares { get; init; }
    }

    internal sealed class NavitaireFlightIdentifier
    {
        /// <summary>The flight number without the carrier, e.g. "775".</summary>
        public string? Identifier { get; init; }
        public string? CarrierCode { get; init; }
    }

    internal sealed class NavitaireLeg
    {
        public NavitaireDesignator? Designator { get; init; }
        public NavitaireLegInfo? LegInfo { get; init; }
    }

    internal sealed class NavitaireLegInfo
    {
        public DateTimeOffset? DepartureTimeUtc { get; init; }
        public DateTimeOffset? ArrivalTimeUtc { get; init; }
        public string? DepartureTerminal { get; init; }
        public string? ArrivalTerminal { get; init; }
        public string? EquipmentType { get; init; }
        public string? OperatingCarrier { get; init; }
    }

    internal sealed class NavitaireJourneyFare
    {
        public string? FareAvailabilityKey { get; init; }
        public List<NavitaireFareAvailabilityDetail>? Details { get; init; }
    }

    internal sealed class NavitaireFareAvailabilityDetail
    {
        public int? AvailableCount { get; init; }
    }

    /// <summary>data.faresAvailable[fareAvailabilityKey].</summary>
    internal sealed class NavitaireFareAvailability
    {
        /// <summary>True: <see cref="Fares"/> holds one fare per segment and the price is their sum.</summary>
        public bool IsSumOfSector { get; init; }
        public List<NavitaireFare>? Fares { get; init; }
    }

    internal sealed class NavitaireFare
    {
        public string? ProductClass { get; init; }
        public string? ClassOfService { get; init; }
        public string? FareBasisCode { get; init; }
        public List<NavitairePassengerFare>? PassengerFares { get; init; }
    }

    internal sealed class NavitairePassengerFare
    {
        public string? PassengerType { get; init; }

        /// <summary>Per passenger, taxes included when the search asked for "Taxes".</summary>
        public decimal FareAmount { get; init; }

        /// <summary>How many passengers of this type the amounts apply to.</summary>
        public int Multiplier { get; init; }

        public List<NavitaireServiceCharge>? ServiceCharges { get; init; }
    }

    internal sealed class NavitaireServiceCharge
    {
        public decimal Amount { get; init; }
        public string? Code { get; init; }

        /// <summary>Navitaire ChargeType: 0 FarePrice, 1 Discount, 2 IncludedTravelFee, 3 IncludedTax, 4 TravelFee, 5 Tax, 6 ServiceCharge, 7 PromotionDiscount.</summary>
        public int Type { get; init; }

        public string? CurrencyCode { get; init; }
    }
}
