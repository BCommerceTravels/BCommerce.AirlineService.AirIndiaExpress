using System.Net;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BaggageAllowanceTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BundleTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ExtrasTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ProviderHarness;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    /// <summary>
    /// One login per flight session (design doc §4, owner 2026-12-29): search keeps its token with each fare, the later
    /// steps use it, a step that sells clears the kept draft first, and a token that does not serve gets one new login.
    /// </summary>
    public class ProviderKeptSessionTests
    {
        private const int SearchRequests = 2;
        private const string NewToken = "eyJuZXctc2Vzc2lvbiJ9";
        private const string NewLoginOk = "{\"data\":{\"token\":\"" + NewToken + "\",\"idleTimeoutInMinutes\":15}}";
        private const string Cleared = "{\"data\":null}";
        private const string SessionExpired = "{\"errors\":[{\"code\":\"nsk-server:SessionTokenExpired\"}]}";
        private const string RuleText = "{\"data\":{\"name\":\"EP\",\"data\":\"Cancellation: INR 3000\"}}";

        private const string Token_ = "POST /api/nsk/v1/token";
        private const string Clear = "DELETE /api/nsk/v1/booking/journeys";
        private const string Sell = "POST /api/nsk/v4/trip/sell";
        private const string Bundles = "POST /api/nsk/v1/booking/bundle/availability";
        private const string Quote_ = "POST /api/nsk/v2/bookings/quote";
        private const string Allowances_ = "GET /api/nsk/v1/booking/baggageAllowances";
        private const string Rules = "POST /api/nsk/v1/resources/settings";

        private readonly ProviderHarness _harness = new();

        private FakeHttpHandler Handler => _harness.Handler;

        private static string OutboundQuote() => Quote("J314",
            new[] { QuoteSegment("314", "DEL", "BOM", OutboundDeparture, 130, Fare("EP", "Z", PaxFare("ADT", 1, 4426, 343, 226))) }, 4995);

        private static string OneWaySsrs() => SsrAvailability(
            new[] { JourneySsrs("J314", Offer("PBAB", 3, "+ 5 kg Check-in Baggage", null, (Adult1, 2000m))) },
            new[] { LegSsrs("314", "DEL", "BOM", Offer("SICB", 2, "Sandwich + Coffee", 1500, (Adult1, 350m))) });

        private List<string> PathsAfterSearch() => Handler.Requests.Skip(SearchRequests).Select(r => $"{r.Method} {new Uri(r.Uri).AbsolutePath}").ToList();

        private IEnumerable<RecordedRequest> RequestsAfterSearch() => Handler.Requests.Skip(SearchRequests);

        private static SearchResult Repriced(ApiResponseHandler response) => (SearchResult)Assert.IsType<ApiOkResponse>(response).Result;

        private static List<SearchResult> Tiers(ApiResponseHandler response) => (List<SearchResult>)Assert.IsType<ApiOkResponse>(response).Result;

        [Fact]
        public async Task Search_keeps_its_token_with_every_fare()
        {
            var (_, cached) = await _harness.SearchedOneWay(keepToken: true);

            Assert.Equal(Token, cached.JSessionId);
            Assert.Single(Handler.Requests, r => r.Uri.EndsWith("/api/nsk/v1/token", StringComparison.Ordinal));
        }

        [Fact]
        public async Task Fare_rules_use_the_kept_token_without_a_login()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.OK, RuleText);

            var rules = (List<FareRule>)Assert.IsType<ApiOkResponse>(await provider.GetFareRuleList(cached)).Result;

            Assert.Equal(new[] { Rules }, PathsAfterSearch());
            Assert.Equal(Token, Handler.Requests[^1].Authorization);
            Assert.Contains("Cancellation: INR 3000", Assert.Single(rules).FareRuleDetail);
        }

        [Fact]
        public async Task An_expired_kept_token_gets_one_new_login_and_the_step_runs_again()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.Unauthorized, SessionExpired).Enqueue(HttpStatusCode.Created, NewLoginOk).Enqueue(HttpStatusCode.OK, RuleText);

            Assert.IsType<ApiOkResponse>(await provider.GetFareRuleList(cached));

            Assert.Equal(new[] { Rules, Token_, Rules }, PathsAfterSearch());
            Assert.Equal(new[] { Token, null, NewToken }, RequestsAfterSearch().Select(r => r.Authorization));
        }

        [Fact]
        public async Task When_the_new_login_also_fails_the_step_fails_as_before()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.Unauthorized, SessionExpired).Enqueue(HttpStatusCode.ServiceUnavailable, "{}");

            var response = Assert.IsType<ApiErrorResponse>(await provider.GetFareRuleList(cached));

            Assert.Equal(new[] { Rules, Token_ }, PathsAfterSearch());
            Assert.Equal(AirIndiaExpress.Providers.AirIndiaExpressProvider.FareRulesNotAvailableMessage, response.Error);
        }

        [Fact]
        public async Task Reprice_clears_the_kept_draft_before_its_sale_and_keeps_the_token_with_the_fare()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.OK, Cleared).Enqueue(HttpStatusCode.OK, OutboundQuote())
                .Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT")))
                .Enqueue(HttpStatusCode.OK, Allowances((Adult1, new[] { Row("J314", Adult1, "STND", 15) })));

            var repriced = Repriced(await provider.RePrice(cached));

            Assert.Equal(new[] { Clear, Quote_, Sell, Allowances_ }, PathsAfterSearch());
            Assert.All(RequestsAfterSearch(), r => Assert.Equal(Token, r.Authorization));
            Assert.Equal("{}", Handler.Requests[SearchRequests].Body);
            Assert.Equal(Token, repriced.JSessionId);
            Assert.Equal("15 Kg", repriced.BaggageIncludedInFare);
        }

        /// <summary>A draft with nothing to clear: 404, or 400 NoBookingInState as AIX staging answers (2026-12-29, session 960bc394).</summary>
        [Theory]
        [InlineData(HttpStatusCode.NotFound)]
        [InlineData(HttpStatusCode.BadRequest)]
        public async Task A_draft_with_nothing_to_clear_counts_as_cleared(HttpStatusCode status)
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(status, "{\"errors\":[{\"code\":\"nsk:Booking:NoBookingInState\"}],\"data\":null}").Enqueue(HttpStatusCode.OK, OutboundQuote());

            var repriced = Repriced(await provider.RePrice(cached));

            Assert.Equal(Clear, PathsAfterSearch()[0]);
            Assert.DoesNotContain(Token_, PathsAfterSearch());
            Assert.Equal(Token, repriced.JSessionId);
        }

        [Fact]
        public async Task A_clear_refused_for_another_reason_logs_in_again()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.BadRequest, "{\"errors\":[{\"code\":\"nsk:Booking:JourneyLocked\"}],\"data\":null}")
                .Enqueue(HttpStatusCode.Created, NewLoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote());

            var repriced = Repriced(await provider.RePrice(cached));

            Assert.Contains(Token_, PathsAfterSearch());
            Assert.NotEqual(Token, repriced.JSessionId);
        }

        [Fact]
        public async Task A_refused_clear_logs_in_again_and_the_fare_carries_the_new_token()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.Unauthorized, SessionExpired).Enqueue(HttpStatusCode.Created, NewLoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote());

            var repriced = Repriced(await provider.RePrice(cached));

            // A fresh login's draft is empty: no clear on it.
            Assert.Equal(new[] { Clear, Token_, Quote_ }, PathsAfterSearch().Take(3));
            Assert.Single(PathsAfterSearch(), p => p == Clear);
            Assert.Equal(NewToken, repriced.JSessionId);
            Assert.Equal(4995d, repriced.TotalFare);
        }

        [Fact]
        public async Task A_reprice_that_fails_on_both_sessions_asks_to_search_again()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.OK, Cleared).Enqueue(HttpStatusCode.BadRequest, "{}")
                .Enqueue(HttpStatusCode.Created, NewLoginOk).Enqueue(HttpStatusCode.BadRequest, "{}");

            var response = Assert.IsType<ApiErrorResponse>(await provider.RePrice(cached));

            Assert.Equal(new[] { Clear, Quote_, Token_, Quote_ }, PathsAfterSearch());
            Assert.Equal(AirIndiaExpress.Providers.AirIndiaExpressProvider.RepriceSearchAgainMessage, response.Error);
        }

        [Fact]
        public async Task Fare_offers_clear_and_sell_on_the_kept_token_and_every_tier_carries_it()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.OK, Cleared).Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT")))
                .Enqueue(HttpStatusCode.OK, BundleAvailability(NoBundle("J314"), XtraPack("J314")));

            var tiers = Tiers(await provider.GetFareOptions(cached));

            Assert.Equal(new[] { Clear, Sell, Bundles }, PathsAfterSearch());
            Assert.All(RequestsAfterSearch(), r => Assert.Equal(Token, r.Authorization));
            Assert.NotEmpty(tiers);
            Assert.All(tiers, tier => Assert.Equal(Token, tier.JSessionId));
        }

        [Fact]
        public async Task Fare_offers_on_an_expired_token_log_in_again_and_the_tiers_carry_the_new_token()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.OK, Cleared).Enqueue(HttpStatusCode.Unauthorized, SessionExpired)
                .Enqueue(HttpStatusCode.Created, NewLoginOk).Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT")))
                .Enqueue(HttpStatusCode.OK, BundleAvailability(XtraPack("J314")));

            var tiers = Tiers(await provider.GetFareOptions(cached));

            Assert.Equal(new[] { Clear, Sell, Token_, Sell, Bundles }, PathsAfterSearch());
            Assert.All(tiers, tier => Assert.Equal(NewToken, tier.JSessionId));
        }

        [Fact]
        public async Task Extras_keep_their_own_login_even_when_the_fare_has_a_kept_token()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.Created, NewLoginOk).Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT"))).Enqueue(HttpStatusCode.OK, OneWaySsrs());

            Assert.IsType<ApiOkResponse>(await provider.GetBaggageDetails(cached));

            Assert.Equal(Token_, PathsAfterSearch()[0]);
            Assert.DoesNotContain(Clear, PathsAfterSearch());
            Assert.All(RequestsAfterSearch().Skip(1), r => Assert.Equal(NewToken, r.Authorization));
        }

        [Fact]
        public async Task A_fare_cached_without_a_token_logs_in_as_before()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.Created, NewLoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote());

            var repriced = Repriced(await provider.RePrice(cached));

            Assert.Equal(new[] { Token_, Quote_ }, PathsAfterSearch().Take(2));
            Assert.DoesNotContain(Clear, PathsAfterSearch());
            Assert.Equal(NewToken, repriced.JSessionId);
        }

        [Fact]
        public async Task The_kept_token_never_reaches_the_archive()
        {
            var (provider, cached) = await _harness.SearchedOneWay(keepToken: true);
            Handler.Enqueue(HttpStatusCode.OK, Cleared).Enqueue(HttpStatusCode.OK, OutboundQuote());

            await provider.RePrice(cached);

            Assert.Contains(_harness.Archive, entry => entry.Path.Contains("ClearJourneysRequest", StringComparison.Ordinal));
            Assert.All(_harness.Archive, entry => Assert.DoesNotContain(Token, entry.Content));
        }
    }
}
