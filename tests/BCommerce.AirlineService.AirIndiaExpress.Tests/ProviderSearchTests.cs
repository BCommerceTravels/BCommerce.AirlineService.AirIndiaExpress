using System.Net;
using BCommerce.AirlineService.AirIndiaExpress.Providers;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class ProviderSearchTests
    {
        private const string BaseUrl = ProviderHarness.BaseUrl;
        private const string Password = ProviderHarness.Password;
        private const string Token = ProviderHarness.Token;
        private const string LoginOk = ProviderHarness.LoginOk;

        private readonly ProviderHarness _harness = new();

        private FakeHttpHandler _handler => _harness.Handler;

        private List<(string Bucket, string Path, string Content)> _archive => _harness.Archive;

        private AirIndiaExpressProvider Provider(Dictionary<string, string>? config = null, string? currency = "INR") => _harness.Provider(config, currency);

        [Fact]
        public async Task Search_logs_in_then_asks_availability_with_the_session_token()
        {
            _handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, DirectOneWay());

            var results = await Provider().GetSearchResults(OneWay());

            Assert.Equal(4995d, Assert.Single(results).TotalFare);
            Assert.Equal(new[] { BaseUrl + "/api/nsk/v1/token", BaseUrl + "/api/nsk/v4/availability/search/simple" }, _handler.Requests.Select(r => r.Uri));
            Assert.Null(_handler.Requests[0].Authorization);
            Assert.Equal(Token, _handler.Requests[1].Authorization);
            Assert.Contains("\"currencyCode\":\"INR\"", _handler.Requests[1].Body);
        }

        [Fact]
        public async Task Infants_are_priced_by_one_quote_per_direction()
        {
            _handler.Enqueue(HttpStatusCode.OK, LoginOk)
                .Enqueue(HttpStatusCode.OK, DirectOneWay())
                .Enqueue(HttpStatusCode.OK, InfantQuote(1));

            var result = Assert.Single(await Provider().GetSearchResults(OneWay(infants: 1)));

            Assert.EndsWith("/api/nsk/v2/bookings/quote", _handler.Requests[2].Uri);
            Assert.Equal(Token, _handler.Requests[2].Authorization);
            Assert.Contains("\"ssrCode\":\"INFT\"", _handler.Requests[2].Body);
            Assert.Equal(new[] { PassengerType.Adult, PassengerType.Infant }, result.FareBreakdown.Select(f => f.PassengerType));
            Assert.Equal(4995d + 1200d, result.TotalFare);
        }

        [Fact]
        public async Task A_failed_infant_quote_shows_no_result_rather_than_an_under_priced_one()
        {
            _handler.Enqueue(HttpStatusCode.OK, LoginOk)
                .Enqueue(HttpStatusCode.OK, DirectOneWay())
                .Enqueue(HttpStatusCode.BadRequest, "{\"errors\":[{\"code\":\"nsk:Ssr:NotAvailable\"}]}");

            Assert.Empty(await Provider().GetSearchResults(OneWay(infants: 1)));
        }

        public static IEnumerable<object[]> IncompleteSetups() => new[]
        {
            new object[] { new Dictionary<string, string> { ["UserName"] = "APIUSER", ["Password"] = Password }, "INR" },
            new object[] { new Dictionary<string, string> { ["DomainCode"] = "TOP", ["UserName"] = "APIUSER" }, "INR" },
            new object[] { new Dictionary<string, string> { ["DomainCode"] = "TOP", ["UserName"] = "APIUSER", ["Password"] = Password }, "" }
        };

        [Theory]
        [MemberData(nameof(IncompleteSetups))]
        public async Task An_incomplete_setup_sends_nothing(Dictionary<string, string> config, string currency)
        {
            Assert.Empty(await Provider(config, currency).GetSearchResults(OneWay()));
            Assert.Empty(_handler.Requests);
        }

        [Fact]
        public async Task A_request_AIX_cannot_serve_sends_nothing()
        {
            Assert.Empty(await Provider().GetSearchResults(OneWay(cabin: BCommerce.Shared.CabinClass.Business)));
            Assert.Empty(_handler.Requests);
        }

        [Fact]
        public async Task A_refused_login_stops_the_search()
        {
            _handler.Enqueue(HttpStatusCode.BadRequest, "{\"errors\":[{\"code\":\"nsk-server:AgentNotActive\"}]}");

            Assert.Empty(await Provider().GetSearchResults(OneWay()));
            Assert.Single(_handler.Requests);
        }

        [Theory]
        [InlineData(HttpStatusCode.InternalServerError, "{\"errors\":[{\"code\":\"nsk:Exception\"}]}")]
        [InlineData(HttpStatusCode.OK, "not json")]
        [InlineData(HttpStatusCode.OK, "{\"data\":null}")]
        [InlineData(HttpStatusCode.OK, "{\"data\":{\"results\":[],\"faresAvailable\":{}}}")]
        public async Task An_unusable_availability_answer_gives_no_result(HttpStatusCode status, string body)
        {
            _handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(status, body);

            Assert.Empty(await Provider().GetSearchResults(OneWay()));
        }

        [Fact]
        public async Task No_availability_answer_gives_no_result()
        {
            _handler.Enqueue(HttpStatusCode.OK, LoginOk).EnqueueFailure(new TaskCanceledException("deadline"));

            Assert.Empty(await Provider().GetSearchResults(OneWay()));
        }

        [Fact]
        public async Task Result_count_setting_keeps_the_cheapest()
        {
            var config = new Dictionary<string, string> { ["DomainCode"] = "TOP", ["UserName"] = "APIUSER", ["Password"] = Password, ["showresultcount"] = "1" };
            var twoJourneys = DirectOneWay().Replace("\"journeysAvailableByMarket\":{\"DEL|BOM\":[", "\"journeysAvailableByMarket\":{\"DEL|BOM\":[" + JourneyOnlyEc() + ",");
            _handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, twoJourneys);

            var results = await Provider(config).GetSearchResults(OneWay());

            Assert.Equal(4995d, Assert.Single(results).TotalFare);
        }

        [Fact]
        public async Task Archive_is_written_per_session_and_masked()
        {
            _handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, DirectOneWay());

            await Provider().GetSearchResults(OneWay());

            Assert.Equal(4, _archive.Count);
            Assert.All(_archive, entry =>
            {
                Assert.Equal("airlinelogs", entry.Bucket);
                Assert.StartsWith($"AirIndiaExpress/{DateTime.Now:dd-MMM-yyyy}/session-1/", entry.Path);
                Assert.DoesNotContain(Password, entry.Content);
                Assert.DoesNotContain(Token, entry.Content);
            });
            Assert.Contains(_archive, entry => entry.Path.Contains("/AvailabilityRequest_42_"));
            Assert.Contains("Authorization: ***", _archive.Single(entry => entry.Path.Contains("/AvailabilityRequest_")).Content);
        }

        [Fact]
        public async Task Other_operations_are_not_available_yet()
        {
            var provider = Provider();

            Assert.Equal(BCommerce.Shared.BookingSource.AirIndiaExpressIntl, provider.ProviderType);
            Assert.IsType<BCommerce.Shared.Infra.Handler.ApiErrorResponse>(await provider.GetFareOptions(new BCommerce.Shared.SearchResult()));
            Assert.Empty(_handler.Requests);
        }

        /// <summary>A second journey (316) with only the EC fare (5525).</summary>
        private static string JourneyOnlyEc() => System.Text.Json.JsonSerializer.Serialize(
            Journey("J316", new[] { Segment("316", "DEL", "BOM", Outbound.AddHours(12), 130) }, ("F-EC", 30)));
    }
}
