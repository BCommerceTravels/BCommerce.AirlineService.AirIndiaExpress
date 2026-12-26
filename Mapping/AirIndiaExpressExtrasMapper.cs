using System.Globalization;
using System.Text.RegularExpressions;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using BCommerce.Shared.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>What the extras are read against: the cached result, its sell key, the sold passenger keys and the currency.</summary>
    internal sealed record ExtrasContext(SearchResult Cached, AirIndiaExpressSellKey Key, IReadOnlyList<string> PassengerKeys, string Currency);

    /// <summary>Rows built from an SSR availability answer, and what was left out (for the log).</summary>
    internal sealed record ExtrasRows<T>(List<T> Rows, List<string> LeftOut);

    /// <summary>
    /// Excess baggage and meals from <c>booking/ssrs/availability</c> (design doc §8), in the CoreFares / Amadeus row
    /// convention the Airline API and UI already read: baggage per journey on its first segment, meals per segment
    /// (<c>SegmentId</c> = the segment's <c>FareInfoKey</c>). Amounts are AIX's totals with GST, in the supplier currency.
    /// </summary>
    internal static class AirIndiaExpressExtrasMapper
    {
        /// <summary>"Initial booking" excess check-in baggage (PBAB 5 kg … PBAF 25 kg); PBL* (after booking) and PBC* (cabin) are not offered.</summary>
        internal const string BaggageCodePrefix = "PBA";

        /// <summary>dotREZ ssrType of a meal or drink.</summary>
        internal const int MealSsrType = 2;

        /// <summary>The platform's ancillary type of a check-in bag (as CoreFares).</summary>
        internal const long BaggageAncillaryType = 1;

        private static readonly Regex WeightPattern = new(@"(\d+)\s*kg", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

        /// <summary>One row per baggage code per journey, priced the same for every sold passenger.</summary>
        internal static ExtrasRows<BaggageResponse> Baggage(NavitaireSsrAvailabilityData? data, ExtrasContext context)
        {
            var rows = new List<BaggageResponse>();
            var leftOut = new List<string>();
            for (int index = 0; index < context.Key.Journeys.Count && index < context.Cached.Flights.Length; index++)
            {
                var flights = context.Cached.Flights[index]?.Where(f => f != null).ToList();
                string journeyKey = context.Key.Journeys[index].JourneyKey;
                var offers = data?.JourneySsrs?.FirstOrDefault(j => string.Equals(j?.JourneyKey, journeyKey, StringComparison.Ordinal))?.Ssrs;
                if (flights is not { Count: > 0 } || !TryFareInfoKey(flights[0], out int segmentId) || offers == null)
                {
                    leftOut.Add($"journey {index}: no baggage offer for it");
                    continue;
                }

                foreach (var offer in OffersOf(offers, IsBaggage))
                {
                    var price = UniformPrice(offer, context.PassengerKeys, out var reason);
                    if (price is not > 0)
                    {
                        leftOut.Add($"{offer.SsrCode} journey {index}: {(price == null ? reason : "no price")}");
                        continue;
                    }

                    rows.Add(BaggageRow(offer, price.Value, segmentId, flights[0], flights[^1], context.Currency));
                }
            }

            return new ExtrasRows<BaggageResponse>(rows, leftOut);
        }

        /// <summary>One row per meal per segment, priced the same for every sold passenger (a free meal stays, at 0).</summary>
        internal static ExtrasRows<MealResponse> Meals(NavitaireSsrAvailabilityData? data, ExtrasContext context)
        {
            var rows = new List<MealResponse>();
            var leftOut = new List<string>();
            var flights = context.Cached.Flights.SelectMany(group => group).Where(f => f != null).ToList();
            foreach (var leg in data?.LegSsrs?.Where(l => l != null) ?? Enumerable.Empty<NavitaireLegSsrs?>())
            {
                var flight = flights.FirstOrDefault(f => SameFlight(f, leg!.LegDetails));
                if (flight == null || !TryFareInfoKey(flight, out int segmentId))
                {
                    leftOut.Add($"leg {leg!.LegDetails?.Origin}-{leg.LegDetails?.Destination}: matches no flight of the result");
                    continue;
                }

                foreach (var offer in OffersOf(leg!.Ssrs, o => o.SsrType == MealSsrType))
                {
                    if (rows.Any(r => r.SegmentId == segmentId && r.MealCode == offer.SsrCode))
                    {
                        continue;
                    }

                    var price = UniformPrice(offer, context.PassengerKeys, out var reason);
                    if (price is not >= 0)
                    {
                        leftOut.Add($"{offer.SsrCode} segment {segmentId}: {(price == null ? reason : "negative price")}");
                        continue;
                    }

                    rows.Add(new MealResponse
                    {
                        MealCode = offer.SsrCode!,
                        MealDescription = Description(offer),
                        MealCharge = price.Value,
                        CurrencyCode = context.Currency,
                        SegmentId = segmentId
                    });
                }
            }

            return new ExtrasRows<MealResponse>(rows, leftOut);
        }

        /// <summary>
        /// The price every passenger pays, or null (with the reason) when one has no price, or they differ: the UI shows one
        /// list per journey or segment for all passengers, so a row must be right for each of them.
        /// </summary>
        internal static decimal? UniformPrice(NavitaireSsrOffer offer, IReadOnlyList<string> passengerKeys, out string reason)
        {
            if (offer.Available == 0)
            {
                reason = "sold out";
                return null;
            }

            var prices = passengerKeys
                .Select(key => offer.PassengersAvailability != null && offer.PassengersAvailability.TryGetValue(key, out var priced) ? priced?.Price : null)
                .ToList();
            if (prices.Count == 0 || prices.Any(p => p == null))
            {
                reason = "not on sale for every passenger";
                return null;
            }

            if (prices.Distinct().Count() > 1)
            {
                reason = "priced differently per passenger";
                return null;
            }

            reason = string.Empty;
            return prices[0];
        }

        /// <summary>"+ 5 kg Check-in Baggage" / "Checked baggage 20kg" → "5 KG" / "20 KG"; empty when the name states no weight.</summary>
        internal static string Weight(string? name)
        {
            var match = WeightPattern.Match(name ?? string.Empty);
            return match.Success ? $"{match.Groups[1].Value} KG" : string.Empty;
        }

        private static BaggageResponse BaggageRow(NavitaireSsrOffer offer, decimal price, int segmentId, FlightInfo first, FlightInfo last, string currency) => new()
        {
            BaggageCode = offer.SsrCode!,
            AncillaryKey = offer.SsrCode!,
            BaggageDescription = Description(offer),
            BaggageWeight = Weight(offer.Name),
            BaggageCharge = price,
            CurrencyCode = currency,
            SegmentId = segmentId,
            Departure = first.Origin?.AirportCode ?? string.Empty,
            Arrival = last.Destination?.AirportCode ?? string.Empty,
            AncillaryType = BaggageAncillaryType,
            BagaggeDropdownKey = $"{offer.SsrCode}:{price.ToString(CultureInfo.InvariantCulture)}"
        };

        private static bool IsBaggage(NavitaireSsrOffer offer) => offer.SsrCode!.StartsWith(BaggageCodePrefix, StringComparison.Ordinal);

        /// <summary>The offers with a code that pass <paramref name="filter"/>, each code once.</summary>
        private static IEnumerable<NavitaireSsrOffer> OffersOf(List<NavitaireSsrOffer?>? offers, Func<NavitaireSsrOffer, bool> filter) =>
            (offers ?? new List<NavitaireSsrOffer?>())
                .Where(o => !string.IsNullOrWhiteSpace(o?.SsrCode))
                .Select(o => o!)
                .Where(filter)
                .GroupBy(o => o.SsrCode, StringComparer.Ordinal)
                .Select(group => group.First());

        private static string Description(NavitaireSsrOffer offer) => string.IsNullOrWhiteSpace(offer.Name) ? offer.SsrCode! : offer.Name.Trim();

        internal static bool SameFlight(FlightInfo flight, NavitaireLegDetails? leg) =>
            leg != null
            && string.Equals((flight.FlightNumber ?? string.Empty).Trim(), (leg.Identifier?.Identifier ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(flight.Origin?.AirportCode, AirIndiaExpressSearchRequestMapper.Code(leg.Origin), StringComparison.OrdinalIgnoreCase)
            && string.Equals(flight.Destination?.AirportCode, AirIndiaExpressSearchRequestMapper.Code(leg.Destination), StringComparison.OrdinalIgnoreCase);

        /// <summary>The numeric segment id search gave the flight (1..n across the result).</summary>
        internal static bool TryFareInfoKey(FlightInfo flight, out int segmentId) =>
            int.TryParse(flight.FareInfoKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out segmentId);
    }
}
