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
        /// Fare rules through <c>POST api/nsk/v1/resources/settings</c> with the path
        /// <c>Web/DotREZ/Settings/FareRules/{productClass}</c> (every AIX sample; design doc §7). The rules belong to the
        /// product class, so a class is read once even when several journeys fly it; one <see cref="FareRule"/> per journey
        /// that has rule text. A journey whose class is unknown or not a safe code gets no call (fail closed). The Airline
        /// API caches the answer per fare (FlightFareRuleSource) and treats an error as "no rules", never as a booking failure.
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

            var classes = Enumerable.Range(0, key.Journeys.Count).Select(index => JourneyProductClass(key.Journeys[index], results.Flights[index])).ToList();
            if (classes.All(code => code == null))
            {
                _logger.LogWarning("AIX fare rules: no journey has a known product class. Journeys={Journeys} FlightGuId={FlightGuId} SessionId={SessionId}",
                    key.Journeys.Count, results.FlightGuId, sessionId);
                return new ApiErrorResponse(FareRulesNotAvailableMessage);
            }

            var session = await OpenSessionAsync(FareRulesOperation, sessionId, CancellationToken.None).ConfigureAwait(false);
            if (session == null)
            {
                return new ApiErrorResponse(FareRulesNotAvailableMessage);
            }

            var textByClass = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var code in classes.OfType<string>().Distinct(StringComparer.Ordinal))
            {
                var setting = await session.Client.FareRulesAsync(session.Account.BaseUrl, session.Session, code, sessionId, CancellationToken.None).ConfigureAwait(false);
                textByClass[code] = AirIndiaExpressFareRulesReader.ReadText(setting);
            }

            var rules = new List<FareRule>();
            for (int index = 0; index < classes.Count; index++)
            {
                if (classes[index] is { } code && textByClass[code] is { Length: > 0 } text)
                {
                    rules.Add(AirIndiaExpressFareRulesMapper.Map(results.Flights[index], text));
                }
            }

            if (rules.Count == 0)
            {
                _logger.LogWarning("AIX fare rules: no rule text for any journey. Journeys={Journeys} Classes={Classes} FlightGuId={FlightGuId} SessionId={SessionId}",
                    key.Journeys.Count, textByClass.Count, results.FlightGuId, sessionId);
                return new ApiErrorResponse(FareRulesNotAvailableMessage);
            }

            _logger.LogInformation("AIX fare rules read. Journeys={Journeys} Classes={Classes} WithRules={WithRules} SessionId={SessionId}",
                key.Journeys.Count, textByClass.Count, rules.Count, sessionId);
            return new ApiOkResponse(rules);
        }

        /// <summary>
        /// The journey's product class as a safe code: the class the sell key carries, or, for a key cached before the key
        /// carried it, the class read back from the fare type shown on the journey (a bundle label reads as none).
        /// </summary>
        private static string? JourneyProductClass(AirIndiaExpressJourneySellKey journey, FlightInfo[] group) =>
            journey.ProductClass != null
                ? AirIndiaExpressProductClasses.CodeOf(journey.ProductClass)
                : AirIndiaExpressProductClasses.CodeOfName(group.First(f => f != null).SegmentFareType);
    }
}
