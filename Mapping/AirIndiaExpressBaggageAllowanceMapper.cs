using System.Globalization;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>One journey's free allowance as AIX confirmed it: check-in and cabin, already with their unit ("20 Kg").</summary>
    internal sealed record JourneyBaggage(string CheckIn, string? Cabin);

    /// <summary>
    /// Reads GET booking/baggageAllowances (design doc §6) into the repriced result: AIX's confirmed allowance replaces the
    /// configured estimate search used (<c>BaggageByProductClass</c>). The adult's rows are used: the platform shows one
    /// allowance per segment, and an adult is always sold.
    /// </summary>
    internal static class AirIndiaExpressBaggageAllowanceMapper
    {
        internal const string CheckInTypeCode = "STND";
        internal const string CabinTypeCode = "CBAG";

        /// <summary>dotREZ WeightType: 2 = kilograms (1 = pounds is not offered by AIX and is not shown).</summary>
        private const int Kilograms = 2;
        private const string KilogramSuffix = " Kg";

        /// <summary>The API reads an LCC's BaggageIncludedInFare as journeys split by "|" and segments by ",".</summary>
        internal const string JourneySeparator = "|";
        internal const string SegmentSeparator = ",";

        /// <summary>The first sold adult's key (dotREZ orders keys "0!ADT", "1!ADT" …); null when the sale holds no adult.</summary>
        internal static string? AdultKey(NavitaireBookingData? booking) =>
            booking?.Passengers?
                .Where(p => string.Equals(p.Value?.PassengerTypeCode?.Trim(), AirIndiaExpressSearchRequestMapper.AdultType, StringComparison.OrdinalIgnoreCase))
                .Select(p => (p.Value?.PassengerKey ?? p.Key)?.Trim())
                .Where(k => !string.IsNullOrEmpty(k))
                .OrderBy(k => k, StringComparer.Ordinal)
                .FirstOrDefault();

        /// <summary>
        /// The allowance of each journey of <paramref name="key"/>, in trip order. Null, with the reason, when any journey has
        /// no check-in row in kilograms for the passenger: then nothing is changed (no mix of confirmed and estimated values).
        /// </summary>
        internal static List<JourneyBaggage>? ForJourneys(IReadOnlyDictionary<string, List<NavitaireBaggageAllowance?>?>? data, string passengerKey,
            AirIndiaExpressSellKey key, out string reason)
        {
            if (data == null || !data.TryGetValue(passengerKey, out var rows) || rows == null)
            {
                reason = "no allowance rows for the passenger";
                return null;
            }

            var journeys = new List<JourneyBaggage>();
            foreach (var journey in key.Journeys)
            {
                var ofJourney = rows.Where(r => r != null && string.Equals(r.JourneyKey, journey.JourneyKey, StringComparison.Ordinal)).Select(r => r!).ToList();
                string? checkIn = Weight(ofJourney, CheckInTypeCode);
                if (checkIn == null)
                {
                    reason = $"journey {journeys.Count}: no check-in allowance in kilograms";
                    return null;
                }

                journeys.Add(new JourneyBaggage(checkIn, Weight(ofJourney, CabinTypeCode)));
            }

            reason = string.Empty;
            return journeys;
        }

        /// <summary>"20 Kg" from the row of this type code; null when there is none, it is not in kilograms, or it is negative.</summary>
        private static string? Weight(IEnumerable<NavitaireBaggageAllowance> rows, string typeCode)
        {
            var row = rows.FirstOrDefault(r => r.TypeCodes?.Any(c => string.Equals(c?.Trim(), typeCode, StringComparison.OrdinalIgnoreCase)) == true);
            return row is { WeightType: Kilograms, TotalWeight: >= 0 } ? row.TotalWeight.Value.ToString("0.##", CultureInfo.InvariantCulture) + KilogramSuffix : null;
        }

        /// <summary>
        /// Writes the allowances on the result: <c>BaggageIncludedInFare</c> (journeys by "|", each segment of a journey by
        /// ","), and each segment's <c>DefaultBaggage</c> and, when AIX sent it, <c>CarryOnBaggage</c>.
        /// </summary>
        internal static void Apply(SearchResult result, IReadOnlyList<JourneyBaggage> baggage)
        {
            var journeys = new List<string>();
            for (int group = 0; group < baggage.Count && group < result.Flights.Length; group++)
            {
                var segments = result.Flights[group]?.Where(f => f != null).ToList() ?? new List<FlightInfo>();
                foreach (var segment in segments)
                {
                    segment.DefaultBaggage = baggage[group].CheckIn;
                    if (baggage[group].Cabin != null)
                    {
                        segment.CarryOnBaggage = baggage[group].Cabin;
                    }
                }

                journeys.Add(string.Join(SegmentSeparator, Enumerable.Repeat(baggage[group].CheckIn, Math.Max(1, segments.Count))));
            }

            result.BaggageIncludedInFare = string.Join(JourneySeparator, journeys);
        }
    }
}
