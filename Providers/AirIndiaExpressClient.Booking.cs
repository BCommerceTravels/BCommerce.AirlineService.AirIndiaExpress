using System.Net;
using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    /// <summary>
    /// What one booking step proved: no answer, a success, or AIX's answer refusing it. A refusal (HTTP 4xx other than a
    /// timeout, conflict or throttle) proves the step did nothing; no answer or a 5xx proves nothing either way.
    /// </summary>
    internal sealed record NavitaireStep(bool Answered, int StatusCode, string? ErrorCode)
    {
        internal static readonly NavitaireStep NoAnswer = new(false, 0, null);

        internal bool Succeeded => Answered && StatusCode is >= 200 and < 300;

        internal bool Refused => Answered && StatusCode is >= 400 and < 500
            && StatusCode is not ((int)HttpStatusCode.RequestTimeout or (int)HttpStatusCode.Conflict or (int)HttpStatusCode.TooManyRequests);
    }

    internal sealed partial class AirIndiaExpressClient
    {
        internal const string ContactOperation = "Contact";
        internal const string PassengerOperation = "Passenger";
        internal const string InfantOperation = "Infant";
        internal const string PassportOperation = "Passport";
        internal const string InfantPassportOperation = "InfantPassport";
        internal const string SellSsrOperation = "SellSsr";
        internal const string SellBundleOperation = "SellBundle";
        internal const string SeatAssignmentOperation = "SeatAssignment";
        internal const string BookingInStateOperation = "BookingInState";
        internal const string PaymentOperation = "Payment";
        internal const string CommitOperation = "Commit";
        internal const string BookingAfterCommitOperation = "BookingAfterCommit";

        internal Task<NavitaireStep> AddContactAsync(string baseUrl, NavitaireSession session, NavitaireContactRequest contact, string? sessionId) =>
            PostStepAsync(Step(baseUrl, AirIndiaExpressConstants.ContactsPath, session, ContactOperation, sessionId), contact);

        internal Task<NavitaireStep> UpdatePassengerAsync(string baseUrl, NavitaireSession session, string passengerKey, NavitairePassengerUpdate passenger, string? sessionId) =>
            SendStepAsync(Step(baseUrl, $"{AirIndiaExpressConstants.PassengersPath}/{Uri.EscapeDataString(passengerKey)}", session, PassengerOperation, sessionId),
                NavitaireTransport.Serialize(passenger), put: true);

        internal Task<NavitaireStep> AddInfantAsync(string baseUrl, NavitaireSession session, string adultKey, NavitaireInfantRequest infant, string? sessionId) =>
            PostStepAsync(Step(baseUrl, $"{AirIndiaExpressConstants.PassengersPath}/{Uri.EscapeDataString(adultKey)}/{AirIndiaExpressConstants.InfantSuffix}",
                session, InfantOperation, sessionId), infant);

        internal Task<NavitaireStep> AddPassportAsync(string baseUrl, NavitaireSession session, string passengerKey, NavitaireTravelDocumentRequest passport, string? sessionId) =>
            PostStepAsync(Step(baseUrl, $"{AirIndiaExpressConstants.PassengerDocumentsPath}/{Uri.EscapeDataString(passengerKey)}/{AirIndiaExpressConstants.DocumentsSuffix}",
                session, PassportOperation, sessionId), passport);

        internal Task<NavitaireStep> AddInfantPassportAsync(string baseUrl, NavitaireSession session, string adultKey, NavitaireTravelDocumentRequest passport, string? sessionId) =>
            PostStepAsync(Step(baseUrl,
                $"{AirIndiaExpressConstants.PassengerDocumentsPath}/{Uri.EscapeDataString(adultKey)}/{AirIndiaExpressConstants.InfantSuffix}/{AirIndiaExpressConstants.DocumentsSuffix}",
                session, InfantPassportOperation, sessionId), passport);

        internal Task<NavitaireStep> SellSsrAsync(string baseUrl, NavitaireSession session, string ssrKey, NavitaireSellSsrRequest request, string? sessionId) =>
            PostStepAsync(Step(baseUrl, $"{AirIndiaExpressConstants.SellSsrPath}/{Uri.EscapeDataString(ssrKey)}", session, SellSsrOperation, sessionId), request);

        /// <summary>Sells a bundle on one journey of the booking in state, for the given passengers (design doc §12).</summary>
        internal Task<NavitaireStep> SellBundleAsync(string baseUrl, NavitaireSession session, string journeyKey, NavitaireSellBundleRequest request, string? sessionId) =>
            PostStepAsync(Step(baseUrl, $"{AirIndiaExpressConstants.JourneysPath}/{Uri.EscapeDataString(journeyKey)}/{AirIndiaExpressConstants.BundleSuffix}",
                session, SellBundleOperation, sessionId), request);

        internal Task<NavitaireStep> AssignSeatAsync(string baseUrl, NavitaireSession session, string passengerKey, string unitKey, NavitaireSeatAssignmentRequest request,
            string? sessionId) =>
            PostStepAsync(Step(baseUrl, $"{AirIndiaExpressConstants.SeatAssignmentPath}/{Uri.EscapeDataString(passengerKey)}/seats/{Uri.EscapeDataString(unitKey)}",
                session, SeatAssignmentOperation, sessionId), request);

        internal Task<NavitaireStep> AddPaymentAsync(string baseUrl, NavitaireSession session, NavitairePaymentRequest payment, string? sessionId) =>
            PostStepAsync(Step(baseUrl, AirIndiaExpressConstants.PaymentsPath, session, PaymentOperation, sessionId), payment);

        /// <summary>The commit, with its own longer deadline. Its answer decides whether the booking may exist.</summary>
        internal Task<NavitaireStep> CommitAsync(string baseUrl, NavitaireSession session, string? sessionId) =>
            PostStepAsync(new NavitaireCall($"{baseUrl}/{AirIndiaExpressConstants.CommitPath}", session, CommitOperation, AirIndiaExpressConstants.CommitTimeout, sessionId),
                new NavitaireCommitRequest());

        /// <summary>The booking in state (before payment: its balance; after the commit: its locator and paid status).</summary>
        internal async Task<NavitaireBookingData?> GetBookingAsync(string baseUrl, NavitaireSession session, string operation, string? sessionId)
        {
            var call = Step(baseUrl, AirIndiaExpressConstants.BookingInStatePath, session, operation, sessionId);
            var answer = await _transport.GetAsync(call, CancellationToken.None).ConfigureAwait(false);
            return ReadData<NavitaireBookingData>(call, answer);
        }

        private static NavitaireCall Step(string baseUrl, string path, NavitaireSession session, string operation, string? sessionId) =>
            new($"{baseUrl}/{path}", session, operation, AirIndiaExpressConstants.BookingStepTimeout, sessionId);

        private Task<NavitaireStep> PostStepAsync<T>(NavitaireCall call, T body) => SendStepAsync(call, NavitaireTransport.Serialize(body), put: false);

        /// <summary>
        /// One booking step. Booking steps are never cancelled by the caller (a client disconnect must not leave a half-made
        /// booking), so CancellationToken.None; the step's own deadline still applies.
        /// </summary>
        private async Task<NavitaireStep> SendStepAsync(NavitaireCall call, string body, bool put)
        {
            var answer = put
                ? await _transport.PutAsync(call, body, CancellationToken.None).ConfigureAwait(false)
                : await _transport.PostAsync(call, body, CancellationToken.None).ConfigureAwait(false);
            if (answer == null)
            {
                return NavitaireStep.NoAnswer;
            }

            var step = new NavitaireStep(true, answer.StatusCode, answer.IsSuccess ? null : NavitaireTransport.ReadErrorCode(answer.Body));
            if (step.Succeeded)
            {
                _logger.LogInformation("AIX {Operation} done. ElapsedMs={ElapsedMs} SessionId={SessionId}", call.Operation, answer.ElapsedMs, call.SessionId);
            }
            else
            {
                _logger.LogWarning("AIX {Operation} refused. StatusCode={StatusCode} ErrorCode={ErrorCode} ElapsedMs={ElapsedMs} SessionId={SessionId}",
                    call.Operation, answer.StatusCode, step.ErrorCode, answer.ElapsedMs, call.SessionId);
            }

            return step;
        }
    }
}
