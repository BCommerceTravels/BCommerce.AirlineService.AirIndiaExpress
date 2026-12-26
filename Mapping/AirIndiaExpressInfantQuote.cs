using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>The first flight of a quoted journey: where its INFT items go.</summary>
    internal sealed record QuoteFlight(string? FlightNumber, string? CarrierCode, string? Origin, string? Destination, DateTime Departure);

    /// <summary>One journey to quote: its dotREZ keys and first flight.</summary>
    internal sealed record QuoteJourney(string JourneyKey, string FareAvailabilityKey, QuoteFlight FirstFlight);

    /// <summary>
    /// Infants at search (design doc §5): dotREZ availability has no infant price, so each direction is quoted once with
    /// the INFT SSR per infant, and that price is added to every result of the direction (AIX prices INFT per journey).
    /// </summary>
    internal static class AirIndiaExpressInfantQuote
    {
        internal const string InfantSsrCode = "INFT";

        /// <summary>The journey a direction is quoted on: a direct one when the direction has one, else the first.</summary>
        internal static PricedJourney Representative(IReadOnlyList<PricedJourney> journeys) =>
            journeys.FirstOrDefault(j => j.Segments.Count == 1) ?? journeys[0];

        /// <summary>The quote request for <paramref name="journey"/>, with one INFT per infant on its first flight.</summary>
        internal static NavitaireQuoteRequest BuildRequest(PricedJourney journey, int infants, IReadOnlyList<NavitairePassengerCount> passengers, AirIndiaExpressSearchSettings settings)
        {
            var segment = journey.Segments[0];
            var firstFlight = new QuoteFlight(segment.Identifier?.Identifier, segment.Identifier?.CarrierCode, segment.Designator?.Origin,
                segment.Designator?.Destination, segment.Designator?.Departure ?? default);
            return BuildRequest(new QuoteJourney(journey.JourneyKey, journey.FareAvailabilityKey, firstFlight), infants, passengers, settings);
        }

        /// <summary>
        /// A quote of one journey (search: the infant price; reprice: the whole fare). Infants travel on an adult's lap
        /// and are quoted with one INFT on the journey's first flight (sample 1.5.4: the fee covers a connection too).
        /// </summary>
        internal static NavitaireQuoteRequest BuildRequest(QuoteJourney journey, int infants, IReadOnlyList<NavitairePassengerCount> passengers, AirIndiaExpressSearchSettings settings) => new()
        {
            Keys = new List<NavitaireQuoteKey> { new() { JourneyKey = journey.JourneyKey, FareAvailabilityKey = journey.FareAvailabilityKey } },
            Passengers = new NavitairePassengerTypes { Types = passengers.ToList() },
            CurrencyCode = settings.Currency,
            PromotionCode = settings.PromoCode,
            Ssrs = infants > 0 ? new List<NavitaireSsrMarket> { InfantMarket(journey.FirstFlight, infants) } : null
        };

        private static NavitaireSsrMarket InfantMarket(QuoteFlight flight, int infants)
        {
            string origin = AirIndiaExpressSearchRequestMapper.Code(flight.Origin);
            string destination = AirIndiaExpressSearchRequestMapper.Code(flight.Destination);
            string date = AirIndiaExpressSearchRequestMapper.FormatDate(flight.Departure);

            return new NavitaireSsrMarket
            {
                Market = new NavitaireSsrMarketDesignator
                {
                    Identifier = new NavitaireFlightIdentifier { Identifier = flight.FlightNumber, CarrierCode = flight.CarrierCode },
                    Origin = origin,
                    Destination = destination,
                    DepartureDate = date
                },
                Items = Enumerable.Range(0, infants).Select(_ => new NavitaireSsrPassengerItem
                {
                    // An infant travels on an adult's lap.
                    PassengerType = AirIndiaExpressSearchRequestMapper.AdultType,
                    Ssrs = new List<NavitaireSsrRequest>
                    {
                        new()
                        {
                            SsrCode = InfantSsrCode,
                            Count = 1,
                            Designator = new NavitaireSsrDesignator { Origin = origin, Destination = destination, DepartureDate = date }
                        }
                    }
                }).ToList()
            };
        }

        /// <summary>
        /// The infants' price from the quote: fee and taxes of every passenger with an infant. Null when the quote does not
        /// price exactly <paramref name="infants"/> infants, or prices one at nothing.
        /// </summary>
        internal static PricedPassengers? Read(NavitaireQuoteData? quote, int infants)
        {
            var priced = quote?.Breakdown?.Passengers?.Values
                .Select(p => p?.Infant)
                .Where(i => i != null)
                .ToList();
            if (priced == null || priced.Count != infants || priced.Any(i => i!.Total <= 0))
            {
                return null;
            }

            return new PricedPassengers(PassengerType.Infant, infants, priced.Sum(i => i!.Total), priced.Sum(i => i!.Taxes));
        }
    }
}
