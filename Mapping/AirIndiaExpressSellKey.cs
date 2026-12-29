using System.Text.Json;
using System.Text.Json.Serialization;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>
    /// What <c>SearchResult.JourneySellKey</c> carries for AIX: the dotREZ journey and fare keys of each journey, in trip
    /// order. Trip/sell (extras, booking) sends exactly these. JSON, because dotREZ keys use '-', '_' and '~'. A repriced key
    /// also carries the confirmed total (<see cref="Total"/>), which the booking pays against.
    /// </summary>
    internal sealed class AirIndiaExpressSellKey
    {
        private const int CurrentVersion = 1;

        [JsonPropertyName("v")]
        public int Version { get; init; } = CurrentVersion;

        [JsonPropertyName("j")]
        public List<AirIndiaExpressJourneySellKey> Journeys { get; init; } = new();

        /// <summary>
        /// The supplier total RePrice confirmed (all passengers and infants), carried to Booking in
        /// <c>SearchResult.TransactionIdentifier</c>; null on a search key (design doc §9).
        /// </summary>
        [JsonPropertyName("t")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? Total { get; init; }

        /// <summary>The currency of <see cref="Total"/>.</summary>
        [JsonPropertyName("c")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Currency { get; init; }

        /// <summary>
        /// AIX's price (with GST) of every extra BookSSR sold into the booking in progress; Pay Now pays <see cref="Total"/>
        /// plus this. Null until BookSSR has run (design doc §9 "BookSSR and Pay Now").
        /// </summary>
        [JsonPropertyName("x")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? Extras { get; init; }

        internal string Format() => JsonSerializer.Serialize(this);

        /// <summary>This key with the extras BookSSR sold.</summary>
        internal AirIndiaExpressSellKey WithExtras(decimal extras) =>
            new() { Version = Version, Journeys = Journeys, Total = Total, Currency = Currency, Extras = extras };

        /// <summary>False for anything that is not a version-1 key with at least one complete journey.</summary>
        internal static bool TryParse(string? value, out AirIndiaExpressSellKey key)
        {
            key = new AirIndiaExpressSellKey();
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<AirIndiaExpressSellKey>(value);
                if (parsed is not { Version: CurrentVersion, Journeys.Count: > 0 }
                    || parsed.Journeys.Any(j => string.IsNullOrWhiteSpace(j?.JourneyKey) || string.IsNullOrWhiteSpace(j.FareAvailabilityKey)))
                {
                    return false;
                }

                key = parsed;
                return true;
            }
            catch (JsonException)
            {
                // Not an AIX key (another supplier's, or damaged): the caller treats it as "search again".
                return false;
            }
        }
    }

    internal sealed class AirIndiaExpressJourneySellKey
    {
        [JsonPropertyName("jk")]
        public string JourneyKey { get; init; } = string.Empty;

        [JsonPropertyName("fk")]
        public string FareAvailabilityKey { get; init; } = string.Empty;

        /// <summary>
        /// The journey's dotREZ product class (EC, EP, SM …), which names its fare rules (design doc §7). Null in keys cached
        /// before it was added.
        /// </summary>
        [JsonPropertyName("pc")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ProductClass { get; init; }

        /// <summary>The bundle a FareOffers tier adds on this journey (design doc §12); null for the plain fare.</summary>
        [JsonPropertyName("b")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? BundleCode { get; init; }

        /// <summary>The bundle's price for one passenger, by type code (ADT, CHD), as AIX offered it.</summary>
        [JsonPropertyName("bp")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, decimal>? BundlePrices { get; init; }

        [JsonIgnore]
        internal bool HasBundle => !string.IsNullOrWhiteSpace(BundleCode);
    }
}
