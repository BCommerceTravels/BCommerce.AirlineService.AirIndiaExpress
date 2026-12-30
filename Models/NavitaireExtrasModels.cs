namespace BCommerce.AirlineService.AirIndiaExpress.Models
{
    // Extras (design doc §8): trip/sell puts the journeys in the session's booking in state, then SSR availability and the
    // seat map are read for it. Shapes as AIX sends them (samples 1.1.3, 1.1.6, 1.1.8, 1.5.7, 1.5.9).

    /// <summary>
    /// Body of POST api/nsk/v4/trip/sell: adults and children only. Infants are never sold here (no <c>infantCount</c>):
    /// it makes dotREZ price an INF passenger type, which the AIX agent is not allowed (nsk-server:AuthorizationPaxPriceTypeNotAllowed,
    /// 2026-12-29). As in every AIX infant sample, an infant is priced by the INFT quote and attached at booking
    /// (POST booking/passengers/{adultKey}/infant).
    /// </summary>
    internal sealed class NavitaireTripSellRequest
    {
        public bool PreventOverlap { get; init; } = true;
        public List<NavitaireTripSellKey> Keys { get; init; } = new();
        public bool SuppressPassengerAgeValidation { get; init; } = true;
        public NavitairePassengerTypes Passengers { get; init; } = new();
        public string CurrencyCode { get; init; } = string.Empty;
        public string? PromotionCode { get; init; }
    }

    internal sealed class NavitaireTripSellKey
    {
        public string JourneyKey { get; init; } = string.Empty;
        public string FareAvailabilityKey { get; init; } = string.Empty;
        public string InventoryControl { get; init; } = "HoldSpace";
    }

    /// <summary>The booking in state (trip/sell answers it, GET booking reads it): passengers, and after a commit its locator.</summary>
    internal sealed class NavitaireBookingData
    {
        /// <summary>The PNR; null until the booking is committed.</summary>
        public string? RecordLocator { get; init; }

        public NavitaireBookingInfo? Info { get; init; }

        public NavitaireBookingBreakdown? Breakdown { get; init; }

        /// <summary>Per passenger key ("MCFBRFQ-"), with its type code (ADT, CHD).</summary>
        public Dictionary<string, NavitaireBookingPassenger?>? Passengers { get; init; }

        /// <summary>The sold journeys: only their segments' international flag is read.</summary>
        public List<NavitaireSoldJourney?>? Journeys { get; init; }
    }

    internal sealed class NavitaireSoldJourney
    {
        public List<NavitaireSoldSegment?>? Segments { get; init; }
    }

    internal sealed class NavitaireSoldSegment
    {
        /// <summary>AIX's own flag: true when the segment crosses a border (passports required, business spec 3.3).</summary>
        public bool International { get; init; }
    }

    internal sealed class NavitaireBookingInfo
    {
        /// <summary>dotREZ booking status: 2 confirmed (1 hold).</summary>
        public int Status { get; init; }

        /// <summary>0 under-paid, 1 paid in full.</summary>
        public int PaidStatus { get; init; }
    }

    internal sealed class NavitaireBookingBreakdown
    {
        /// <summary>What is still to pay; 0 once paid in full.</summary>
        public decimal? BalanceDue { get; init; }

        public decimal? TotalAmount { get; init; }
    }

    internal sealed class NavitaireBookingPassenger
    {
        public string? PassengerKey { get; init; }
        public string? PassengerTypeCode { get; init; }
    }

    /// <summary>Body of POST api/nsk/v2/booking/ssrs/availability: one trip per flight of the booking in state.</summary>
    internal sealed class NavitaireSsrAvailabilityRequest
    {
        public List<NavitaireSsrMarketDesignator> Trips { get; init; } = new();
        public List<string> PassengerKeys { get; init; } = new();
        public string CurrencyCode { get; init; } = string.Empty;
    }

    internal sealed class NavitaireSsrAvailabilityData
    {
        /// <summary>SSRs priced per journey (baggage: ssrType 3).</summary>
        public List<NavitaireJourneySsrs?>? JourneySsrs { get; init; }

        /// <summary>SSRs per segment (special requests: ssrType 0).</summary>
        public List<NavitaireSegmentSsrs?>? SegmentSsrs { get; init; }

        /// <summary>SSRs priced per leg (meals).</summary>
        public List<NavitaireLegSsrs?>? LegSsrs { get; init; }
    }

    internal sealed class NavitaireJourneySsrs
    {
        public string? JourneyKey { get; init; }
        public List<NavitaireSsrOffer?>? Ssrs { get; init; }
    }

    internal sealed class NavitaireSegmentSsrs
    {
        public string? SegmentKey { get; init; }

        /// <summary>The segment's flight (identifier) and stations, as a leg's details.</summary>
        public NavitaireLegDetails? SegmentDetails { get; init; }

        public List<NavitaireSsrOffer?>? Ssrs { get; init; }
    }

    internal sealed class NavitaireLegSsrs
    {
        public string? LegKey { get; init; }
        public NavitaireLegDetails? LegDetails { get; init; }
        public List<NavitaireSsrOffer?>? Ssrs { get; init; }
    }

    internal sealed class NavitaireLegDetails
    {
        public NavitaireFlightIdentifier? Identifier { get; init; }
        public string? Origin { get; init; }
        public string? Destination { get; init; }
    }

    internal sealed class NavitaireSsrOffer
    {
        public string? SsrCode { get; init; }

        /// <summary>Per passenger key: that passenger's price (with GST) and SSR key.</summary>
        public Dictionary<string, NavitaireSsrPassengerPrice?>? PassengersAvailability { get; init; }

        /// <summary>dotREZ SsrType: 0 standard (special requests), 2 meal, 3 baggage.</summary>
        public int SsrType { get; init; }

        public string? Name { get; init; }

        /// <summary>Units left; null when the SSR has no inventory.</summary>
        public int? Available { get; init; }
    }

    internal sealed class NavitaireSsrPassengerPrice
    {
        /// <summary>The key the SSR is sold with for this passenger, in this session only.</summary>
        public string? SsrKey { get; init; }

        public string? PassengerKey { get; init; }
        public decimal? Price { get; init; }
    }

    /// <summary>One segment of GET api/nsk/v3/booking/seatmaps/journey/{journeyKey}.</summary>
    internal sealed class NavitaireSeatMapEntry
    {
        public NavitaireSeatMap? SeatMap { get; init; }

        /// <summary>Per passenger key: the seat fee of each fee group.</summary>
        public Dictionary<string, NavitaireSeatPassengerFees?>? Fees { get; init; }
    }

    internal sealed class NavitaireSeatMap
    {
        /// <summary>The aircraft, e.g. "Airbus 320@180 (Y180)-I5".</summary>
        public string? Name { get; init; }
        public string? ArrivalStation { get; init; }
        public string? DepartureStation { get; init; }
        public int? AvailableUnits { get; init; }
        public Dictionary<string, NavitaireDeck?>? Decks { get; init; }
    }

    internal sealed class NavitaireDeck
    {
        public int Number { get; init; }
        public Dictionary<string, NavitaireCompartment?>? Compartments { get; init; }
    }

    internal sealed class NavitaireCompartment
    {
        public string? Designator { get; init; }
        public List<NavitaireSeatUnit?>? Units { get; init; }
    }

    internal sealed class NavitaireSeatUnit
    {
        /// <summary>The key the seat is assigned with, in this session only.</summary>
        public string? UnitKey { get; init; }

        public bool Assignable { get; init; }

        /// <summary>5 open; anything else (13 restricted, 0 unknown, taken) cannot be sold.</summary>
        public int Availability { get; init; }

        /// <summary>"12A".</summary>
        public string? Designator { get; init; }

        /// <summary>1 = seat; other units are lavatories, galleys and the like.</summary>
        public int Type { get; init; }

        /// <summary>The fee group the seat is priced by.</summary>
        public int Group { get; init; }

        public List<NavitaireUnitProperty?>? Properties { get; init; }
    }

    internal sealed class NavitaireUnitProperty
    {
        public string? Code { get; init; }
        public string? Value { get; init; }
    }

    internal sealed class NavitaireSeatPassengerFees
    {
        /// <summary>Per fee group number ("21").</summary>
        public Dictionary<string, NavitaireSeatFeeGroup?>? Groups { get; init; }
    }

    internal sealed class NavitaireSeatFeeGroup
    {
        public List<NavitaireSeatFee?>? Fees { get; init; }
    }

    internal sealed class NavitaireSeatFee
    {
        public string? Code { get; init; }
        public List<NavitaireServiceCharge?>? ServiceCharges { get; init; }
    }
}
