using System.Text;
using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using BCommerce.Shared.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>
    /// A bundle on sale on one journey: its code, the label shown for it (the code: owner decision 2026-12-29), contents text and
    /// price per passenger by type code.
    /// </summary>
    internal sealed record BundleOffer(string Code, string Name, string? Contents, IReadOnlyDictionary<string, decimal> Prices)
    {
        /// <summary>The standard inclusions line of the bundle (<see cref="FlightInclusionsLine"/>): its label and the SSRs it includes.</summary>
        internal string? Inclusions { get; init; }
    }

    /// <summary>
    /// FareOffers for AIX (design doc §12): reads bundle availability into offers, builds one priced tier per bundle choice
    /// from the searched result (as OneAPI bundles), and adds a key's bundle prices to a result (tiers and their reprice).
    /// </summary>
    internal static class AirIndiaExpressBundleMapper
    {
        private const string FareTypeSeparator = "-";

        private const string ContentsHeading = " includes:";
        private const string ContentsBullet = "• ";
        private const string InclusionsItemSeparator = "; ";

        /// <summary>The body of one journey's bundle availability: every bundle valid for the sold passengers.</summary>
        internal static NavitaireBundleAvailabilityRequest AvailabilityRequest(string journeyKey, IReadOnlyList<string> passengerKeys, string currency) => new()
        {
            CurrencyCode = currency,
            JourneyKey = journeyKey,
            ResidentCountry = AirIndiaExpressConstants.BundleResidentCountry,
            PassengerKeys = passengerKeys.ToList()
        };

        /// <summary>
        /// The bundles AIX offers on <paramref name="journeyKey"/> with a price above zero for every searched seated type.
        /// Anything else (no price, a missing or zero price row, no code) is added to <paramref name="leftOut"/>.
        /// </summary>
        internal static List<BundleOffer> Offers(IReadOnlyList<NavitaireBundleOffer?>? data, string journeyKey, PricingContext pricing,
            List<string> leftOut)
        {
            var offers = new List<BundleOffer>();
            foreach (var bundle in (data ?? Array.Empty<NavitaireBundleOffer?>()).Where(b => b != null))
            {
                var offer = Offer(bundle!, journeyKey, pricing, out var reason);
                if (offer == null)
                {
                    leftOut.Add($"{bundle!.BundleCode ?? "(no code)"}: {reason}");
                }
                else if (offers.Any(o => string.Equals(o.Code, offer.Code, StringComparison.OrdinalIgnoreCase)))
                {
                    leftOut.Add($"{offer.Code}: offered twice");
                }
                else
                {
                    offers.Add(offer);
                }
            }

            return offers;
        }

        private static BundleOffer? Offer(NavitaireBundleOffer bundle, string journeyKey, PricingContext pricing, out string reason)
        {
            string code = (bundle.BundleCode ?? string.Empty).Trim().ToUpperInvariant();
            if (code.Length == 0 || !bundle.HasPrice)
            {
                reason = code.Length == 0 ? "no bundle code" : "not on sale (hasPrice false)";
                return null;
            }

            var rows = PricesFor(bundle, journeyKey);
            if (rows == null)
            {
                reason = "no prices for this journey";
                return null;
            }

            var prices = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var (_, typeCode, _) in AirIndiaExpressJourneyPricer.SeatedTypes(pricing))
            {
                var row = rows.FirstOrDefault(p => string.Equals(p?.PassengerType?.Trim(), typeCode, StringComparison.OrdinalIgnoreCase));
                if (row == null || row.TotalPrice <= 0)
                {
                    reason = $"{typeCode}: no price above zero";
                    return null;
                }

                prices[typeCode] = row.TotalPrice;
            }

            var included = rows.Where(p => p?.IncludedSsrs != null).SelectMany(p => p!.IncludedSsrs!).Where(s => s != null).Select(s => s!).ToList();
            reason = string.Empty;
            // The label is the bundle code (owner decision 2026-12-29): AIX names a bundle's marker SSR after a meal on some
            // bundles (NCOC "Cheddar Chives Omelette with Filter Coffee"), so that name is not used as the bundle's label.
            return new BundleOffer(code, code, ContentsText(code, included), prices) { Inclusions = InclusionsLine(code, included) };
        }

        /// <summary>The price rows of the asked journey: by dictionary key, or by the entry's own journey key.</summary>
        private static List<NavitaireBundlePrice?>? PricesFor(NavitaireBundleOffer bundle, string journeyKey)
        {
            var byJourney = bundle.PricesByJourney;
            if (byJourney == null)
            {
                return null;
            }

            var entry = byJourney.TryGetValue(journeyKey, out var keyed) && keyed != null
                ? keyed
                : byJourney.Values.FirstOrDefault(v => v != null && string.Equals(v.JourneyKey, journeyKey, StringComparison.Ordinal));
            return entry?.Prices is { Count: > 0 } prices ? prices : null;
        }

        /// <summary>"VLPL includes:" and one bullet per included SSR (the bundle's own marker SSR is not listed); null when none is named.</summary>
        internal static string? ContentsText(string code, IReadOnlyList<NavitaireBundleIncludedSsr> included)
        {
            var items = IncludedNames(code, included);
            if (items.Count == 0)
            {
                return null;
            }

            var text = new StringBuilder().Append(code).Append(ContentsHeading).Append("\n\n");
            foreach (var item in items)
            {
                text.Append(ContentsBullet).Append(item).Append('\n');
            }

            return text.ToString();
        }

        /// <summary>
        /// The bundle as the standard inclusions line: Fare = its label, Other services = the included SSRs it names (AIX names them
        /// freely, e.g. a meal "Cheddar Chives Omelette", so they are listed as named, not sorted into seat or meal).
        /// </summary>
        internal static string? InclusionsLine(string code, IReadOnlyList<NavitaireBundleIncludedSsr> included) =>
            FlightInclusionsLine.Build(new FlightInclusionsParts
            {
                Fare = code,
                OtherServices = IncludedNames(code, included) is { Count: > 0 } items ? string.Join(InclusionsItemSeparator, items) : null
            });

        private static List<string> IncludedNames(string code, IReadOnlyList<NavitaireBundleIncludedSsr> included) =>
            included.Where(s => !IsMarker(s, code)).Select(SsrName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        private static bool IsMarker(NavitaireBundleIncludedSsr ssr, string code) =>
            string.Equals(ssr.SsrCode?.Trim(), code, StringComparison.OrdinalIgnoreCase);

        private static string? SsrName(NavitaireBundleIncludedSsr ssr)
        {
            string? name = ssr.JourneySsr?.Name
                ?? ssr.SegmentSsrs?.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s?.Name))?.Name
                ?? ssr.LegSsrs?.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s?.Name))?.Name;
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }

        /// <summary>
        /// One tier per bundle choice: one-way, one per bundle; round trip, every pair of (no bundle or a bundle) per journey
        /// except no bundle on both (that is the searched result). Each tier is a copy with a new FlightGuId, the bundles in
        /// its key and labels, and their prices added. A tier whose prices cannot be added is not offered.
        /// </summary>
        internal static List<SearchResult> Tiers(SearchResult searched, AirIndiaExpressSellKey key, IReadOnlyList<IReadOnlyList<BundleOffer>> offers, PricingContext pricing)
        {
            var tiers = new List<SearchResult>();
            if (offers.Count != key.Journeys.Count || searched.Flights?.Length != key.Journeys.Count)
            {
                return tiers;
            }

            foreach (var choice in Choices(offers).Where(c => c.Any(o => o != null)))
            {
                var tierKey = KeyWith(key, choice);
                var tier = Clone(searched);
                tier.FlightGuId = Guid.NewGuid().ToString();
                tier.JourneySellKey = tierKey.Format();
                Label(tier, choice);
                if (TryAddBundles(tier, tierKey, pricing, out _))
                {
                    tiers.Add(tier);
                }
            }

            return tiers;
        }

        /// <summary>Every combination of (null = no bundle, or one offer) per journey, in trip order.</summary>
        private static IEnumerable<IReadOnlyList<BundleOffer?>> Choices(IReadOnlyList<IReadOnlyList<BundleOffer>> offers)
        {
            IEnumerable<IReadOnlyList<BundleOffer?>> choices = new[] { (IReadOnlyList<BundleOffer?>)Array.Empty<BundleOffer?>() };
            foreach (var journey in offers)
            {
                var options = journey.Cast<BundleOffer?>().Prepend(null).ToList();
                choices = choices.SelectMany(chosen => options.Select(o => (IReadOnlyList<BundleOffer?>)chosen.Append(o).ToArray())).ToList();
            }

            return choices;
        }

        private static AirIndiaExpressSellKey KeyWith(AirIndiaExpressSellKey key, IReadOnlyList<BundleOffer?> choice) => new()
        {
            Journeys = key.Journeys.Select((journey, index) => choice[index] is { } offer
                ? new AirIndiaExpressJourneySellKey
                {
                    JourneyKey = journey.JourneyKey,
                    FareAvailabilityKey = journey.FareAvailabilityKey,
                    ProductClass = journey.ProductClass,
                    BundleCode = offer.Code,
                    BundlePrices = new Dictionary<string, decimal>(offer.Prices, StringComparer.OrdinalIgnoreCase)
                }
                : new AirIndiaExpressJourneySellKey
                {
                    JourneyKey = journey.JourneyKey,
                    FareAvailabilityKey = journey.FareAvailabilityKey,
                    ProductClass = journey.ProductClass
                }).ToList()
        };

        /// <summary>The bundle's name and contents on each segment of its journey; FareType = the names per journey.</summary>
        private static void Label(SearchResult tier, IReadOnlyList<BundleOffer?> choice)
        {
            var names = new List<string>();
            for (int group = 0; group < tier.Flights.Length; group++)
            {
                var segments = tier.Flights[group]?.Where(f => f != null).ToList() ?? new List<FlightInfo>();
                if (choice[group] is { } offer)
                {
                    foreach (var segment in segments)
                    {
                        // ServiceBundleId is numeric (Air Arabia's id) and read by nobody outside OneAPI; the code is in the key.
                        segment.SegmentFareType = offer.Name;
                        segment.UapiSegmentRefKey = offer.Contents;
                        segment.Inclusions = offer.Inclusions;
                    }

                    names.Add(offer.Name);
                }
                else
                {
                    names.Add(segments.FirstOrDefault()?.SegmentFareType ?? string.Empty);
                }
            }

            tier.FareType = string.Join(FareTypeSeparator, names);
        }

        /// <summary>
        /// Adds the bundle prices of <paramref name="key"/> (price per passenger × the searched count, per journey) as base
        /// fare to each seated fare row, the result totals and its <c>Price</c>. Changes nothing and returns false when a
        /// bundled journey has no price above zero for a searched type, or the result has no row for that type.
        /// </summary>
        internal static bool TryAddBundles(SearchResult result, AirIndiaExpressSellKey key, PricingContext pricing, out string reason)
        {
            var additions = new List<(Fare Row, decimal Amount)>();
            foreach (var (type, code, count) in AirIndiaExpressJourneyPricer.SeatedTypes(pricing))
            {
                decimal perPassenger = 0;
                foreach (var journey in key.Journeys.Where(j => j.HasBundle))
                {
                    if (journey.BundlePrices == null || !journey.BundlePrices.TryGetValue(code, out var price) || price <= 0)
                    {
                        reason = $"bundle {journey.BundleCode}: no price for {code}";
                        return false;
                    }

                    perPassenger += price;
                }

                var row = result.FareBreakdown?.FirstOrDefault(f => f != null && f.PassengerType == type);
                if (row == null)
                {
                    reason = $"no {code} fare row";
                    return false;
                }

                additions.Add((row, perPassenger * count));
            }

            if (result.Price == null)
            {
                reason = "the result has no price";
                return false;
            }

            decimal total = 0;
            foreach (var (row, amount) in additions)
            {
                double added = (double)amount;
                row.BaseFare += added;
                row.TotalFare += added;
                row.SupplierFare += added;
                row.SupBaseFare += added;
                total += amount;
            }

            result.BaseFare += (double)total;
            result.TotalFare += (double)total;
            result.Price.SupplierPrice += total;
            result.Price.BaseFare += total;
            result.Price.PublishedFare += total;
            result.Price.SupBaseFare += total;
            reason = string.Empty;
            return true;
        }

        /// <summary>A repriced tier keeps the tier's fare type and the bundle labels of each segment.</summary>
        internal static void CopyLabels(SearchResult tier, SearchResult repriced)
        {
            repriced.FareType = tier.FareType;
            for (int group = 0; group < Math.Min(tier.Flights?.Length ?? 0, repriced.Flights?.Length ?? 0); group++)
            {
                var from = tier.Flights![group] ?? Array.Empty<FlightInfo>();
                var to = repriced.Flights![group] ?? Array.Empty<FlightInfo>();
                for (int index = 0; index < Math.Min(from.Length, to.Length); index++)
                {
                    if (from[index] == null || to[index] == null)
                    {
                        continue;
                    }

                    to[index].SegmentFareType = from[index].SegmentFareType;
                    to[index].UapiSegmentRefKey = from[index].UapiSegmentRefKey;
                    to[index].Inclusions = from[index].Inclusions;
                }
            }
        }

        /// <summary>A deep copy, so a tier never shares flights, fare rows or price with the searched result.</summary>
        private static SearchResult Clone(SearchResult searched) =>
            JsonSerializer.Deserialize<SearchResult>(JsonSerializer.Serialize(searched))
            ?? throw new InvalidOperationException("The searched result could not be copied.");
    }
}
