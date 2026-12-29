using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.AirlineService.Shared.Providers;
using BCommerce.Documents.Service;
using BCommerce.Shared;
using BCommerce.Shared.DTOs;
using BCommerce.Shared.Infra.Handler;
using BCommerce.Shared.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    /// <summary>
    /// Flight provider for Air India Express (I5) through Navitaire dotREZ (design doc
    /// docs/Airlines/providers/airindiaexpress/AIRINDIAEXPRESS_DOTREZ_DESIGN.md).
    ///
    /// Implemented: authentication, search (one-way and round trip), reprice, fare rules, the extras reads (paid
    /// baggage, meals, seat map) and booking with ticketing (partial files). Like CoreFares
    /// it emits RAW supplier-currency amounts and the Airline API's central pricer converts them. Every other operation
    /// answers "not available yet".
    /// It runs only for agents whose session holds a supplier row named after <see cref="ProviderType"/>.
    /// </summary>
    public partial class AirIndiaExpressProvider : IFlightServiceProvider
    {
        /// <summary>Named HttpClient the Airline API registers, with <see cref="HttpClientTimeout"/> as its ceiling.</summary>
        public const string HttpClientName = AirIndiaExpressConstants.HttpClientName;
        public static readonly TimeSpan HttpClientTimeout = AirIndiaExpressConstants.HttpClientTimeout;

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IMemoryCache _memoryCache;
        private readonly ILogger<AirIndiaExpressProvider> _logger;
        private readonly IDocumentService _documentService;

        /// <param name="memoryCache">Process-wide cache: remembers refused logins (no credential, no token).</param>
        public AirIndiaExpressProvider(IHttpClientFactory httpClientFactory, IMemoryCache memoryCache, ILogger<AirIndiaExpressProvider> logger, IDocumentService documentService)
        {
            _httpClientFactory = httpClientFactory;
            _memoryCache = memoryCache;
            _logger = logger;
            _documentService = documentService;
        }

        public BookingSource ProviderType => AirIndiaExpressConstants.Source;

        public ProviderSessionData providerSessionData { get; set; } = new ProviderSessionData();

        #region Search

        /// <summary>The interface carries no cancellation token; every call still has its own deadline.</summary>
        public Task<List<SearchResult>> GetSearchResults(SearchRequest searchRequest) => SearchAsync(searchRequest, CancellationToken.None);

        internal async Task<List<SearchResult>> SearchAsync(SearchRequest? searchRequest, CancellationToken cancellationToken)
        {
            string sessionId = LogSessionId();
            var prepared = PrepareSearch(searchRequest, sessionId);
            if (prepared == null)
            {
                return new List<SearchResult>();
            }

            var transport = CreateTransport();
            var login = await new AirIndiaExpressAuthClient(transport, _memoryCache, _logger).LoginAsync(prepared.Account, sessionId, cancellationToken).ConfigureAwait(false);
            if (login.Outcome != LoginOutcome.Succeeded)
            {
                return new List<SearchResult>();
            }

            var client = new AirIndiaExpressClient(transport, _logger);
            var search = new SearchCall(prepared, client, login.Session!, sessionId);
            var data = await client.SearchAsync(prepared.Account.BaseUrl, search.Session, prepared.Mapping.Request!, sessionId, cancellationToken).ConfigureAwait(false);
            if (data == null)
            {
                return new List<SearchResult>();
            }

            var results = await MapAsync(search, data, cancellationToken).ConfigureAwait(false);
            // One login per flight session (design doc §4): the token goes with each fare in JSessionId, which the Airline
            // API keeps encrypted in the flight session and never sends to a client. Fare offers, fare rules and reprice use it.
            results.ForEach(result => result.JSessionId = search.Session.Token);
            return results;
        }

        /// <summary>Account, settings and request; null (logged) when the search must not be sent.</summary>
        private PreparedSearch? PrepareSearch(SearchRequest? searchRequest, string sessionId)
        {
            var resolution = AirIndiaExpressAccountResolver.Resolve(providerSessionData);
            if (resolution.Account == null)
            {
                _logger.LogError("AIX supplier configuration incomplete. Missing={Missing} SessionId={SessionId}", string.Join(",", resolution.MissingSettings), sessionId);
                return null;
            }

            var settings = AirIndiaExpressSearchSettings.From(providerSessionData);
            if (settings == null)
            {
                _logger.LogError("AIX search not sent: no supplier currency is configured. SessionId={SessionId}", sessionId);
                return null;
            }

            var mapping = AirIndiaExpressSearchRequestMapper.Map(searchRequest, settings);
            if (mapping.Request == null)
            {
                _logger.LogInformation("AIX search not sent: {Reason}. SessionId={SessionId}", mapping.NotSearchedReason, sessionId);
                return null;
            }

            _logger.LogInformation("AIX search starting. Origin={Origin} Destination={Destination} RoundTrip={RoundTrip} SessionId={SessionId}",
                mapping.Request.Origin, mapping.Request.Destination, mapping.IsRoundTrip, sessionId);
            return new PreparedSearch(searchRequest!, resolution.Account, settings, mapping);
        }

        private async Task<List<SearchResult>> MapAsync(SearchCall search, NavitaireAvailabilityData data, CancellationToken cancellationToken)
        {
            var request = search.Prepared.Request;
            var pricing = new PricingContext(Math.Max(1, request.AdultCount), Math.Max(0, request.ChildCount), search.Prepared.Mapping.IsRoundTrip);
            var trips = AirIndiaExpressSearchResultMapper.PriceTrips(data, search.Prepared.Mapping.IsRoundTrip ? 2 : 1, pricing,
                string.Equals(request.MaxStops?.Trim(), AirIndiaExpressConstants.DirectOnlyMaxStops, StringComparison.Ordinal));
            LogSkipped(trips.Skipped, search.SessionId);
            if (trips.Trips.Any(t => t.Count == 0))
            {
                _logger.LogInformation("AIX search: no priced journey for a direction. SessionId={SessionId}", search.SessionId);
                return new List<SearchResult>();
            }

            var infants = await PriceInfantsAsync(search, trips.Trips, cancellationToken).ConfigureAwait(false);
            if (infants == null)
            {
                return new List<SearchResult>();
            }

            var context = new SearchMappingContext(request, search.Prepared.Settings,
                string.IsNullOrWhiteSpace(data.CurrencyCode) ? search.Prepared.Settings.Currency : data.CurrencyCode.Trim().ToUpperInvariant(),
                providerSessionData?.AgentCurrency, ResolveAirport);
            var results = AirIndiaExpressSearchResultMapper.BuildResults(trips.Trips, infants, context);
            _logger.LogInformation("AIX search done. Results={Results} SessionId={SessionId}", results.Count, search.SessionId);
            return LimitResultCount(results, search.Prepared.Settings.ResultCount);
        }

        /// <summary>
        /// Each direction's infant price (one quote per direction), or entries of null when no infant was searched.
        /// Null when a quote fails: a total without the infant would under-price the fare, so nothing is shown.
        /// </summary>
        private async Task<List<PricedPassengers?>?> PriceInfantsAsync(SearchCall search, IReadOnlyList<IReadOnlyList<PricedJourney>> trips, CancellationToken cancellationToken)
        {
            int infants = Math.Max(0, search.Prepared.Request.InfantCount);
            var prices = new List<PricedPassengers?>();
            if (infants == 0)
            {
                prices.AddRange(trips.Select(_ => (PricedPassengers?)null));
                return prices;
            }

            var passengers = AirIndiaExpressSearchRequestMapper.PassengerTypes(search.Prepared.Request);
            foreach (var trip in trips)
            {
                var quoteRequest = AirIndiaExpressInfantQuote.BuildRequest(AirIndiaExpressInfantQuote.Representative(trip), infants, passengers, search.Prepared.Settings);
                var quote = await search.Client.QuoteAsync(search.Prepared.Account.BaseUrl, search.Session, quoteRequest, AirIndiaExpressClient.InfantQuoteOperation, search.SessionId, cancellationToken).ConfigureAwait(false);
                var price = AirIndiaExpressInfantQuote.Read(quote, infants);
                if (price == null)
                {
                    _logger.LogWarning("AIX search: infants could not be priced, so no result is shown. Infants={Infants} SessionId={SessionId}", infants, search.SessionId);
                    return null;
                }

                prices.Add(price);
            }

            return prices;
        }

        private void LogSkipped(List<string> skipped, string sessionId)
        {
            if (skipped.Count > 0)
            {
                _logger.LogInformation("AIX journeys left out. Count={Count} Reasons={Reasons} SessionId={SessionId}",
                    skipped.Count, string.Join("; ", skipped.Take(10)), sessionId);
            }
        }

        /// <summary>Optional "showresultcount" supplier config: keep only the N cheapest results.</summary>
        private static List<SearchResult> LimitResultCount(List<SearchResult> results, int? count) =>
            count is { } keep ? results.OrderBy(r => r.TotalFare).Take(keep).ToList() : results;

        private sealed record PreparedSearch(SearchRequest Request, AirIndiaExpressAccount Account, AirIndiaExpressSearchSettings Settings, AvailabilityRequestMapping Mapping);

        private sealed record SearchCall(PreparedSearch Prepared, AirIndiaExpressClient Client, NavitaireSession Session, string SessionId);

        #endregion

        #region Configuration, HTTP and logging

        private NavitaireTransport CreateTransport() =>
            new(_httpClientFactory.CreateClient(AirIndiaExpressConstants.HttpClientName), _logger, ArchiveAsync);

        /// <summary>Master airport when the session has it; otherwise a code-only airport (no per-segment DB call).</summary>
        private Airport ResolveAirport(string? code)
        {
            string airportCode = (code ?? string.Empty).Trim().ToUpperInvariant();
            return providerSessionData?.AirportList?.FirstOrDefault(a => string.Equals(a.AirportCode, airportCode, StringComparison.OrdinalIgnoreCase))
                ?? new Airport
                {
                    AirportCode = airportCode,
                    CityCode = airportCode,
                    CityName = airportCode,
                    AirportName = airportCode,
                    CountryCode = string.Empty,
                    CountryName = string.Empty
                };
        }

        /// <summary>
        /// Supplier archive, laid out as CoreFares does it: airlinelogs/{folder}/{name}_{user}_{time}.json.
        /// <paramref name="content"/> is already masked. A failure is logged by the transport and never fails the call.
        /// </summary>
        private Task ArchiveAsync(string name, string content)
        {
            var now = DateTime.Now;
            var path = $"{LogFolderPath(now)}/{name}_{providerSessionData?.AppUserId}_{now:ddMMyyyy_HHmmssfff}.json";
            return _documentService.WriteLog(AirIndiaExpressConstants.LogBucket, path, content, "json");
        }

        /// <summary>
        /// Search logs go to <c>AirIndiaExpress/{today}/{SessionId}</c>. A session id that already holds a folder (contains
        /// '/', as post-booking calls pass the booking's stored folder) is used as it is.
        /// </summary>
        internal string LogFolderPath(DateTime now)
        {
            var sessionId = (providerSessionData?.SessionId ?? string.Empty).Trim().Trim('/');
            return sessionId.Contains('/') ? sessionId : $"{AirIndiaExpressConstants.LogFolderRoot}/{now:dd-MMM-yyyy}/{sessionId}";
        }

        /// <summary>The bare session id (the last part when a log folder was handed over), for our own log lines.</summary>
        internal string LogSessionId()
        {
            var sessionId = (providerSessionData?.SessionId ?? string.Empty).Trim().Trim('/');
            return sessionId[(sessionId.LastIndexOf('/') + 1)..];
        }

        #endregion

        #region Not available yet (later phases)

        private static Task<ApiResponseHandler> NotAvailable(string operation) =>
            Task.FromResult<ApiResponseHandler>(new ApiErrorResponse($"Air India Express: {operation} is not available yet."));

        public Task<List<object>> RetrieveItineraryObject(string pnr) => Task.FromResult(new List<object>());

        public Task<ApiResponseHandler> ImportURObject(string pnr) => NotAvailable("import");

        public Task<ApiResponseHandler> CancelFlightItinerary(string pnr, string pnrType) => NotAvailable("release PNR");

        public Task<ApiResponseHandler> RepriceDPCCPNR(FlightItinerary itinerary) => NotAvailable("PNR reprice");

        public Task<ApiResponseHandler> AirAvailabilitySearch(SearchResult results) => NotAvailable("availability");

        public Task<List<object>> RepricePNR(FlightItinerary itinerary) => Task.FromResult(new List<object>());

        public Task<List<object>> RetrieveItineraryForImport(string pnr) => Task.FromResult(new List<object>());

        public Task<ApiResponseHandler> VoidTicket(string airLocatorCode, string PNR, string universalRecord) => NotAvailable("void");

        public Task<ApiResponseHandler> GenerateModifyURprice(FlightItinerary clsFLI, object priceResponseobj, object URAirResrvObj) => NotAvailable("PNR price update");

        #endregion
    }
}
