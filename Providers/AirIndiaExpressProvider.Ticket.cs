using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using BCommerce.Shared.Models;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    public partial class AirIndiaExpressProvider
    {
        internal const string NoPnrToTicketMessage = "There is no Air India Express PNR to ticket.";

        /// <summary>
        /// Ticketing sends nothing (design doc §9): the commit ticketed the booking (an LCC PNR, as FlyDubai). One ticket per
        /// passenger, infants included, numbered with the PNR.
        /// </summary>
        public Task<ApiResponseHandler> Ticket(FlightItinerary itineraryDB, Dictionary<string, string> ticketData, object importResponse)
        {
            string? pnr = itineraryDB?.PNR?.Trim();
            if (string.IsNullOrEmpty(pnr) || itineraryDB!.Passenger == null)
            {
                _logger.LogWarning("AIX ticket: the itinerary has no PNR. SessionId={SessionId}", LogSessionId());
                return Task.FromResult<ApiResponseHandler>(new ApiErrorResponse(NoPnrToTicketMessage));
            }

            var tickets = AirIndiaExpressTicketMapper.Tickets(itineraryDB, pnr, (int)ProviderType);
            _logger.LogInformation("AIX ticketed from the PNR. PNR={PNR} Tickets={Tickets} SessionId={SessionId}", pnr, tickets.Length, LogSessionId());
            return Task.FromResult<ApiResponseHandler>(new ApiOkResponse(new TicketingResponse
            {
                PNR = pnr,
                Status = TicketingResponseStatus.Successful,
                BookingStatus = BookingResponseStatus.Successful,
                Tickets = tickets
            }));
        }
    }
}
