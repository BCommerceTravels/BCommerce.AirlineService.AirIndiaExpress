using BCommerce.Shared;

namespace BCommerce.AirlineService.AirIndiaExpress.Common
{
    /// <summary>Fixed values of the Air India Express (I5) Navitaire dotREZ integration.</summary>
    internal static class AirIndiaExpressConstants
    {
        /// <summary>
        /// The platform source of AIX results, and so the supplier row name the Airline API matches (SupplierName ==
        /// BookingSource.ToString(), so the row is named "AirIndiaExpress"); a search asks for it with the source code
        /// "IX" (its Description). Owner decisions 2026-12-26 and 2026-12-29 (name AirIndiaExpress; design doc §11). Change it here only.
        /// </summary>
        internal const BookingSource Source = BookingSource.AirIndiaExpress;

        /// <summary>AIX's IATA carrier code.</summary>
        internal const string CarrierCode = "I5";

        /// <summary>Ceiling on the named HttpClient; every call also has its own, shorter deadline.</summary>
        internal static readonly TimeSpan HttpClientTimeout = TimeSpan.FromSeconds(60);

        /// <summary>Archive bucket shared by every airline supplier package.</summary>
        internal const string LogBucket = "airlinelogs";

        /// <summary>Flight and fare availability (one call returns the outbound and, with endDate, the return trip).</summary>
        internal const string AvailabilityPath = "api/nsk/v4/availability/search/simple";

        /// <summary>Price quote without a booking (spec §5: changes no booking state): infants at search, the fare at reprice.</summary>
        internal const string QuotePath = "api/nsk/v2/bookings/quote";

        internal static readonly TimeSpan AvailabilityTimeout = TimeSpan.FromSeconds(30);
        internal static readonly TimeSpan QuoteTimeout = TimeSpan.FromSeconds(20);

        /// <summary>Fare rules of one product class (every AIX sample; design doc §7): POST with <see cref="FareRulesSettingPrefix"/> + class.</summary>
        internal const string FareRulesPath = "api/nsk/v1/resources/settings";

        /// <summary>The resource path of a product class's fare rules, completed with the class code (EC, EP, SM …).</summary>
        internal const string FareRulesSettingPrefix = "Web/DotREZ/Settings/FareRules/";

        internal static readonly TimeSpan FareRulesTimeout = TimeSpan.FromSeconds(20);

        /// <summary>Puts the journeys in the session's booking in state (spec §5: no booking is made), before any extras read.</summary>
        internal const string TripSellPath = "api/nsk/v4/trip/sell";

        /// <summary>SSRs on sale for the booking in state: excess baggage per journey, meals per leg.</summary>
        internal const string SsrAvailabilityPath = "api/nsk/v2/booking/ssrs/availability";

        /// <summary>Seat map of one sold journey: GET {path}/{journeyKey}{query}.</summary>
        internal const string SeatMapPath = "api/nsk/v3/booking/seatmaps/journey";

        internal const string SeatMapQuery = "?IncludePropertyLookup=true";

        /// <summary>Deadline of each extras call (trip/sell, SSR availability, seat map, bundle availability).</summary>
        internal static readonly TimeSpan ExtrasTimeout = TimeSpan.FromSeconds(20);

        /// <summary>The free cabin and check-in allowance of the booking in state, per passenger and journey (spec §3.14).</summary>
        internal const string BaggageAllowancesPath = "api/nsk/v1/booking/baggageAllowances";

        /// <summary>Bundles on sale for one journey of the booking in state (design doc §12; sample 9.4).</summary>
        internal const string BundleAvailabilityPath = "api/nsk/v1/booking/bundle/availability";

        /// <summary>
        /// The journeys of the booking in state. DELETE removes them all (AIX sample "Delete All Journey"); a bundle is sold on
        /// one journey with POST {path}/{journeyKey}/{suffix} (sample 9.5).
        /// </summary>
        internal const string JourneysPath = "api/nsk/v1/booking/journeys";

        internal const string BundleSuffix = "bundles";

        /// <summary>The point-of-sale country the bundle samples send (AIX sells in India).</summary>
        internal const string BundleResidentCountry = "IN";

        // Booking (design doc §9): the booking in state is filled, paid and committed in one session.

        internal const string ContactsPath = "api/nsk/v1/booking/contacts";

        /// <summary>PUT {path}/{passengerKey}; POST {path}/{adultKey}/infant.</summary>
        internal const string PassengersPath = "api/nsk/v3/booking/passengers";

        internal const string InfantSuffix = "infant";

