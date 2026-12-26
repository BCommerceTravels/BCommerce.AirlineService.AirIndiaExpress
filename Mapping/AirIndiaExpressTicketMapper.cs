using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.Shared;
using BCommerce.Shared.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>The tickets and fare rows of a committed AIX booking (design doc §9): the PNR is every passenger's ticket.</summary>
    internal static class AirIndiaExpressTicketMapper
    {
        internal const string TicketedStatus = "Ticketed";
        internal const string InfantType = "INF";

        internal static Ticket[] Tickets(FlightItinerary itinerary, string pnr, int supplierId) =>
            itinerary.Passenger.Where(p => p != null).Select(p => new Ticket
            {
                CreatedBy = itinerary.CreatedBy,
                CreatedOn = DateTime.Now,
                IssueDate = DateTime.Now,
                LastModifiedBy = itinerary.CreatedBy,
                ETicket = true,
                FlightId = itinerary.FlightId,
                PaxId = p.PaxId,
                PaxFirstName = p.FirstName,
                PaxLastName = p.LastName,
                PaxType = p.Type,
                Title = p.Title,
                Price = p.Price,
                Status = TicketedStatus,
                TicketNumber = pnr,
                ValidatingAriline = string.IsNullOrWhiteSpace(itinerary.ValidatingAirlineCode) ? AirIndiaExpressConstants.CarrierCode : itinerary.ValidatingAirlineCode,
                SupplierId = supplierId,
                PtcDetail = PtcRows(itinerary, p)
            }).ToArray();

        /// <summary>
        /// One fare row per segment (never null: the API's booking save adds every ticket's rows), with the segment's check-in and
        /// cabin allowance as repriced (baggageAllowances), so the saved booking shows them.
        /// </summary>
        internal static List<SegmentPTCDetail> PtcRows(FlightItinerary itinerary, FlightPassenger passenger) =>
            (itinerary.Segments ?? Array.Empty<FlightInfo>()).Where(s => s != null).Select(s => new SegmentPTCDetail
            {
                SegmentId = s.SegmentId,
                PaxType = PaxType(passenger.Type),
                FareBasis = string.Empty,
                NVA = s.Origin?.AirportCode ?? string.Empty,
                NVB = s.Destination?.AirportCode ?? string.Empty,
                Baggage = s.DefaultBaggage ?? string.Empty,
                CarryOnBaggage = s.CarryOnBaggage ?? string.Empty
            }).ToList();

        private static string PaxType(PassengerType type) => type switch
        {
            PassengerType.Child => AirIndiaExpressSearchRequestMapper.ChildType,
            PassengerType.Infant => InfantType,
            _ => AirIndiaExpressSearchRequestMapper.AdultType
        };
    }
}
