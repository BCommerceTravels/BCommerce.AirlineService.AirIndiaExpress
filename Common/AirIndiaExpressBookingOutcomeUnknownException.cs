namespace BCommerce.AirlineService.AirIndiaExpress.Common
{
    /// <summary>
    /// Thrown by <c>Booking</c> when the commit was sent and its outcome is not proven (no answer, a 5xx, or a booking that
    /// reads unpaid afterwards): the booking may exist and may be paid. The Airline API reads every exception from a
    /// supplier call as Unknown and keeps the agent's money held until the booking is checked (design doc §9). Carries the
    /// record locator when AIX gave one; never passenger data.
    /// </summary>
    public sealed class AirIndiaExpressBookingOutcomeUnknownException : Exception
    {
        public AirIndiaExpressBookingOutcomeUnknownException(string reason, string? recordLocator)
            : base($"Air India Express booking outcome unknown after the commit: {reason}. PNR={recordLocator ?? "(none)"}")
        {
            RecordLocator = recordLocator;
        }

        /// <summary>The PNR when AIX gave one, else null.</summary>
        public string? RecordLocator { get; }
    }
}
