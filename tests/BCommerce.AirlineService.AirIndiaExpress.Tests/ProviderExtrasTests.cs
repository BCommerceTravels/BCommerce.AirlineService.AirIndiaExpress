using System.Net;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.AirlineService.AirIndiaExpress.Providers;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using BCommerce.Shared.Models;
using Microsoft.Extensions.Caching.Memory;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ExtrasTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class ProviderExtrasTests
    {
        private const int SearchRequests = 2;

        private readonly ProviderHarness _harness = new();

        private FakeHttpHandler Handler => _harness.Handler;

        private static string OneWaySsrs() => SsrAvailability(
            new[] { JourneySsrs("J314", Offer("PBAB", 3, "+ 5 kg Check-in Baggage", null, (Adult1, 2000m))) },
            new[] { LegSsrs("314", "DEL", "BOM", Offer("SICB", 2, "Sandwich + Coffee", 1500, (Adult1, 350m))) },
            new[] { SegmentSsrs("314", "DEL", "BOM", Offer("WCHR", 0, "Wheelchair Unable to walk long distance", null, (Adult1, 0m))) });

        private const string SsrAvailabilityPath = "/api/nsk/v2/booking/ssrs/availability";

        private int SsrReads() => Handler.Requests.Count(r => r.Uri.EndsWith(SsrAvailabilityPath, StringComparison.Ordinal));

        private static MemoryCache SharedCache() => new(new MemoryCacheOptions());

        private static List<T> Rows<T>(ApiResponseHandler answer) => (List<T>)Assert.IsType<ApiOkResponse>(answer).Result;

        private static string OneWaySeatMap(string origin = "DEL", string destination = "BOM") => SeatMap(SeatMapEntry(origin, destination,
            new[] { Unit("1A", 21, properties: new[] { "WINDOW" }), Unit("12A", 26, properties: new[] { "EXITROW" }) },
            SameFees(new[] { Adult1 }, new Dictionary<int, object[]> { [21] = SeatFee(381, 10), [26] = SeatFee(190, 5) })));

        private void EnqueueSold() => Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT")));

        [Fact]
        public async Task Baggage_logs_in_sells_the_cached_journey_then_reads_ssr_availability()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySsrs());

            var rows = (List<BaggageResponse>)Assert.IsType<ApiOkResponse>(await provider.GetBaggageDetails(cached)).Result;

            Assert.Equal(SearchRequests + 3, Handler.Requests.Count);
            var sell = Handler.Requests[SearchRequests + 1];
            Assert.EndsWith("/api/nsk/v4/trip/sell", sell.Uri);
            Assert.Equal(ProviderHarness.Token, sell.Authorization);
            Assert.Contains("\"journeyKey\":\"J314\"", sell.Body);
            Assert.Contains("\"fareAvailabilityKey\":\"F-EP\"", sell.Body);
            Assert.Contains("\"inventoryControl\":\"HoldSpace\"", sell.Body);
            Assert.Contains("\"preventOverlap\":true", sell.Body);
            Assert.Contains("\"type\":\"ADT\",\"count\":1", sell.Body);
            Assert.DoesNotContain("infantCount", sell.Body);
            var ssrs = Handler.Requests[SearchRequests + 2];
            Assert.EndsWith("/api/nsk/v2/booking/ssrs/availability", ssrs.Uri);
            Assert.Contains("\"identifier\":\"314\"", ssrs.Body);
            Assert.Contains("\"departureDate\":\"2026-04-14\"", ssrs.Body);
            Assert.Contains($"\"passengerKeys\":[\"{Adult1}\"]", ssrs.Body);
            var bag = Assert.Single(rows);
            Assert.Equal(("PBAB", 2000m, 1, "INR"), (bag.BaggageCode, bag.BaggageCharge, bag.SegmentId, bag.CurrencyCode));
        }

        [Fact]
        public async Task Meals_are_read_the_same_way()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySsrs());

            var rows = (List<MealResponse>)Assert.IsType<ApiOkResponse>(await provider.GetMealDetails(cached)).Result;

            var meal = Assert.Single(rows);
            Assert.Equal(("SICB", 350m, 1), (meal.MealCode, meal.MealCharge, meal.SegmentId));
            Assert.EndsWith("/api/nsk/v2/booking/ssrs/availability", Handler.Requests[^1].Uri);
        }

        [Fact]
        public async Task The_seat_map_is_read_for_the_journey_holding_the_segment()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySeatMap());

            var seats = (SeatAvailabilityResp)Assert.IsType<ApiOkResponse>(await provider.GetSeatAvailableSSR(cached, "DEL", "BOM", new SeatAvailabilityResp(), string.Empty)).Result;

            var call = Handler.Requests[^1];
            Assert.Equal("GET", call.Method);
            Assert.EndsWith("/api/nsk/v3/booking/seatmaps/journey/J314?IncludePropertyLookup=true", call.Uri);
            Assert.Equal(ProviderHarness.Token, call.Authorization);
            var segment = Assert.Single(seats.SegmentSeat);
            Assert.Equal(("DEL", "BOM", "314"), (segment.Origin, segment.Destination, segment.FlightNo));
            var window = Assert.Single(segment.SeatInfoDetails, s => s.SeatNo == "1A");
            Assert.Equal((true, 401m), (window.Available, window.Price));
            Assert.True(Assert.Single(segment.SeatInfoDetails, s => s.SeatNo == "12A").Available);
        }

        [Fact]
        public async Task The_return_segments_seat_map_uses_the_return_journey()
        {
            var (provider, cached) = await _harness.SearchedRoundTrip();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySeatMap("BOM", "DEL"));

            var seats = (SeatAvailabilityResp)Assert.IsType<ApiOkResponse>(await provider.GetSeatAvailableSSR(cached, "BOM", "DEL", new SeatAvailabilityResp(), string.Empty)).Result;

            Assert.Contains("/seatmaps/journey/J317?", Handler.Requests[^1].Uri);
            Assert.Contains("\"journeyKey\":\"J314\"", Handler.Requests[^2].Body);
            Assert.Contains("\"journeyKey\":\"J317\"", Handler.Requests[^2].Body);
            Assert.Equal("317", Assert.Single(seats.SegmentSeat).FlightNo);
        }

        [Fact]
        public async Task With_an_infant_the_sale_holds_only_seated_passengers_and_exit_rows_close()
        {
            var (provider, cached) = await _harness.SearchedOneWay(infants: 1);
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySeatMap());

            var seats = (SeatAvailabilityResp)Assert.IsType<ApiOkResponse>(await provider.GetSeatAvailableSSR(cached, "DEL", "BOM", new SeatAvailabilityResp(), string.Empty)).Result;

            // The infant is never sold (AIX refuses an INF passenger type for the agent); exit rows still close for it.
            Assert.DoesNotContain("infant", Handler.Requests[^2].Body, StringComparison.OrdinalIgnoreCase);
            var segment = Assert.Single(seats.SegmentSeat);
            Assert.False(Assert.Single(segment.SeatInfoDetails, s => s.SeatNo == "12A").Available);
            Assert.True(Assert.Single(segment.SeatInfoDetails, s => s.SeatNo == "1A").Available);
        }

        [Fact]
        public async Task A_result_without_aix_keys_sends_nothing()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            cached.JourneySellKey = "not-an-aix-key";

            Assert.Equal(AirIndiaExpressProvider.BaggageNotAvailableMessage, ErrorOf(await provider.GetBaggageDetails(cached)));
            Assert.Equal(AirIndiaExpressProvider.MealsNotAvailableMessage, ErrorOf(await provider.GetMealDetails(cached)));
            Assert.Equal(AirIndiaExpressProvider.SeatsNotAvailableMessage, ErrorOf(await provider.GetSeatAvailableSSR(cached, "DEL", "BOM", new SeatAvailabilityResp(), string.Empty)));
            Assert.Equal(AirIndiaExpressProvider.BaggageNotAvailableMessage, ErrorOf(await provider.GetBaggageDetails(null!)));
            Assert.Equal(SearchRequests, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_segment_not_in_the_result_sends_nothing()
        {
            var (provider, cached) = await _harness.SearchedOneWay();

            var answer = await provider.GetSeatAvailableSSR(cached, "BOM", "BLR", new SeatAvailabilityResp(), string.Empty);

            Assert.Equal(AirIndiaExpressProvider.SeatsNotAvailableMessage, ErrorOf(answer));
            Assert.Equal(SearchRequests, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_refused_trip_sell_stops_before_the_extras_call()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk)
                .Enqueue(HttpStatusCode.BadRequest, "{\"errors\":[{\"code\":\"nsk-server:JourneyNotAvailable\"}],\"data\":null}");

            Assert.Equal(AirIndiaExpressProvider.BaggageNotAvailableMessage, ErrorOf(await provider.GetBaggageDetails(cached)));
            Assert.Equal(SearchRequests + 2, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_sale_holding_other_passengers_stops_before_the_extras_call()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT"), (Adult2, "ADT")));

            Assert.Equal(AirIndiaExpressProvider.MealsNotAvailableMessage, ErrorOf(await provider.GetMealDetails(cached)));
            Assert.Equal(SearchRequests + 2, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_failed_login_sends_no_sale()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.Unauthorized, "{\"errors\":[{\"code\":\"nsk:Credentials:Failed\"}],\"data\":null}");

            Assert.Equal(AirIndiaExpressProvider.SeatsNotAvailableMessage, ErrorOf(await provider.GetSeatAvailableSSR(cached, "DEL", "BOM", new SeatAvailabilityResp(), string.Empty)));
            Assert.Equal(SearchRequests + 1, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_refused_ssr_availability_or_seat_map_is_an_error()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.InternalServerError, "{\"errors\":[{\"code\":\"x\"}],\"data\":null}");
            EnqueueSold();
            Handler.EnqueueFailure(new HttpRequestException("reset"));
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySeatMap("BOM", "BLR"));

            Assert.Equal(AirIndiaExpressProvider.BaggageNotAvailableMessage, ErrorOf(await provider.GetBaggageDetails(cached)));
            Assert.Equal(AirIndiaExpressProvider.SeatsNotAvailableMessage, ErrorOf(await provider.GetSeatAvailableSSR(cached, "DEL", "BOM", new SeatAvailabilityResp(), string.Empty)));
            Assert.Equal(AirIndiaExpressProvider.SeatsNotAvailableMessage, ErrorOf(await provider.GetSeatAvailableSSR(cached, "DEL", "BOM", new SeatAvailabilityResp(), string.Empty)));
        }

        [Fact]
        public async Task The_extras_calls_are_archived_without_the_token()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySsrs());

            await provider.GetBaggageDetails(cached);

            Assert.Contains(_harness.Archive, a => a.Path.Contains("/TripSellRequest_"));
            Assert.Contains(_harness.Archive, a => a.Path.Contains("/SsrAvailabilityResponse_"));
            Assert.All(_harness.Archive, a => Assert.DoesNotContain(ProviderHarness.Token, a.Content));
        }

        [Fact]
        public async Task GetBaggageFare_and_a_BookSSR_without_a_confirmed_fare_send_nothing()
        {
            var provider = _harness.Provider();

            var fare = Assert.IsType<ApiOkResponse>(await provider.GetBaggageFare(new SearchResult(), Array.Empty<string>(), new List<string>(), string.Empty, string.Empty, new Dictionary<string, decimal>()));

            Assert.Empty((string[])fare.Result);
            Assert.IsType<ApiErrorResponse>(await provider.BookSSR(new FlightItinerary(), new SearchResult()));
            Assert.IsType<ApiErrorResponse>(await provider.BookSSR(null!, new SearchResult()));
            Assert.Empty(Handler.Requests);
        }

        private static string? ErrorOf(ApiResponseHandler answer) => Assert.IsType<ApiErrorResponse>(answer).Error;

        [Fact]
        public async Task Special_requests_come_from_the_segment_ssrs_by_passenger()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySsrs());

            var row = Assert.Single(Rows<AirIndiaExpressSpecialService>(await provider.GetSpecialServiceDetails(cached)));

            Assert.Equal(("WCHR", "Wheelchair Unable to walk long distance", 0m, "INR", 1, "ADT", 1),
                (row.SsrCode, row.Description, row.Price, row.CurrencyCode, row.SegmentId, row.PassengerType, row.PassengerNumber));
        }

        [Fact]
        public async Task Baggage_meals_and_special_requests_share_one_ssr_availability_read()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySsrs());

            Assert.Single(Rows<BaggageResponse>(await provider.GetBaggageDetails(cached)));
            Assert.Single(Rows<MealResponse>(await provider.GetMealDetails(cached)));
            Assert.Single(Rows<AirIndiaExpressSpecialService>(await provider.GetSpecialServiceDetails(cached)));

            Assert.Equal(SearchRequests + 3, Handler.Requests.Count);
            Assert.Equal(1, SsrReads());
        }

        [Fact]
        public async Task Baggage_and_meals_asked_together_wait_for_one_read_across_providers_on_one_cache()
        {
            var cache = SharedCache();
            var (_, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySsrs());

            var answers = await Task.WhenAll(
                Task.Run(() => _harness.Provider(cache: cache).GetBaggageDetails(cached)),
                Task.Run(() => _harness.Provider(cache: cache).GetMealDetails(cached)));

            Assert.All(answers, a => Assert.IsType<ApiOkResponse>(a));
            Assert.Equal(1, SsrReads());
        }

        [Fact]
        public async Task A_failed_read_is_not_kept_and_the_next_call_reads_again()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.InternalServerError, "{\"errors\":[{\"code\":\"x\"}],\"data\":null}");
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, OneWaySsrs());

            Assert.Equal(AirIndiaExpressProvider.MealsNotAvailableMessage, ErrorOf(await provider.GetMealDetails(cached)));
            Assert.IsType<ApiOkResponse>(await provider.GetMealDetails(cached));
            Assert.Equal(2, SsrReads());
        }

        [Fact]
        public async Task Another_result_or_another_account_does_not_reuse_the_answer()
        {
            var cache = SharedCache();
            var (_, cached) = await _harness.SearchedOneWay();
            for (int i = 0; i < 3; i++)
            {
                EnqueueSold();
                Handler.Enqueue(HttpStatusCode.OK, OneWaySsrs());
            }

            await _harness.Provider(cache: cache).GetMealDetails(cached);
            cached.FlightGuId = Guid.NewGuid().ToString();
            await _harness.Provider(cache: cache).GetMealDetails(cached);
            var otherAccount = new Dictionary<string, string> { ["DomainCode"] = "TOP", ["UserName"] = "OTHERUSER", ["Password"] = ProviderHarness.Password };
            await _harness.Provider(otherAccount, cache: cache).GetMealDetails(cached);

            Assert.Equal(3, SsrReads());
        }
    }
}
