using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using BCommerce.Shared.Models;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    /// <summary>
    /// Booking (design doc §9): one fresh session sells the repriced journeys, adds the contact, passengers, infants and
    /// chosen extras, checks AIX's balance against the confirmed total, pays it from the agency deposit and commits.
    /// Every answer before the commit proves nothing was booked (a plain refusal: the API refunds); a commit whose outcome
    /// is not proven throws <see cref="AirIndiaExpressBookingOutcomeUnknownException"/> (the API keeps the money held).
    /// No step is ever cancelled by the client: CancellationToken.None, each step with its own deadline.
    /// </summary>
    public partial class AirIndiaExpressProvider
    {
        internal const string HoldNotAvailableMessage = "Hold is not available for Air India Express.";
        internal const string BookingNotSentMessage = "Air India Express could not be reached to book this fare. Please try again.";
        internal const string FareNotHeldMessage = "Air India Express could not hold this fare. Please search again.";
        internal const string PriceChangedMessage = "The price changed at Air India Express. Please search again.";
        internal const string PaymentRefusedMessage = "Air India Express did not accept the payment from the agency account. Please check the account with Air India Express.";
        internal const string CommitRefusedMessage = "Air India Express did not confirm the booking. Nothing was booked.";
        internal const string ExtrasNotCheckedMessage = "The chosen extras could not be checked with Air India Express. Please try again.";

        private const string BookingOperation = "booking";

        /// <summary>dotREZ booking status of a confirmed booking.</summary>
        private const int ConfirmedStatus = 2;

        private const decimal PriceTolerance = 0.01m;

        /// <summary>A booking in progress: its session, plan, sold passenger keys and what the extras cost.</summary>
        private sealed record BookingRun(DotRezSession Session, BookingPlan Plan, FlightItinerary Itinerary, string SessionId)
        {
            internal List<string> Keys { get; set; } = new();

            internal decimal ExtrasTotal { get; set; }

            /// <summary>AIX marks a sold segment international: passports are required and sent.</summary>
            internal bool International { get; set; }

            internal string BaseUrl => Session.Account.BaseUrl;
        }

        public async Task<ApiResponseHandler> Booking(FlightItinerary itinerary, string TransactionIdentifier, SessionData sessionData)
        {
            string sessionId = LogSessionId();
            if (itinerary?.IsHold == true)
            {
                return NotBooked(HoldNotAvailableMessage, "a hold was asked", sessionId);
            }

            string? accountNumber = null;
            providerSessionData?.SuppConfigList?.TryGetValue(AirIndiaExpressConstants.AccountNumberConfigKey, out accountNumber);
            var plan = AirIndiaExpressBookingPlanner.Plan(itinerary, TransactionIdentifier, accountNumber, out var problem);
            if (plan == null)
            {
                return NotBooked(problem, "the itinerary was not booked", sessionId);
            }

            var session = await OpenSessionAsync(BookingOperation, sessionId, CancellationToken.None).ConfigureAwait(false);
            if (session == null)
            {
                return NotBooked(BookingNotSentMessage, "no session", sessionId);
            }

            if (plan.Key.Currency != null && !string.Equals(plan.Key.Currency, session.Settings.Currency, StringComparison.OrdinalIgnoreCase))
            {
                return NotBooked(PriceChangedMessage, "the supplier currency changed since reprice", sessionId);
            }

            var run = new BookingRun(session, plan, itinerary!, sessionId);
            var prepared = await PrepareAsync(run).ConfigureAwait(false);
            if (prepared.Problem != null)
            {
                return NotBooked(prepared.Problem, "a step before payment was refused", sessionId);
            }

            var payment = await session.Client.AddPaymentAsync(run.BaseUrl, session.Session,
                AirIndiaExpressBookingRequests.Payment(prepared.BalanceDue, plan.AccountNumber, session.Settings.Currency), sessionId).ConfigureAwait(false);
            if (!payment.Succeeded)
            {
                // The payment is taken by the commit (spec §5), so an unanswered payment step still booked and paid nothing.
                return NotBooked(PaymentRefusedMessage, $"payment step {payment.StatusCode} {payment.ErrorCode}", sessionId);
            }

            return await CommitAsync(run, prepared.BalanceDue).ConfigureAwait(false);
        }

        /// <summary>Steps 2–7: sale (with any bundles), contacts, passengers, infants, passports (international), extras, then the balance check. Nothing is paid.</summary>
        private async Task<(decimal BalanceDue, string? Problem)> PrepareAsync(BookingRun run)
        {
            var problem = await SellAsync(run).ConfigureAwait(false)
                ?? await SellBundlesAsync(run).ConfigureAwait(false)
                ?? await AddContactsAsync(run).ConfigureAwait(false)
                ?? await AddPassengersAsync(run).ConfigureAwait(false)
                ?? await AddPassportsAsync(run).ConfigureAwait(false)
                ?? await SellSsrsAsync(run).ConfigureAwait(false)
                ?? await AssignSeatsAsync(run).ConfigureAwait(false);
            if (problem != null)
            {
                return (0, problem);
            }

            var state = await run.Session.Client.GetBookingAsync(run.BaseUrl, run.Session.Session, AirIndiaExpressClient.BookingInStateOperation, run.SessionId).ConfigureAwait(false);
            decimal expected = run.Plan.Key.Total!.Value + run.ExtrasTotal;
            if (state?.Breakdown?.BalanceDue is not { } balance || Math.Abs(balance - expected) > PriceTolerance)
            {
                _logger.LogWarning("AIX booking: the balance due is not the confirmed total. BalanceDue={BalanceDue} Expected={Expected} Fare={Fare} Extras={Extras} SessionId={SessionId}",
                    state?.Breakdown?.BalanceDue, expected, run.Plan.Key.Total, run.ExtrasTotal, run.SessionId);
                return (0, PriceChangedMessage);
            }

            return (balance, null);
        }

        private async Task<string?> SellAsync(BookingRun run)
        {
            var sale = AirIndiaExpressTripSell.BuildRequest(run.Plan, run.Session.Settings);
            var booking = await run.Session.Client.TripSellAsync(run.BaseUrl, run.Session.Session, sale, run.SessionId, CancellationToken.None).ConfigureAwait(false);
            var keys = AirIndiaExpressTripSell.SeatedKeys(booking, run.Plan);
            if (keys == null)
            {
                return FareNotHeldMessage;
            }

            run.Keys = keys;
            run.International = AirIndiaExpressTripSell.IsInternational(booking);

            // Before any passenger data is sent: an international trip without every passport is not booked.
            return run.International && run.Plan.PassportProblem.Length > 0 ? run.Plan.PassportProblem : null;
        }

        private async Task<string?> AddContactsAsync(BookingRun run)
        {
            var client = run.Session.Client;
            var primary = await client.AddContactAsync(run.BaseUrl, run.Session.Session, AirIndiaExpressBookingRequests.PrimaryContact(run.Plan.Lead), run.SessionId).ConfigureAwait(false);
            if (!primary.Succeeded)
            {
                return "Air India Express did not accept the contact details. Please check the e-mail and mobile number.";
            }

            var gst = AirIndiaExpressBookingRequests.GstContact(run.Itinerary);
            if (gst == null)
            {
                return null;
            }

            var added = await client.AddContactAsync(run.BaseUrl, run.Session.Session, gst, run.SessionId).ConfigureAwait(false);
            return added.Succeeded ? null : "Air India Express did not accept the GST details. Please check them.";
        }

        private async Task<string?> AddPassengersAsync(BookingRun run)
        {
            var client = run.Session.Client;
            for (int i = 0; i < run.Plan.Seated.Count; i++)
            {
                var step = await client.UpdatePassengerAsync(run.BaseUrl, run.Session.Session, run.Keys[i],
                    AirIndiaExpressBookingRequests.Passenger(run.Plan.Seated[i].Passenger), run.SessionId).ConfigureAwait(false);
                if (!step.Succeeded)
                {
                    return $"Air India Express did not accept the details of passenger {i + 1}. Please check them.";
                }
            }

            for (int i = 0; i < run.Plan.Infants.Count; i++)
            {
                // The n-th infant travels on the n-th adult's lap; adults come first in the seated keys.
                var step = await client.AddInfantAsync(run.BaseUrl, run.Session.Session, run.Keys[i],
                    AirIndiaExpressBookingRequests.Infant(run.Plan.Infants[i]), run.SessionId).ConfigureAwait(false);
                if (!step.Succeeded)
                {
                    return $"Air India Express did not accept infant {i + 1}. Please check the details.";
                }
            }

            return null;
        }

        /// <summary>International only (business spec 3.3): each adult's and child's passport, then each infant's on its adult.</summary>
        private async Task<string?> AddPassportsAsync(BookingRun run)
        {
            if (!run.International)
            {
                return null;
            }

            var client = run.Session.Client;
            for (int i = 0; i < run.Plan.Seated.Count; i++)
            {
                var step = await client.AddPassportAsync(run.BaseUrl, run.Session.Session, run.Keys[i],
                    AirIndiaExpressBookingRequests.Passport(run.Plan.Seated[i].Passenger), run.SessionId).ConfigureAwait(false);
                if (!step.Succeeded)
                {
                    return $"Air India Express did not accept the passport of passenger {i + 1}. Please check it.";
                }
            }

            for (int i = 0; i < run.Plan.Infants.Count; i++)
            {
                var step = await client.AddInfantPassportAsync(run.BaseUrl, run.Session.Session, run.Keys[i],
                    AirIndiaExpressBookingRequests.Passport(run.Plan.Infants[i]), run.SessionId).ConfigureAwait(false);
                if (!step.Succeeded)
                {
                    return $"Air India Express did not accept the passport of infant {i + 1}. Please check it.";
                }
            }

            return null;
        }

        private async Task<string?> SellSsrsAsync(BookingRun run)
        {
            if (!run.Plan.Seated.Any(p => p.Extras.BagPerJourney.Concat(p.Extras.MealPerSegment).Any(code => code != null)))
            {
                return null;
            }

            var client = run.Session.Client;
            var request = AirIndiaExpressTripSell.SsrAvailabilityRequest(run.Plan.Segments, run.Keys, run.Session.Settings.Currency);
            var data = await client.SsrAvailabilityAsync(run.BaseUrl, run.Session.Session, request, run.SessionId, CancellationToken.None).ConfigureAwait(false);
            if (data == null)
            {
                return ExtrasNotCheckedMessage;
            }

            var sales = AirIndiaExpressBookingExtras.Ssrs(data, run.Plan, run.Keys, out var problem);
            if (sales == null)
            {
                return problem;
            }

            var sell = new NavitaireSellSsrRequest { CurrencyCode = run.Session.Settings.Currency };
            foreach (var sale in sales)
            {
                var step = await client.SellSsrAsync(run.BaseUrl, run.Session.Session, sale.SsrKey, sell, run.SessionId).ConfigureAwait(false);
                if (!step.Succeeded)
                {
                    return AirIndiaExpressBookingExtras.ExtraNotOnSale;
                }

                run.ExtrasTotal += sale.Price;
            }

            return null;
        }

        private async Task<string?> AssignSeatsAsync(BookingRun run)
        {
            var maps = new Dictionary<int, List<NavitaireSeatMapEntry?>?>();
            for (int p = 0; p < run.Plan.Seated.Count; p++)
            {
                foreach (var (journey, segment, designator) in AirIndiaExpressBookingExtras.ChosenSeats(run.Plan, p))
                {
                    string journeyKey = run.Plan.Key.Journeys[journey].JourneyKey;
                    if (!maps.TryGetValue(journey, out var entries))
                    {
                        entries = await run.Session.Client.SeatMapAsync(run.BaseUrl, run.Session.Session, journeyKey, run.SessionId, CancellationToken.None).ConfigureAwait(false);
                        maps[journey] = entries;
                    }

                    var problem = await AssignSeatAsync(run, AirIndiaExpressSeatMapMapper.EntryFor(entries, segment), designator, p, journeyKey).ConfigureAwait(false);
                    if (problem != null)
                    {
                        return problem;
                    }
                }
            }

            return null;
        }

        private async Task<string?> AssignSeatAsync(BookingRun run, NavitaireSeatMapEntry? entry, string designator, int seatedIndex, string journeyKey)
        {
            var seat = AirIndiaExpressBookingExtras.Seat(entry, designator, run.Keys[seatedIndex], journeyKey,
                AirIndiaExpressBookingExtras.ExitRowClosed(run.Plan, seatedIndex), out var problem);
            if (seat == null)
            {
                return problem;
            }

            var request = new NavitaireSeatAssignmentRequest { JourneyKey = journeyKey, CollectedCurrencyCode = run.Session.Settings.Currency };
            var step = await run.Session.Client.AssignSeatAsync(run.BaseUrl, run.Session.Session, seat.PassengerKey, seat.UnitKey, request, run.SessionId).ConfigureAwait(false);
            if (!step.Succeeded)
            {
                return AirIndiaExpressBookingExtras.SeatNotOnSale;
            }

            run.ExtrasTotal += seat.Price;
            return null;
        }

        /// <summary>Steps 9–10: the commit, then the proof that the booking is confirmed and paid.</summary>
        private async Task<ApiResponseHandler> CommitAsync(BookingRun run, decimal paid)
        {
            var client = run.Session.Client;
            var commit = await client.CommitAsync(run.BaseUrl, run.Session.Session, run.SessionId).ConfigureAwait(false);
            if (commit.Refused)
            {
                return NotBooked(CommitRefusedMessage, $"commit {commit.StatusCode} {commit.ErrorCode}", run.SessionId);
            }

            if (!commit.Succeeded)
            {
                throw Unknown(run, commit.Answered ? $"the commit answered HTTP {commit.StatusCode}" : "the commit got no answer", null);
            }

            var booked = await client.GetBookingAsync(run.BaseUrl, run.Session.Session, AirIndiaExpressClient.BookingAfterCommitOperation, run.SessionId).ConfigureAwait(false);
            string? pnr = booked?.RecordLocator?.Trim();
            if (string.IsNullOrEmpty(pnr))
            {
                throw Unknown(run, "the committed booking could not be read", null);
            }

            if (booked!.Info?.Status != ConfirmedStatus || booked.Breakdown?.BalanceDue is not 0m)
            {
                throw Unknown(run, $"the booking reads status {booked.Info?.Status} with balance {booked.Breakdown?.BalanceDue}", pnr);
            }

            run.Itinerary.PNR = pnr;
            _logger.LogInformation("AIX booking confirmed. PNR={PNR} Paid={Paid} Currency={Currency} Passengers={Passengers} Infants={Infants} SessionId={SessionId}",
                pnr, paid, run.Session.Settings.Currency, run.Plan.Seated.Count, run.Plan.Infants.Count, run.SessionId);
            return new ApiOkResponse(new BookingResponse
            {
                Status = BookingResponseStatus.Successful,
                ProdType = ProductType.Flight,
                PNR = pnr,
                FlightItinerary = run.Itinerary,
                PtcDetail = run.Itinerary.Passenger.Where(p => p != null).SelectMany(p => AirIndiaExpressTicketMapper.PtcRows(run.Itinerary, p)).ToList()
            });
        }

        private AirIndiaExpressBookingOutcomeUnknownException Unknown(BookingRun run, string reason, string? pnr)
        {
            _logger.LogError("AIX booking outcome unknown: {Reason}. PNR={PNR} SessionId={SessionId}", reason, pnr, run.SessionId);
            return new AirIndiaExpressBookingOutcomeUnknownException(reason, pnr);
        }

        private ApiErrorResponse NotBooked(string message, string reason, string sessionId)
        {
            _logger.LogWarning("AIX booking not made: {Reason}. Message={Message} SessionId={SessionId}", reason, message, sessionId);
            return new ApiErrorResponse(message);
        }
    }
}
