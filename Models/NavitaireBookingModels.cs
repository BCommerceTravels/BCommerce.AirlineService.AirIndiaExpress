namespace BCommerce.AirlineService.AirIndiaExpress.Models
{
    // Bodies of the booking steps (design doc §9), as AIX's samples send them (1.1.4, 1.2.7–1.2.12, 1.1.7, 1.1.9, 1.1.10,
    // 1.1.11). Nulls are not sent.

    /// <summary>POST api/nsk/v1/booking/contacts: the primary contact P, or the GST contact G.</summary>
    internal sealed class NavitaireContactRequest
    {
        public string ContactTypeCode { get; init; } = string.Empty;
        public List<NavitairePhoneNumber>? PhoneNumbers { get; init; }
        public NavitaireAddress? Address { get; init; }
        public string? EmailAddress { get; init; }
        public string? DistributionOption { get; init; }
        public NavitaireName? Name { get; init; }

        /// <summary>The GSTIN on a G contact.</summary>
        public string? CustomerNumber { get; init; }

        public string? CompanyName { get; init; }
    }

    internal sealed class NavitairePhoneNumber
    {
        public string Type { get; init; } = string.Empty;
        public string Number { get; init; } = string.Empty;
    }

    internal sealed class NavitaireAddress
    {
        public string? LineOne { get; init; }
        public string? CountryCode { get; init; }
        public string? City { get; init; }
        public string? PostalCode { get; init; }
    }

    internal sealed class NavitaireName
    {
        public string First { get; init; } = string.Empty;
        public string? Middle { get; init; }
        public string Last { get; init; } = string.Empty;
        public string? Title { get; init; }
    }

    /// <summary>PUT api/nsk/v3/booking/passengers/{passengerKey}.</summary>
    internal sealed class NavitairePassengerUpdate
    {
        public NavitaireName Name { get; init; } = new();
        public NavitairePassengerInfo Info { get; init; } = new();
    }

    internal sealed class NavitairePassengerInfo
    {
        public string? Nationality { get; init; }
        public string? ResidentCountry { get; init; }

        /// <summary>"Male" / "Female".</summary>
        public string Gender { get; init; } = string.Empty;

        /// <summary>yyyy-MM-dd; null when not given (adults).</summary>
        public string? DateOfBirth { get; init; }
    }

    /// <summary>POST api/nsk/v3/booking/passengers/{adultKey}/infant.</summary>
    internal sealed class NavitaireInfantRequest
    {
        public string? Nationality { get; init; }
        public string DateOfBirth { get; init; } = string.Empty;
        public string? ResidentCountry { get; init; }
        public string Gender { get; init; } = string.Empty;
        public NavitaireName Name { get; init; } = new();
    }

    /// <summary>Body of POST booking/passengers/{key}/documents and …/{adultKey}/infant/documents: a passport.</summary>
    internal sealed class NavitaireTravelDocumentRequest
    {
        public string DocumentTypeCode { get; init; } = string.Empty;
        public string Number { get; init; } = string.Empty;
        public string ExpirationDate { get; init; } = string.Empty;
        public string IssuedByCode { get; init; } = string.Empty;
        public string? Nationality { get; init; }
        public string Gender { get; init; } = string.Empty;
        public string? DateOfBirth { get; init; }
        public NavitaireName Name { get; init; } = new();
    }

    /// <summary>POST api/nsk/v3/booking/ssrs: every chosen SSR of every passenger in one call (design doc §9).</summary>
    internal sealed class NavitaireSellSsrsRequest
    {
        public List<NavitaireSsrSaleKey> Keys { get; init; } = new();
        public bool ForceWaveOnSell { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
    }

    /// <summary>One SSR of the bulk sale: the key names the passenger and the journey, segment or leg.</summary>
    internal sealed class NavitaireSsrSaleKey
    {
        public string SsrKey { get; init; } = string.Empty;
        public int Count { get; init; } = 1;
    }

    /// <summary>POST api/nsk/v2/booking/passengers/{passengerKey}/seats/{unitKey}.</summary>
    internal sealed class NavitaireSeatAssignmentRequest
    {
        public string JourneyKey { get; init; } = string.Empty;
        public string CollectedCurrencyCode { get; init; } = string.Empty;
    }

    /// <summary>POST api/nsk/v4/booking/payments: the agency deposit.</summary>
    internal sealed class NavitairePaymentRequest
    {
        public string PaymentMethodCode { get; init; } = string.Empty;
        public decimal Amount { get; init; }

        /// <summary>{"ACCTNO": …, "AMT": …}: keys as dotREZ names them (a dictionary keeps their case).</summary>
        public Dictionary<string, string> PaymentFields { get; init; } = new();

        public string CurrencyCode { get; init; } = string.Empty;
        public int Installments { get; init; } = 1;
    }

    /// <summary>POST api/nsk/v3/booking: commit, notifying the primary contact.</summary>
    internal sealed class NavitaireCommitRequest
    {
        public bool NotifyContacts { get; init; } = true;
        public List<string> ContactTypesToNotify { get; init; } = new() { "P" };
    }
}
