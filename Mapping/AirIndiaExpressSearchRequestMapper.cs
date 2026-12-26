using System.Globalization;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>The dotREZ availability request, or why the search is not sent.</summary>
    internal sealed record AvailabilityRequestMapping(NavitaireAvailabilityRequest? Request, bool IsRoundTrip, string? NotSearchedReason);

    /// <summary>Maps the platform <see cref="SearchRequest"/> to <c>availability/search/simple</c> (design doc §5).</summary>
    internal static class AirIndiaExpressSearchRequestMapper
    {
        internal const string DateFormat = "yyyy-MM-dd";
        internal const string AdultType = "ADT";
        internal const string ChildType = "CHD";
        private const int RoundTripSegmentCount = 2;

        internal static AvailabilityRequestMapping Map(SearchRequest? request, AirIndiaExpressSearchSettings settings)
        {
            var segments = request?.Segments?.Where(s => s != null).ToArray();
            if (request == null || segments is not { Length: > 0 })
            {
                return NotSearched("the request has no segment");
            }

            var reason = Unsupported(request, segments);
            if (reason != null)
            {
                return NotSearched(reason);
            }

            bool roundTrip = segments.Length == RoundTripSegmentCount;
            var first = segments[0];
            return new AvailabilityRequestMapping(new NavitaireAvailabilityRequest
            {
                Origin = Code(first.Origin),
                Destination = Code(first.Destination),
                BeginDate = FormatDate(first.PreferredDepartureTime),
                EndDate = roundTrip ? FormatDate(segments[1].PreferredDepartureTime) : null,
                Passengers = new NavitairePassengerTypes { Types = PassengerTypes(request) },
                Codes = new NavitaireAvailabilityCodes { CurrencyCode = settings.Currency, PromotionCode = settings.PromoCode },
                Filters = new NavitaireAvailabilityFilters
                {
                    FareTypes = settings.FareTypes.ToList(),
                    ProductClasses = settings.ProductClasses.ToList()
                }
            }, roundTrip, null);
        }

        /// <summary>Adults (at least one) and, when searched, children. Infants are priced by the INFT quote.</summary>
        internal static List<NavitairePassengerCount> PassengerTypes(SearchRequest request)
        {
            var types = new List<NavitairePassengerCount> { new() { Type = AdultType, Count = Math.Max(1, request.AdultCount) } };
            if (request.ChildCount > 0)
            {
                types.Add(new NavitairePassengerCount { Type = ChildType, Count = request.ChildCount });
            }

            return types;
        }

        /// <summary>Why AIX cannot serve this request, or null when it can.</summary>
        private static string? Unsupported(SearchRequest request, FlightSegment[] segments)
        {
            if (segments.Length > RoundTripSegmentCount || (segments.Length == RoundTripSegmentCount && !IsReturnShape(request, segments)))
            {
                return "multi-city is not searched (the simple availability call has one origin and destination)";
            }

            if (Math.Max(1, request.AdultCount) + Math.Max(0, request.ChildCount) > AirIndiaExpressConstants.MaxSeatedPassengers)
            {
                return $"more than {AirIndiaExpressConstants.MaxSeatedPassengers} adults and children";
            }

            if (segments[0].flightCabinClass is CabinClass.PremiumEconomy or CabinClass.Business or CabinClass.PremiumBusiness or CabinClass.First)
            {
                return $"cabin {segments[0].flightCabinClass} is not sold by AIX (economy only)";
            }

            var preferred = segments.SelectMany(s => s.PreferredAirlines ?? Array.Empty<string>())
                .Where(a => !string.IsNullOrWhiteSpace(a)).Select(Code).ToList();
            return preferred.Count > 0 && !preferred.Contains(AirIndiaExpressConstants.CarrierCode)
                ? "the preferred airlines do not include I5"
                : null;
        }

        /// <summary>Two segments that fly the first one back, and the request is not marked multi-city.</summary>
        private static bool IsReturnShape(SearchRequest request, FlightSegment[] segments) =>
            request.Type != SearchType.MultiWay
            && Code(segments[0].Origin) == Code(segments[1].Destination)
            && Code(segments[0].Destination) == Code(segments[1].Origin);

        private static AvailabilityRequestMapping NotSearched(string reason) => new(null, false, reason);

        internal static string FormatDate(DateTime date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

        internal static string Code(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();
    }
}
