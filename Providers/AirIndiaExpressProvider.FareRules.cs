using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    public partial class AirIndiaExpressProvider
    {
        internal const string FareRulesNotAvailableMessage = "Fare rules are not available for this fare.";
        private const string FareRulesOperation = "fare rules";

        /// <summary>
        /// Fare rules through <c>GET api/nsk/v1/fareRules/{fareAvailabilityKey}</c>, one call per journey (design doc §7):
        /// one <see cref="FareRule"/> per journey that has rule text. The Airline API caches the answer per fare
        /// (FlightFareRuleSource) and treats an error as "no rules", never as a booking failure.
        /// </summary>
        public async Task<ApiResponseHandler> GetFareRuleList(SearchResult results)
        {
            string sessionId = LogSessionId();
            if (results?.Flights == null || !AirIndiaExpressSellKey.TryParse(results.JourneySellKey, out var key) || results.Flights.Length != key.Journeys.Count
                || results.Flights.Any(group => group == null || !group.Any(f => f != null)))
            {
                _logger.LogWarning("AIX fare rules: the result carries no usable AIX keys. FlightGuId={FlightGuId} SessionId={SessionId}", results?.FlightGuId, sessionId);
                return new ApiErrorResponse(FareRulesNotAvailableMessage);
            }

            var session = await OpenSessionAsync(FareRulesOperation, sessionId, CancellationToken.None).ConfigureAwait(false);
            if (session == null)
            {
                return new ApiErrorResponse(FareRulesNotAvailableMessage);
            }

            var rules = new List<FareRule>();
            for (int index = 0; index < key.Journeys.Count; index++)
            {
                var data = await session.Client.FareRulesAsync(session.Account.BaseUrl, session.Session, key.Journeys[index].FareAvailabilityKey, sessionId,
                    CancellationToken.None).ConfigureAwait(false);
                string text = data is { } answer ? AirIndiaExpressFareRulesReader.ReadText(answer) : string.Empty;
                if (text.Length > 0)
                {
                    rules.Add(AirIndiaExpressFareRulesMapper.Map(results.Flights[index], text));
                }
            }

            if (rules.Count == 0)
            {
                _logger.LogWarning("AIX fare rules: no rule text for any journey. Journeys={Journeys} FlightGuId={FlightGuId} SessionId={SessionId}",
                    key.Journeys.Count, results.FlightGuId, sessionId);
                return new ApiErrorResponse(FareRulesNotAvailableMessage);
            }

            _logger.LogInformation("AIX fare rules read. Journeys={Journeys} WithRules={WithRules} SessionId={SessionId}", key.Journeys.Count, rules.Count, sessionId);
            return new ApiOkResponse(rules);
        }
    }
}
