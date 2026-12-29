using System.Net;
using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    /// <summary>
    /// The dotREZ data calls after login: availability, quote (infants at search, the fare at reprice), fare rules and the
    /// extras reads (trip/sell, SSR availability, seat map). Each
    /// returns the answer's data, or null (logged) when there is no usable answer: the caller then fails closed.
    /// </summary>
    internal sealed partial class AirIndiaExpressClient
    {
        internal const string AvailabilityOperation = "Availability";
        internal const string InfantQuoteOperation = "InfantQuote";
        internal const string RepriceQuoteOperation = "RepriceQuote";
        internal const string FareRulesOperation = "FareRules";
        internal const string TripSellOperation = "TripSell";
        internal const string SsrAvailabilityOperation = "SsrAvailability";
        internal const string SeatMapOperation = "SeatMap";
        internal const string BundleAvailabilityOperation = "BundleAvailability";
        internal const string BaggageAllowancesOperation = "BaggageAllowances";
        internal const string ClearJourneysOperation = "ClearJourneys";

        private const string EmptyJsonBody = "{}";

        /// <summary>dotREZ's error code when the session holds no booking in state.</summary>
        internal const string NoBookingInStateCode = "nsk:Booking:NoBookingInState";

        private readonly NavitaireTransport _transport;
        private readonly ILogger _logger;

        internal AirIndiaExpressClient(NavitaireTransport transport, ILogger logger)
        {
            _transport = transport;
            _logger = logger;
        }

        internal Task<NavitaireAvailabilityData?> SearchAsync(string baseUrl, NavitaireSession session, NavitaireAvailabilityRequest request, string? sessionId,
            CancellationToken cancellationToken) =>
            PostForDataAsync<NavitaireAvailabilityData>(
                new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.AvailabilityPath}", session, AvailabilityOperation, AirIndiaExpressConstants.AvailabilityTimeout, sessionId),
                NavitaireTransport.Serialize(request), cancellationToken);

        /// <param name="operation"><see cref="InfantQuoteOperation"/> or <see cref="RepriceQuoteOperation"/>: the archive name.</param>
        internal Task<NavitaireQuoteData?> QuoteAsync(string baseUrl, NavitaireSession session, NavitaireQuoteRequest request, string operation, string? sessionId,
            CancellationToken cancellationToken) =>
            PostForDataAsync<NavitaireQuoteData>(
                new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.QuotePath}", session, operation, AirIndiaExpressConstants.QuoteTimeout, sessionId),
                NavitaireTransport.Serialize(request), cancellationToken);

        /// <summary>
        /// The fare rules of one product class (design doc §7): POST resources/settings with the class's resource path.
        /// <paramref name="productClass"/> must already be a safe code (<c>AirIndiaExpressProductClasses.CodeOf</c>).
        /// </summary>
        internal Task<NavitaireResourceSetting?> FareRulesAsync(string baseUrl, NavitaireSession session, string productClass, string? sessionId,
            CancellationToken cancellationToken) =>
            PostForDataAsync<NavitaireResourceSetting>(
                new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.FareRulesPath}", session, FareRulesOperation, AirIndiaExpressConstants.FareRulesTimeout, sessionId),
                NavitaireTransport.Serialize(new NavitaireResourceSettingRequest { Path = AirIndiaExpressConstants.FareRulesSettingPrefix + productClass }),
                cancellationToken);

        /// <summary>Sells the journeys into the session's booking in state; the answer is that booking (its passenger keys).</summary>
        internal Task<NavitaireBookingData?> TripSellAsync(string baseUrl, NavitaireSession session, NavitaireTripSellRequest request, string? sessionId,
            CancellationToken cancellationToken) =>
            PostForDataAsync<NavitaireBookingData>(
                new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.TripSellPath}", session, TripSellOperation, AirIndiaExpressConstants.ExtrasTimeout, sessionId),
                NavitaireTransport.Serialize(request), cancellationToken);

        internal Task<NavitaireSsrAvailabilityData?> SsrAvailabilityAsync(string baseUrl, NavitaireSession session, NavitaireSsrAvailabilityRequest request, string? sessionId,
            CancellationToken cancellationToken) =>
            PostForDataAsync<NavitaireSsrAvailabilityData>(
                new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.SsrAvailabilityPath}", session, SsrAvailabilityOperation, AirIndiaExpressConstants.ExtrasTimeout, sessionId),
                NavitaireTransport.Serialize(request), cancellationToken);

        /// <summary>The seat map of one sold journey: one entry per segment.</summary>
        internal async Task<List<NavitaireSeatMapEntry?>?> SeatMapAsync(string baseUrl, NavitaireSession session, string journeyKey, string? sessionId,
            CancellationToken cancellationToken)
        {
            var call = new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.SeatMapPath}/{Uri.EscapeDataString(journeyKey)}{AirIndiaExpressConstants.SeatMapQuery}",
                session, SeatMapOperation, AirIndiaExpressConstants.ExtrasTimeout, sessionId);
            var answer = await _transport.GetAsync(call, cancellationToken).ConfigureAwait(false);
            return ReadData<List<NavitaireSeatMapEntry?>>(call, answer);
        }

        /// <summary>The free allowances of the sold booking, by passenger key; null when the call fails.</summary>
        internal async Task<Dictionary<string, List<NavitaireBaggageAllowance?>?>?> BaggageAllowancesAsync(string baseUrl, NavitaireSession session, string? sessionId,
            CancellationToken cancellationToken)
        {
            var call = new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.BaggageAllowancesPath}", session, BaggageAllowancesOperation, AirIndiaExpressConstants.ExtrasTimeout,
                sessionId);
            var answer = await _transport.GetAsync(call, cancellationToken).ConfigureAwait(false);
            return ReadData<Dictionary<string, List<NavitaireBaggageAllowance?>?>>(call, answer);
        }

        /// <summary>The bundles on sale on one sold journey (design doc §12); null when the call fails.</summary>
        internal Task<List<NavitaireBundleOffer?>?> BundleAvailabilityAsync(string baseUrl, NavitaireSession session, NavitaireBundleAvailabilityRequest request,
            string? sessionId, CancellationToken cancellationToken) =>
            PostForDataAsync<List<NavitaireBundleOffer?>>(
                new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.BundleAvailabilityPath}", session, BundleAvailabilityOperation, AirIndiaExpressConstants.ExtrasTimeout,
                    sessionId),
                NavitaireTransport.Serialize(request), cancellationToken);

        /// <summary>
        /// Removes every journey from the session's booking in state (design doc §4), which also releases the seats they held.
        /// True when the draft holds no journey afterwards: a 2xx, or a 404 (nothing to remove). False (logged) otherwise.
        /// </summary>
        internal async Task<bool> ClearJourneysAsync(string baseUrl, NavitaireSession session, string? sessionId, CancellationToken cancellationToken)
        {
            var call = new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.JourneysPath}", session, ClearJourneysOperation, AirIndiaExpressConstants.ExtrasTimeout,
                sessionId);
            var answer = await _transport.DeleteAsync(call, EmptyJsonBody, cancellationToken).ConfigureAwait(false);
            if (answer == null)
            {
                return false;
            }

            string? errorCode = answer.IsSuccess ? null : NavitaireTransport.ReadErrorCode(answer.Body);
            if (answer.IsSuccess || answer.StatusCode == (int)HttpStatusCode.NotFound || IsNothingToClear(answer.StatusCode, errorCode))
            {
                _logger.LogInformation("AIX {Operation} done. StatusCode={StatusCode} ElapsedMs={ElapsedMs} SessionId={SessionId}",
                    call.Operation, answer.StatusCode, answer.ElapsedMs, call.SessionId);
                return true;
            }

            _logger.LogWarning("AIX {Operation} refused. StatusCode={StatusCode} ErrorCode={ErrorCode} ElapsedMs={ElapsedMs} SessionId={SessionId}",
                call.Operation, answer.StatusCode, errorCode, answer.ElapsedMs, call.SessionId);
            return false;
        }

        /// <summary>
        /// AIX answers a DELETE of the journeys of an empty draft with 400 <c>nsk:Booking:NoBookingInState</c> (staging,
        /// 2026-12-29): there is nothing to clear, so the kept token is ready to sell.
        /// </summary>
        private static bool IsNothingToClear(int statusCode, string? errorCode) =>
            statusCode == (int)HttpStatusCode.BadRequest && string.Equals(errorCode, NoBookingInStateCode, StringComparison.OrdinalIgnoreCase);

        private async Task<T?> PostForDataAsync<T>(NavitaireCall call, string body, CancellationToken cancellationToken) where T : class
        {
            var answer = await _transport.PostAsync(call, body, cancellationToken).ConfigureAwait(false);
            return ReadData<T>(call, answer);
        }

        /// <summary>The envelope's data, or default (logged) for no answer, a refusal or a body that is not a dotREZ envelope.</summary>
        private T? ReadData<T>(NavitaireCall call, NavitaireAnswer? answer)
        {
            if (answer == null)
            {
                return default;
            }

            if (!answer.IsSuccess)
            {
                _logger.LogWarning("AIX {Operation} refused. StatusCode={StatusCode} ErrorCode={ErrorCode} ElapsedMs={ElapsedMs} SessionId={SessionId}",
                    call.Operation, answer.StatusCode, NavitaireTransport.ReadErrorCode(answer.Body), answer.ElapsedMs, call.SessionId);
                return default;
            }

            try
            {
                var data = NavitaireTransport.ReadEnvelope<T>(answer.Body) is { } envelope ? envelope.Data : default;
                if (data == null || data is JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined })
                {
                    _logger.LogWarning("AIX {Operation} answer has no data. StatusCode={StatusCode} ElapsedMs={ElapsedMs} SessionId={SessionId}",
                        call.Operation, answer.StatusCode, answer.ElapsedMs, call.SessionId);
                }
                else
                {
                    _logger.LogInformation("AIX {Operation} answered. ElapsedMs={ElapsedMs} SessionId={SessionId}", call.Operation, answer.ElapsedMs, call.SessionId);
                }

                return data;
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "AIX {Operation} answer could not be read. StatusCode={StatusCode} ElapsedMs={ElapsedMs} SessionId={SessionId}",
                    call.Operation, answer.StatusCode, answer.ElapsedMs, call.SessionId);
                return default;
            }
        }
    }
}
