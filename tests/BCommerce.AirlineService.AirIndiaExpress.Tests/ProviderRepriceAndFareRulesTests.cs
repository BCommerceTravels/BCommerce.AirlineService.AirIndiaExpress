using System.Net;
using BCommerce.AirlineService.AirIndiaExpress.Providers;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class ProviderRepriceAndFareRulesTests
    {
        private static readonly DateTime OutboundDeparture = ProviderHarness.OutboundDeparture;
        private static readonly DateTime InboundDeparture = ProviderHarness.InboundDeparture;

        private readonly ProviderHarness _harness = new();

        private FakeHttpHandler Handler => _harness.Handler;

        private Task<(AirIndiaExpressProvider Provider, SearchResult Cached)> SearchedOneWay(int infants = 0) => _harness.SearchedOneWay(infants);

        private Task<(AirIndiaExpressProvider Provider, SearchResult Cached)> SearchedRoundTrip() => _harness.SearchedRoundTrip();

        private static string OutboundQuote(decimal baseFare = 4426, int infants = 0) => Quote("J314",
            new[] { QuoteSegment("314", "DEL", "BOM", OutboundDeparture, 130, Fare("EP", "Z", PaxFare("ADT", 1, baseFare, 343, 226))) },
            baseFare + 569 + infants * 1200, infants);

        [Fact]
        public async Task Reprice_quotes_the_cached_journey_and_keeps_its_identity()
        {
            var (provider, cached) = await SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote());

            var repriced = (SearchResult)Assert.IsType<ApiOkResponse>(await provider.RePrice(cached)).Result;

            var quote = Handler.Requests[3];
            Assert.EndsWith("/api/nsk/v2/bookings/quote", quote.Uri);
            Assert.Equal(ProviderHarness.Token, quote.Authorization);
            Assert.Contains("\"journeyKey\":\"J314\"", quote.Body);
            Assert.Contains("\"fareAvailabilityKey\":\"F-EP\"", quote.Body);
            Assert.DoesNotContain("ssrs", quote.Body);
            Assert.Equal((cached.FlightGuId, cached.JourneySellKey, 4995d), (repriced.FlightGuId, repriced.JourneySellKey, repriced.TotalFare));
            Assert.Same(cached.Request, repriced.Request);
            Assert.Equal((true, true, true), (repriced.IsBaggageIncluded, repriced.IsMealIncluded, repriced.IsSeatIncluded));
        }

        [Fact]
        public async Task A_new_supplier_price_is_returned_for_the_api_to_flag()
        {
            var (provider, cached) = await SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote(baseFare: 4626));

            var repriced = (SearchResult)Assert.IsType<ApiOkResponse>(await provider.RePrice(cached)).Result;

            Assert.Equal(5195d, repriced.TotalFare);
            Assert.Equal(5195m, repriced.Price.SupplierPrice);
        }

        [Fact]
        public async Task Infants_are_quoted_on_the_first_flight()
        {
            var (provider, cached) = await SearchedOneWay(infants: 1);
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote(infants: 1));

            var repriced = (SearchResult)Assert.IsType<ApiOkResponse>(await provider.RePrice(cached)).Result;

            // Search quoted the infant too; reprice then sells the journey for its baggage allowance, so take the last quote.
            var quote = Handler.Requests.Last(r => r.Uri.EndsWith("/api/nsk/v2/bookings/quote", StringComparison.Ordinal));
            Assert.Contains("\"ssrCode\":\"INFT\"", quote.Body);
            Assert.Contains("\"identifier\":\"314\"", quote.Body);
            Assert.Equal(4995d + 1200d, repriced.TotalFare);
        }

        [Fact]
        public async Task A_round_trip_is_quoted_journey_by_journey()
        {
            var (provider, cached) = await SearchedRoundTrip();
            var inboundQuote = Quote("J317", new[] { QuoteSegment("317", "BOM", "DEL", InboundDeparture, 130, Fare("EP", "Z", PaxFare("ADT", 1, 3500, 300, 200))) }, 4000);
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote()).Enqueue(HttpStatusCode.OK, inboundQuote);

            var repriced = (SearchResult)Assert.IsType<ApiOkResponse>(await provider.RePrice(cached)).Result;

            Assert.Contains("\"journeyKey\":\"J314\"", Handler.Requests[3].Body);
            Assert.Contains("\"journeyKey\":\"J317\"", Handler.Requests[4].Body);
            Assert.Equal(8995d, repriced.TotalFare);
            Assert.Equal(2, repriced.Flights.Length);
        }

        [Fact]
        public async Task A_refused_quote_asks_to_search_again()
        {
            var (provider, cached) = await SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.BadRequest, "{\"errors\":[{\"code\":\"nsk:Fare:NotAvailable\"}]}");

            var error = Assert.IsType<ApiErrorResponse>(await provider.RePrice(cached));

            Assert.Equal(AirIndiaExpressProvider.RepriceSearchAgainMessage, error.Error);
        }

        [Fact]
        public async Task A_quote_that_does_not_add_up_asks_to_search_again()
        {
            var (provider, cached) = await SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote().Replace("\"totalAmount\":4995", "\"totalAmount\":4000"));

            Assert.IsType<ApiErrorResponse>(await provider.RePrice(cached));
        }

        [Fact]
        public async Task A_refused_login_sends_no_quote()
        {
            var (provider, cached) = await SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.BadRequest, "{\"errors\":[{\"code\":\"nsk-server:AgentNotActive\"}]}");

            Assert.IsType<ApiErrorResponse>(await provider.RePrice(cached));
            Assert.Equal(3, Handler.Requests.Count);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not-a-key")]
        [InlineData("{\"v\":1,\"j\":[]}")]
        public async Task A_result_without_aix_keys_sends_nothing(string? sellKey)
        {
            var provider = _harness.Provider();
            var result = new SearchResult { Request = OneWay(), JourneySellKey = sellKey! };

            Assert.IsType<ApiErrorResponse>(await provider.RePrice(result));
            Assert.IsType<ApiErrorResponse>(await provider.GetFareRuleList(result));
            Assert.Empty(Handler.Requests);
        }

        [Fact]
        public async Task Fare_rules_are_read_per_journey_with_a_get_on_its_fare_key()
        {
            var (provider, cached) = await SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, "{\"data\":{\"fareRuleText\":\"Cancellation: INR 3000\"}}");

            var rules = (List<FareRule>)Assert.IsType<ApiOkResponse>(await provider.GetFareRuleList(cached)).Result;

            var call = Handler.Requests[3];
            Assert.Equal("GET", call.Method);
            Assert.EndsWith("/api/nsk/v1/fareRules/F-EP", call.Uri);
            Assert.Equal(ProviderHarness.Token, call.Authorization);
            var rule = Assert.Single(rules);
            Assert.Equal(("DEL", "BOM"), (rule.Origin, rule.Destination));
            Assert.Contains("Cancellation: INR 3000", rule.FareRuleDetail);
        }

        [Fact]
        public async Task Only_journeys_with_rule_text_get_a_rule()
        {
            var (provider, cached) = await SearchedRoundTrip();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk)
                .Enqueue(HttpStatusCode.OK, "{\"data\":{\"fareKey\":\"x\"}}")
                .Enqueue(HttpStatusCode.OK, "{\"data\":[\"Change: INR 2250\"]}");

            var rules = (List<FareRule>)Assert.IsType<ApiOkResponse>(await provider.GetFareRuleList(cached)).Result;

            Assert.Equal(("BOM", "DEL"), (Assert.Single(rules).Origin, rules[0].Destination));
        }

        [Theory]
        [InlineData(HttpStatusCode.OK, "{\"data\":{}}")]
        [InlineData(HttpStatusCode.OK, "{\"data\":null}")]
        [InlineData(HttpStatusCode.OK, "not json")]
        [InlineData(HttpStatusCode.NotFound, "{\"errors\":[{\"code\":\"nsk:FareRules:NotFound\"}]}")]
        public async Task No_rule_text_is_reported_as_not_available(HttpStatusCode status, string body)
        {
            var (provider, cached) = await SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(status, body);

            var error = Assert.IsType<ApiErrorResponse>(await provider.GetFareRuleList(cached));

            Assert.Equal(AirIndiaExpressProvider.FareRulesNotAvailableMessage, error.Error);
        }

        [Fact]
        public async Task The_archive_of_reprice_and_fare_rules_is_masked()
        {
            var (provider, cached) = await SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote())
                .Enqueue(HttpStatusCode.OK, ExtrasTestData.TripSell((ExtrasTestData.Adult1, "ADT")))
                .Enqueue(HttpStatusCode.OK, BaggageAllowanceTestData.Allowances((ExtrasTestData.Adult1, new[] { BaggageAllowanceTestData.Row("J314", ExtrasTestData.Adult1, "STND", 15) })))
                .Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, "{\"data\":\"Rule\"}");

            await provider.RePrice(cached);
            await provider.GetFareRuleList(cached);

            Assert.Contains(_harness.Archive, entry => entry.Path.Contains("/RepriceQuoteRequest_"));
            Assert.Contains(_harness.Archive, entry => entry.Path.Contains("/BaggageAllowancesResponse_"));
            Assert.Contains(_harness.Archive, entry => entry.Path.Contains("/FareRulesResponse_"));
            Assert.All(_harness.Archive, entry =>
            {
                Assert.DoesNotContain(ProviderHarness.Password, entry.Content);
                Assert.DoesNotContain(ProviderHarness.Token, entry.Content);
            });
        }
    }
}