        /// <summary>
        /// Passports (international only, business spec 3.3): POST {path}/{passengerKey}/documents and
        /// POST {path}/{adultKey}/infant/documents (sample "International/Connecting" 10–12).
        /// </summary>
        internal const string PassengerDocumentsPath = "api/nsk/v2/booking/passengers";

        internal const string DocumentsSuffix = "documents";

        /// <summary>dotREZ document type of a passport.</summary>
        internal const string PassportDocumentType = "P";

        /// <summary>POST: sells every SSR in the body's keys into the booking in state.</summary>
        internal const string SellSsrsPath = "api/nsk/v3/booking/ssrs";

        /// <summary>POST {path}/{passengerKey}/seats/{unitKey}.</summary>
        internal const string SeatAssignmentPath = "api/nsk/v2/booking/passengers";

        /// <summary>The booking in state: GET reads it, POST {CommitPath} commits it.</summary>
        internal const string BookingInStatePath = "api/nsk/v1/booking";

        /// <summary>The samples' payment version (the spec text says v3).</summary>
        internal const string PaymentsPath = "api/nsk/v4/booking/payments";

        internal const string CommitPath = "api/nsk/v3/booking";

        /// <summary>Deadline of each booking step before the commit.</summary>
        internal static readonly TimeSpan BookingStepTimeout = TimeSpan.FromSeconds(30);

        /// <summary>The commit's deadline, kept under the named client's ceiling so the package, not the client, decides.</summary>
        internal static readonly TimeSpan CommitTimeout = TimeSpan.FromSeconds(50);

        /// <summary>Agency deposit: the agent's AIX account pays (spec 4.5).</summary>
        internal const string AgencyPaymentMethod = "AG";

        /// <summary>Supplier config key (SuppConfigList) of the agency deposit account number (ACCTNO). Required for booking.</summary>
        internal const string AccountNumberConfigKey = "AccountNumber";

        /// <summary>Spec: at most 9 adults and children in one PNR (infants are extra).</summary>
        internal const int MaxSeatedPassengers = 9;

        /// <summary>Business spec 3.4: at most 4 infants in one booking.</summary>
        internal const int MaxInfants = 4;

        /// <summary>Business spec 3.4: an infant is 9 days to 2 years old on the date of departure.</summary>
        internal const int InfantMinAgeDays = 9;

        internal const int InfantMaxAgeYears = 2;

        /// <summary>The platform's "direct flights only" MaxStops value.</summary>
        internal const string DirectOnlyMaxStops = "0";

        /// <summary>Named HttpClient the Airline API registers for this supplier (with its own handler settings).</summary>
        internal const string HttpClientName = "AirIndiaExpress";

        /// <summary>Supplier endpoint key (SuppEndPoints) holding the dotREZ host, without "/api".</summary>
        internal const string BaseUrlEndpointKey = "BaseUrl";

        /// <summary>Supplier config key (SuppConfigList) holding the agent's domain code (EXT or TOP). Required.</summary>
        internal const string DomainCodeConfigKey = "DomainCode";

        /// <summary>Top folder of this supplier's archive in the "airlinelogs" bucket.</summary>
        internal const string LogFolderRoot = "AirIndiaExpress";

        /// <summary>Navitaire token (session) request.</summary>
        internal const string TokenPath = "api/nsk/v1/token";

        /// <summary>The login's own deadline; a slow AIX login must never hold a search for the 100 s default.</summary>
        internal static readonly TimeSpan LoginTimeout = TimeSpan.FromSeconds(30);

        /// <summary>
        /// How long a refused login is remembered: AIX (spec 4.3.6) asks that wrong or expired passwords are not sent
        /// again and again, because each one loads Navitaire's production servers.
        /// </summary>
        internal static readonly TimeSpan RejectedLoginMemory = TimeSpan.FromMinutes(5);

        /// <summary>dotREZ idle timeout when the answer does not state one (AIX returns 15).</summary>
        internal const int DefaultIdleTimeoutMinutes = 15;

        /// <summary>Prefix of the in-memory key that remembers a refused login.</summary>
        internal const string RejectedLoginKeyPrefix = "aix:login-refused:";

        /// <summary>Prefix of the in-memory key of one flight result's SSR availability (design doc §8).</summary>
        internal const string SsrAvailabilityKeyPrefix = "aix:ssrs:";

        /// <summary>
        /// How long one SSR availability answer serves the baggage, meal and special-request calls of a flight result: the
        /// passenger page asks them together. Short: AIX prices SSRs dynamically, and booking re-reads them (§9).
        /// </summary>
        internal static readonly TimeSpan SsrAvailabilityMemory = TimeSpan.FromMinutes(10);
    }
}
