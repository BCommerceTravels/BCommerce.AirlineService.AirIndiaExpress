namespace BCommerce.AirlineService.AirIndiaExpress.Models
{
    /// <summary>
    /// One special request (dotREZ ssrType 0) one seated passenger may take on one segment (design doc §8): AIX's name only,
    /// that passenger's own price with GST in the supplier currency (the Airline API converts it), and the segment by its
    /// <c>FareInfoKey</c>. Adults and children only; infants are never sold, so they get none.
    /// </summary>
    public sealed class AirIndiaExpressSpecialService
    {
        public string SsrCode { get; init; } = string.Empty;

        /// <summary>AIX's <c>name</c> (the code when the name is blank).</summary>
        public string Description { get; init; } = string.Empty;

        public decimal Price { get; init; }

        public string CurrencyCode { get; init; } = string.Empty;

        /// <summary>The segment's <c>FareInfoKey</c>, as meals use.</summary>
        public int SegmentId { get; init; }

        public string Origin { get; init; } = string.Empty;

        public string Destination { get; init; } = string.Empty;

        public string FlightNumber { get; init; } = string.Empty;

        /// <summary>ADT or CHD.</summary>
        public string PassengerType { get; init; } = string.Empty;

        /// <summary>1-based within <see cref="PassengerType"/> (1st adult, 2nd adult, 1st child …).</summary>
        public int PassengerNumber { get; init; }
    }
}
