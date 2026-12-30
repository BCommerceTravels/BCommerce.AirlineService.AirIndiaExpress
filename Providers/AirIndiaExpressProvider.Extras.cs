using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using BCommerce.Shared.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    public partial class AirIndiaExpressProvider
    {
        internal const string BaggageNotAvailableMessage = "Extra baggage is not available for this flight. Please try again.";
        internal const string MealsNotAvailableMessage = "Meals are not available for this flight. Please try again.";
        internal const string SpecialServicesNotAvailableMessage = "Special requests are not available for this flight. Please try again.";
        internal const string SeatsNotAvailableMessage = "Seat selection is not available for this flight. Please try again.";
        internal const string ExtrasItineraryMissingMessage = "Air India Express: the itinerary is missing.";

        private const string BaggageOperation = "baggage";
        private const string MealsOperation = "meals";
        private const string SpecialServicesOperation = "special requests";
        private const string SeatMapOperation = "seat map";

        /// <summary>The journeys sold into a fresh session's booking in state, and what the extras are read against.</summary>
        private sealed record SoldBooking(DotRezSession Session, ExtrasContext Context);

        /// <summary>Guards only the cache lookup of <see cref="ReadSsrsAsync"/> (an immutable lock object, no shared data).</summary>
        private static readonly object SsrReadGate = new();

        /// <summary>One SSR availability answer and what it was read against.</summary>
        private sealed record SsrRead(NavitaireSsrAvailabilityData Data, ExtrasContext Context);

        /// <summary>
        /// Excess check-in baggage per journey (design doc §8): login → trip/sell → SSR availability. The API converts the
        /// supplier-currency charges and adds ancillary revenue. The interface carries no cancellation token; each call
        /// has its own deadline.
        /// </summary>
        public async Task<ApiResponseHandler> GetBaggageDetails(SearchResult results)
        {
            string sessionId = LogSessionId();
            var ssrs = await ReadSsrsAsync(results, BaggageOperation, sessionId).ConfigureAwait(false);
            if (ssrs == null)
            {
                return new ApiErrorResponse(BaggageNotAvailableMessage);
            }

            var baggage = AirIndiaExpressExtrasMapper.Baggage(ssrs.Data, ssrs.Context);
            LogExtras(BaggageOperation, baggage.Rows.Count, baggage.LeftOut, results.FlightGuId, sessionId);
            return new ApiOkResponse(baggage.Rows);
        }

        /// <summary>Meals and drinks per segment: login → trip/sell → SSR availability (design doc §8).</summary>
        public async Task<ApiResponseHandler> GetMealDetails(SearchResult results)
        {
            string sessionId = LogSessionId();
            var ssrs = await ReadSsrsAsync(results, MealsOperation, sessionId).ConfigureAwait(false);
            if (ssrs == null)
            {
                return new ApiErrorResponse(MealsNotAvailableMessage);
            }

            var meals = AirIndiaExpressExtrasMapper.Meals(ssrs.Data, ssrs.Context);
            LogExtras(MealsOperation, meals.Rows.Count, meals.LeftOut, results.FlightGuId, sessionId);
            return new ApiOkResponse(meals.Rows);
        }

        /// <summary>
        /// Special requests (ssrType 0) per segment and per adult and child, each at that passenger's own price, from the same
        /// SSR availability answer as baggage and meals (design doc §8). Rows: <see cref="AirIndiaExpressSpecialService"/>.
        /// </summary>
        public async Task<ApiResponseHandler> GetSpecialServiceDetails(SearchResult results)
        {
            string sessionId = LogSessionId();
            var ssrs = await ReadSsrsAsync(results, SpecialServicesOperation, sessionId).ConfigureAwait(false);
            if (ssrs == null)
            {
                return new ApiErrorResponse(SpecialServicesNotAvailableMessage);
            }

            var services = AirIndiaExpressExtrasMapper.SpecialServices(ssrs.Data, ssrs.Context);
            LogExtras(SpecialServicesOperation, services.Rows.Count, services.LeftOut, results.FlightGuId, sessionId);
            return new ApiOkResponse(services.Rows);
        }

        /// <summary>
        /// The seat map of the one segment <paramref name="sOrigin"/>–<paramref name="sDestination"/> (the UI asks per
        /// segment): login → trip/sell → the seat map of the journey holding it (design doc §8).
        /// </summary>
        public async Task<ApiResponseHandler> GetSeatAvailableSSR(SearchResult results, string sOrigin, string sDestination, SeatAvailabilityResp clsSeatAvailabilityResp, string sPaxNames)
        {
            string sessionId = LogSessionId();
            var segment = FindSegment(results, sOrigin, sDestination);
            if (segment == null)
            {
                _logger.LogWarning("AIX seat map: no flight {Origin}-{Destination} in the cached result. FlightGuId={FlightGuId} SessionId={SessionId}",
                    sOrigin, sDestination, results?.FlightGuId, sessionId);
                return new ApiErrorResponse(SeatsNotAvailableMessage);
            }

            var sold = await SellForExtrasAsync(results, SeatMapOperation, sessionId).ConfigureAwait(false);
            if (sold == null)
            {
                return new ApiErrorResponse(SeatsNotAvailableMessage);
            }

            var (group, flight) = segment.Value;
            var session = sold.Session;
            var entries = await session.Client.SeatMapAsync(session.Account.BaseUrl, session.Session, sold.Context.Key.Journeys[group].JourneyKey, sessionId,
                CancellationToken.None).ConfigureAwait(false);
            var entry = AirIndiaExpressSeatMapMapper.EntryFor(entries, flight);
            if (entry == null)
            {
                _logger.LogWarning("AIX seat map: no map for {Origin}-{Destination}. Entries={Entries} FlightGuId={FlightGuId} SessionId={SessionId}",
                    sOrigin, sDestination, entries?.Count ?? 0, results.FlightGuId, sessionId);
                return new ApiErrorResponse(SeatsNotAvailableMessage);
            }

            // Exit rows are closed to anyone under 15 and to an adult with an infant (spec 4.9); this booking has no names or
            // ages yet, so any child or infant in the search closes them for everyone.
            bool exitRowsClosed = results.Request.ChildCount > 0 || results.Request.InfantCount > 0;
            var seats = AirIndiaExpressSeatMapMapper.Map(entry, new SeatMapContext(flight, sold.Context.PassengerKeys, exitRowsClosed, sold.Context.Currency));
            _logger.LogInformation("AIX seat map read. Segment={Origin}-{Destination} Seats={Seats} Open={Open} FlightGuId={FlightGuId} SessionId={SessionId}",
                seats.Origin, seats.Destination, seats.TotalSeats, seats.NoOfSeatsAvailable, results.FlightGuId, sessionId);
            return new ApiOkResponse(new SeatAvailabilityResp { SegmentSeat = new List<SegmentSeats> { seats } });
        }

        /// <summary>Builds the AIX booking in progress and sells the chosen SSRs and seats (design doc §9 "BookSSR and Pay Now").</summary>
        public Task<ApiResponseHandler> BookSSR(FlightItinerary itinerary, SearchResult results) => BookSsrAsync(itinerary, results);

        /// <summary>An Air Arabia step; AIX prices baggage in <see cref="GetBaggageDetails"/>, so it answers nothing (as FlyDubai).</summary>
        public Task<ApiResponseHandler> GetBaggageFare(SearchResult result, string[] rph, List<string> paxBaggages, string stateCode, string taxRegNo, Dictionary<string, decimal> paxBagFares)
            => Task.FromResult<ApiResponseHandler>(new ApiOkResponse(Array.Empty<string>()));

        /// <summary>
        /// The SSR availability of the flight result, or null (logged) when any step fails. The passenger page asks baggage,
        /// meals and special requests together, so one answer serves them all for <see cref="AirIndiaExpressConstants.SsrAvailabilityMemory"/>:
        /// the first call reads AIX, the others wait for its answer. A failed read is not kept, so the next call tries again.
        /// </summary>
        private async Task<SsrRead?> ReadSsrsAsync(SearchResult? results, string operation, string sessionId)
        {
            string? cacheKey = SsrCacheKey(results);
            if (cacheKey == null)
            {
                return await FetchSsrsAsync(results, operation, sessionId).ConfigureAwait(false);
            }

            Lazy<Task<SsrRead?>> pending;
            // IMemoryCache.GetOrCreate is not atomic: the lock makes calls that arrive together share one read. Only the
            // lookup runs inside it; the AIX calls run when the Lazy is awaited, outside the lock.
            lock (SsrReadGate)
            {
                pending = _memoryCache.GetOrCreate(cacheKey, entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = AirIndiaExpressConstants.SsrAvailabilityMemory;
                    return new Lazy<Task<SsrRead?>>(() => FetchSsrsAsync(results, operation, sessionId));
                })!;
            }

            SsrRead? read;
            try
            {
                read = await pending.Value.ConfigureAwait(false);
            }
            catch
            {
                ForgetSsrs(cacheKey, pending);
                throw;
            }

            if (read == null)
            {
                ForgetSsrs(cacheKey, pending);
            }

            return read;
        }

        /// <summary>Drops a failed read, unless a newer one has replaced it meanwhile.</summary>
        private void ForgetSsrs(string cacheKey, Lazy<Task<SsrRead?>> failed)
        {
            lock (SsrReadGate)
            {
                if (_memoryCache.TryGetValue(cacheKey, out Lazy<Task<SsrRead?>>? current) && ReferenceEquals(current, failed))
                {
                    _memoryCache.Remove(cacheKey);
                }
            }
        }

        /// <summary>
        /// The key of a result's SSR answer: the AIX account (hashed, no password), the result, its sell key and the seated
        /// counts. Null when the result or account cannot be told apart (then nothing is cached).
        /// </summary>
        private string? SsrCacheKey(SearchResult? results)
        {
            var account = AirIndiaExpressAccountResolver.Resolve(providerSessionData).Account;
            if (account == null || results?.Request == null || string.IsNullOrWhiteSpace(results.FlightGuId) || string.IsNullOrWhiteSpace(results.JourneySellKey))
            {
                return null;
            }

            return $"{AirIndiaExpressConstants.SsrAvailabilityKeyPrefix}{account.CacheScope}:{results.FlightGuId}:{results.Request.AdultCount}:{results.Request.ChildCount}:{results.JourneySellKey}";
        }

        /// <summary>Login → trip/sell → SSR availability; null (logged) when any step fails.</summary>
        private async Task<SsrRead?> FetchSsrsAsync(SearchResult? results, string operation, string sessionId)
        {
            var sold = await SellForExtrasAsync(results, operation, sessionId).ConfigureAwait(false);
            if (sold == null)
            {
                return null;
            }

            var session = sold.Session;
            var request = AirIndiaExpressTripSell.SsrAvailabilityRequest(sold.Context.Cached, sold.Context.PassengerKeys, sold.Context.Currency);
            var data = await session.Client.SsrAvailabilityAsync(session.Account.BaseUrl, session.Session, request, sessionId, CancellationToken.None).ConfigureAwait(false);
            return data == null ? null : new SsrRead(data, sold.Context);
        }

        /// <summary>
        /// A fresh login and a trip/sell of exactly the cached journeys and passengers. Null (logged) when the result
        /// carries no usable AIX keys (then nothing is sent), the login fails, or the sale is refused or holds other
        /// passengers. Read-only for the booking: reads take no client token, so CancellationToken.None with a deadline.
        /// Extras never use the fare's kept token (design doc §4): the screen asks for baggage, meals and seats at the same
        /// moment, and each sells into the draft, so on one shared token they would clear each other's journeys.
        /// </summary>
        private async Task<SoldBooking?> SellForExtrasAsync(SearchResult? results, string operation, string sessionId)
        {
            if (!HasExtrasKeys(results, out var key))
            {
                _logger.LogWarning("AIX {Operation}: the cached result carries no usable AIX keys. FlightGuId={FlightGuId} SessionId={SessionId}",
                    operation, results?.FlightGuId, sessionId);
                return null;
            }

            var session = await OpenSessionAsync(operation, sessionId, CancellationToken.None).ConfigureAwait(false);
            return session == null ? null : await SellAsync(session, results!, key, operation, sessionId).ConfigureAwait(false);
        }

        /// <summary>
        /// A trip/sell of exactly the cached journeys and passengers on <paramref name="session"/>, after clearing a kept
        /// token's earlier journeys. Null (logged) when the clear or the sale is refused, or the sale holds other passengers.
        /// </summary>
        private async Task<SoldBooking?> SellAsync(DotRezSession session, SearchResult results, AirIndiaExpressSellKey key, string operation, string sessionId)
        {
            if (!await ReadyToSellAsync(session, sessionId).ConfigureAwait(false))
            {
                return null;
            }

            var sellRequest = AirIndiaExpressTripSell.BuildRequest(key, results.Request, session.Settings);
            var booking = await session.Client.TripSellAsync(session.Account.BaseUrl, session.Session, sellRequest, sessionId, CancellationToken.None).ConfigureAwait(false);
            int seated = sellRequest.Passengers.Types.Sum(t => t.Count);
            var passengerKeys = AirIndiaExpressTripSell.PassengerKeys(booking, seated);
            if (passengerKeys == null)
            {
                _logger.LogWarning("AIX {Operation}: trip/sell did not hold the searched passengers. Expected={Expected} Sold={Sold} FlightGuId={FlightGuId} SessionId={SessionId}",
                    operation, seated, booking?.Passengers?.Count ?? 0, results.FlightGuId, sessionId);
                return null;
            }

            return new SoldBooking(session, new ExtrasContext(results, key, passengerKeys, session.Settings.Currency, AirIndiaExpressTripSell.PassengerTypes(booking)));
        }

        /// <summary>A result with its search, a valid sell key and one non-empty flight group per journey.</summary>
        private static bool HasExtrasKeys(SearchResult? results, out AirIndiaExpressSellKey key)
        {
            key = new AirIndiaExpressSellKey();
            return results?.Request != null && results.Flights != null
                && AirIndiaExpressSellKey.TryParse(results.JourneySellKey, out key)
                && results.Flights.Length == key.Journeys.Count
                && results.Flights.All(group => group != null && group.Any(f => f != null));
        }

        /// <summary>The journey index and flight of the segment with these stations, or null.</summary>
        private static (int Group, FlightInfo Flight)? FindSegment(SearchResult? results, string? origin, string? destination)
        {
            string from = AirIndiaExpressSearchRequestMapper.Code(origin);
            string to = AirIndiaExpressSearchRequestMapper.Code(destination);
            var groups = results?.Flights ?? Array.Empty<FlightInfo[]>();
            for (int group = 0; group < groups.Length; group++)
            {
                var flight = groups[group]?.FirstOrDefault(f => f != null
                    && string.Equals(f.Origin?.AirportCode, from, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(f.Destination?.AirportCode, to, StringComparison.OrdinalIgnoreCase));
                if (flight != null)
                {
                    return (group, flight);
                }
            }

            return null;
        }

        private void LogExtras(string operation, int rows, List<string> leftOut, string? flightGuId, string sessionId)
        {
            const int reasonsLogged = 10;
            _logger.LogInformation("AIX {Operation} read. Rows={Rows} LeftOut={LeftOut} Reasons={Reasons} FlightGuId={FlightGuId} SessionId={SessionId}",
                operation, rows, leftOut.Count, string.Join("; ", leftOut.Take(reasonsLogged)), flightGuId, sessionId);
        }
    }
}
