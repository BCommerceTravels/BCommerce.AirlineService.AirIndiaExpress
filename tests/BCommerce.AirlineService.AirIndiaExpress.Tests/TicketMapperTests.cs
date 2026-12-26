using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BookingTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    /// <summary>The fare rows saved with an AIX booking carry each segment's allowance (design doc §9).</summary>
    public class TicketMapperTests
    {
        [Fact]
        public void Each_segment_row_carries_that_segments_check_in_and_cabin_allowance()
        {
            var outbound = Segment("314", "DEL", "BOM");
            outbound.DefaultBaggage = "15 Kg";
            outbound.CarryOnBaggage = "7 Kg";
            var inbound = Segment("315", "BOM", "DEL", group: 1, segmentId: 2);
            inbound.DefaultBaggage = "20 Kg";
            inbound.CarryOnBaggage = "7 Kg";
            var itinerary = Itinerary(new[] { outbound, inbound }, Adult());

            var rows = AirIndiaExpressTicketMapper.PtcRows(itinerary, itinerary.Passenger[0]);

            Assert.Equal(new[] { ("DEL", "BOM", "15 Kg", "7 Kg"), ("BOM", "DEL", "20 Kg", "7 Kg") },
                rows.Select(r => (r.NVA, r.NVB, r.Baggage, r.CarryOnBaggage)));
        }

        [Fact]
        public void A_segment_without_an_allowance_gives_empty_values_never_null()
        {
            var itinerary = Itinerary(new[] { Segment("314", "DEL", "BOM") }, Infant());

            var row = Assert.Single(AirIndiaExpressTicketMapper.PtcRows(itinerary, itinerary.Passenger[0]));

            Assert.Equal(("INF", string.Empty, string.Empty), (row.PaxType, row.Baggage, row.CarryOnBaggage));
        }

        [Fact]
        public void An_itinerary_without_segments_gives_no_rows()
        {
            var itinerary = new FlightItinerary { Segments = null, Passenger = new[] { Adult() } };

            Assert.Empty(AirIndiaExpressTicketMapper.PtcRows(itinerary, itinerary.Passenger[0]));
        }
    }
}
