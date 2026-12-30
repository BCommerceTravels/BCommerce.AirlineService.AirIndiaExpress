using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>
    /// The booking in state that extras are read for (design doc §8): trip/sell of exactly the cached journeys and
    /// passengers, its passenger keys, and the SSR availability request for its flights.
    /// </summary>
    internal static class AirIndiaExpressTripSell
    {
        /// <summary>Every journey of the sell key, held, with the search's adults and children, currency and promo (no infants: see the request).</summary>
        internal static NavitaireTripSellRequest BuildRequest(AirIndiaExpressSellKey key, SearchRequest request, AirIndiaExpressSearchSettings settings) =>
            BuildRequest(key, AirIndiaExpressSearchRequestMapper.PassengerTypes(request), settings);

        /// <summary>The booking's sale: its own adults and children on the sell key's journeys; its infants are attached after.</summary>
        internal static NavitaireTripSellRequest BuildRequest(BookingPlan plan, AirIndiaExpressSearchSettings settings)
        {
            var types = new List<NavitairePassengerCount> { new() { Type = AirIndiaExpressSearchRequestMapper.AdultType, Count = plan.Adults } };
            if (plan.Children > 0)
            {
                types.Add(new NavitairePassengerCount { Type = AirIndiaExpressSearchRequestMapper.ChildType, Count = plan.Children });
            }

            return BuildRequest(plan.Key, types, settings);
        }

        private static NavitaireTripSellRequest BuildRequest(AirIndiaExpressSellKey key, List<NavitairePassengerCount> passengers, AirIndiaExpressSearchSettings settings) => new()
        {
            Keys = key.Journeys.Select(j => new NavitaireTripSellKey { JourneyKey = j.JourneyKey, FareAvailabilityKey = j.FareAvailabilityKey }).ToList(),
            Passengers = new NavitairePassengerTypes { Types = passengers },
            CurrencyCode = settings.Currency,
            PromotionCode = settings.PromoCode
        };

        /// <summary>
        /// The sold keys in the plan's passenger order: adults, then children, each type in key order (dotREZ numbers them
        /// "0!ADT", "1!ADT", "2!CHD" … in base64). Null when the sale does not hold exactly the plan's adults and children.
        /// </summary>
        internal static List<string>? SeatedKeys(NavitaireBookingData? booking, BookingPlan plan)
        {
            var passengers = booking?.Passengers?
                .Select(p => (Key: (p.Value?.PassengerKey ?? p.Key)?.Trim(), Type: p.Value?.PassengerTypeCode?.Trim().ToUpperInvariant()))
                .Where(p => !string.IsNullOrEmpty(p.Key))
                .ToList();
            if (passengers == null || passengers.Count != plan.Seated.Count)
            {
                return null;
            }

            var adults = KeysOf(passengers, AirIndiaExpressSearchRequestMapper.AdultType);
            var children = KeysOf(passengers, AirIndiaExpressSearchRequestMapper.ChildType);
            return adults.Count == plan.Adults && children.Count == plan.Children ? adults.Concat(children).ToList() : null;
        }

        /// <summary>Each sold passenger key's type code (ADT / CHD), as the sale states it.</summary>
        internal static IReadOnlyDictionary<string, string> PassengerTypes(NavitaireBookingData? booking) =>
            (booking?.Passengers ?? new Dictionary<string, NavitaireBookingPassenger?>())
                .Select(p => (Key: (p.Value?.PassengerKey ?? p.Key)?.Trim(), Type: p.Value?.PassengerTypeCode?.Trim().ToUpperInvariant()))
                .Where(p => !string.IsNullOrEmpty(p.Key) && !string.IsNullOrEmpty(p.Type))
                .GroupBy(p => p.Key!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Type!, StringComparer.Ordinal);

        /// <summary>True when AIX marks any sold segment international (passports are then required, business spec 3.3).</summary>
        internal static bool IsInternational(NavitaireBookingData? booking) =>
            booking?.Journeys?.Any(j => j?.Segments?.Any(s => s?.International == true) == true) == true;

        private static List<string> KeysOf(IEnumerable<(string? Key, string? Type)> passengers, string type) =>
            passengers.Where(p => p.Type == type).Select(p => p.Key!).OrderBy(k => k, StringComparer.Ordinal).ToList();

        /// <summary>
        /// The sold passengers' keys, in key order (dotREZ makes them deterministic). Null when the booking does not hold
        /// exactly <paramref name="seatedPassengers"/> adults and children: extras priced for other passengers are not shown.
        /// </summary>
        internal static List<string>? PassengerKeys(NavitaireBookingData? booking, int seatedPassengers)
        {
            var keys = booking?.Passengers?
                .Select(p => (p.Value?.PassengerKey ?? p.Key)?.Trim())
                .Where(k => !string.IsNullOrEmpty(k))
                .Select(k => k!)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();
            return keys != null && keys.Count == seatedPassengers ? keys : null;
        }

        /// <summary>One trip per flight of the cached result (flight number, carrier, origin, destination, local date).</summary>
        internal static NavitaireSsrAvailabilityRequest SsrAvailabilityRequest(SearchResult cached, IReadOnlyList<string> passengerKeys, string currency) =>
            SsrAvailabilityRequest(cached.Flights.SelectMany(group => group), passengerKeys, currency);

        internal static NavitaireSsrAvailabilityRequest SsrAvailabilityRequest(IEnumerable<FlightInfo?> flights, IReadOnlyList<string> passengerKeys, string currency) => new()
        {
            Trips = flights.Where(f => f != null).Select(f => f!).Select(f => new NavitaireSsrMarketDesignator
            {
                Identifier = new NavitaireFlightIdentifier
                {
                    Identifier = (f.FlightNumber ?? string.Empty).Trim(),
                    CarrierCode = AirIndiaExpressSearchRequestMapper.Code(f.Airline) is { Length: > 0 } carrier ? carrier : AirIndiaExpressConstants.CarrierCode
                },
                Origin = AirIndiaExpressSearchRequestMapper.Code(f.Origin?.AirportCode),
                Destination = AirIndiaExpressSearchRequestMapper.Code(f.Destination?.AirportCode),
                DepartureDate = AirIndiaExpressSearchRequestMapper.FormatDate(f.DepartureTime)
            }).ToList(),
            PassengerKeys = passengerKeys.ToList(),
            CurrencyCode = currency
        };
    }
}
