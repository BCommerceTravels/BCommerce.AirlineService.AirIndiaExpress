using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.Shared;
using BCommerce.Shared.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>
    /// What one seated passenger chose: a bag per journey, a meal and a seat per segment (null = nothing), and the special
    /// requests (dotREZ type 0) per segment (empty = none).
    /// </summary>
    internal sealed record ChosenExtras(IReadOnlyList<string?> BagPerJourney, IReadOnlyList<string?> MealPerSegment, IReadOnlyList<string?> SeatPerSegment,
        IReadOnlyList<IReadOnlyList<string>> SpecialPerSegment)
    {
        /// <summary>A bag, meal or seat was chosen (what an infant may never have).</summary>
        internal bool AnyBagMealOrSeat => BagPerJourney.Concat(MealPerSegment).Concat(SeatPerSegment).Any(code => code != null);

        /// <summary>Anything to sell as an SSR: a bag, a meal or a special request.</summary>
        internal bool AnySsr => BagPerJourney.Concat(MealPerSegment).Any(code => code != null) || SpecialPerSegment.Any(codes => codes.Count > 0);
    }

    /// <summary>A seated passenger (adult or child) and the extras to sell for them.</summary>
    internal sealed record SeatedPassenger(FlightPassenger Passenger, string TypeCode, ChosenExtras Extras);

    /// <summary>
    /// Everything the booking sends, checked before the first call (design doc §9 step 1): the journeys and their segments
    /// in trip order, the seated passengers (adults first, then children: the order of dotREZ's keys), the infants (the
    /// n-th on the n-th adult), the lead passenger and the account that pays. <see cref="PassportProblem"/> is the first
    /// passenger without a usable passport (empty when all have one): it stops the booking only on an international trip,
    /// which is known from the sale's answer.
    /// </summary>
    internal sealed record BookingPlan(
        AirIndiaExpressSellKey Key,
        IReadOnlyList<FlightInfo[]> Journeys,
        IReadOnlyList<SeatedPassenger> Seated,
        IReadOnlyList<FlightPassenger> Infants,
        FlightPassenger Lead,
        string AccountNumber,
        string PassportProblem)
    {
        internal int Adults => Seated.Count(p => p.TypeCode == AirIndiaExpressSearchRequestMapper.AdultType);

        internal int Children => Seated.Count - Adults;

        internal IReadOnlyList<FlightInfo> Segments => Journeys.SelectMany(j => j).ToList();
    }

    /// <summary>Checks an itinerary for booking and reads each passenger's chosen extras in the platform's request format.</summary>
    internal static class AirIndiaExpressBookingPlanner
    {
        private const char ListSeparator = ',';
        private const char SeatListSeparator = '|';
        private const char SegmentOpen = '(';
        private const char SegmentClose = ')';
        private const string NoSeat = "NoSeat";

        /// <summary>
        /// <c>SSRInfo.SSRType</c> of a special request, as the passenger page's Special Request dropdown sends it (the same
        /// field TripServices uses). Other SSR types (meal preference, OSI remarks) are not sold to AIX.
        /// </summary>
        internal const string SpecialRequestSsrType = "Disability";

        /// <summary>The plan, or null with the reason (shown to the agent) when the booking must not be sent.</summary>
        internal static BookingPlan? Plan(FlightItinerary? itinerary, string? transactionIdentifier, string? accountNumber, out string problem)
        {
            if (!AirIndiaExpressSellKey.TryParse(transactionIdentifier, out var key) || key.Total is not > 0)
            {
                problem = "This fare has not been confirmed with Air India Express. Please price the flight again.";
                return null;
            }

            var journeys = JourneysOf(itinerary, key.Journeys.Count);
            if (journeys == null)
            {
                problem = "The itinerary does not match the priced fare. Please search again.";
                return null;
            }

            if (string.IsNullOrWhiteSpace(accountNumber))
            {
                problem = "Air India Express booking is not set up for this agency (no account number). Please contact support.";
                return null;
            }

            var plan = PassengersOf(itinerary!.Passenger, journeys, out problem);
            return plan == null ? null : plan with { Key = key, Journeys = journeys, AccountNumber = accountNumber.Trim().ToUpperInvariant() };
        }

        /// <summary>The itinerary's segments grouped per journey in trip order; null when they are not the key's journeys.</summary>
        private static List<FlightInfo[]>? JourneysOf(FlightItinerary? itinerary, int journeyCount)
        {
            var segments = itinerary?.Segments?.Where(s => s != null).ToList();
            if (segments is not { Count: > 0 })
            {
                return null;
            }

            var journeys = segments.GroupBy(s => s.Group).OrderBy(g => g.Key).Select(g => g.ToArray()).ToList();
            return journeys.Count == journeyCount ? journeys : null;
        }

        private static BookingPlan? PassengersOf(FlightPassenger[]? passengers, List<FlightInfo[]> journeys, out string problem)
        {
            var all = passengers?.Where(p => p != null).ToList() ?? new List<FlightPassenger>();
            var adults = all.Where(p => p.Type == PassengerType.Adult).ToList();
            var children = all.Where(p => p.Type == PassengerType.Child).ToList();
            var infants = all.Where(p => p.Type == PassengerType.Infant).ToList();
            var dates = TravelDates.Of(journeys);
            problem = CountProblem(all.Count, adults.Count, children.Count, infants.Count)
                ?? all.Select((p, i) => PassengerProblem(p, i + 1) ?? InfantAgeProblem(p, i + 1, dates)).FirstOrDefault(text => text != null)
                ?? LeadProblem(Lead(all, adults))
                ?? string.Empty;
            if (problem.Length > 0)
            {
                return null;
            }

            var seated = new List<SeatedPassenger>();
            foreach (var (passenger, type) in adults.Select(p => (p, AirIndiaExpressSearchRequestMapper.AdultType))
                .Concat(children.Select(p => (p, AirIndiaExpressSearchRequestMapper.ChildType))))
            {
                var extras = Extras(passenger, journeys, out problem);
                if (extras == null)
                {
                    return null;
                }

                seated.Add(new SeatedPassenger(passenger, type, extras));
            }

            // An infant's special requests are not sold (AIX sells SSRs to seated passengers only); bags, meals and seats refuse.
            if (infants.Any(i => Extras(i, journeys, out _)?.AnyBagMealOrSeat != false))
            {
                problem = "Extras cannot be added for an infant.";
                return null;
            }

            string passportProblem = all.Select((p, i) => PassportProblem(p, i + 1, dates)).FirstOrDefault(text => text != null) ?? string.Empty;
            return new BookingPlan(new AirIndiaExpressSellKey(), journeys, seated, infants, Lead(all, adults), string.Empty, passportProblem);
        }

        private static string? CountProblem(int all, int adults, int children, int infants)
        {
            if (adults == 0 || adults + children + infants != all)
            {
                return "Air India Express books adults, children and infants only, with at least one adult.";
            }

            if (adults + children > AirIndiaExpressConstants.MaxSeatedPassengers)
            {
                return "Air India Express books at most 9 adults and children in one booking.";
            }

            if (infants > AirIndiaExpressConstants.MaxInfants)
            {
                return "Air India Express books at most 4 infants in one booking.";
            }

            return infants > adults ? "Each infant must travel with an adult." : null;
        }

        /// <summary>
        /// The first departure (an infant must be at least 9 days old on it) and the last journey's departure (an infant must
        /// still be under 2 on it, or it needs a seat). A date the itinerary does not carry is not checked: AIX checks it.
        /// </summary>
        private sealed record TravelDates(DateTime? First, DateTime? LastJourney, DateTime? LastFlight)
        {
            internal static TravelDates Of(IReadOnlyList<FlightInfo[]> journeys) =>
                new(Known(journeys[0][0].DepartureTime), Known(journeys[^1][0].DepartureTime), Known(journeys[^1][^1].DepartureTime));

            private static DateTime? Known(DateTime departure) => departure == default ? null : departure.Date;
        }

        private static string? InfantAgeProblem(FlightPassenger passenger, int position, TravelDates dates)
        {
            if (passenger.Type != PassengerType.Infant)
            {
                return null;
            }

            var born = passenger.DateOfBirth.Date;
            bool tooYoung = dates.First is { } first && born > first.AddDays(-AirIndiaExpressConstants.InfantMinAgeDays);
            bool tooOld = dates.LastJourney is { } last && born <= last.AddYears(-AirIndiaExpressConstants.InfantMaxAgeYears);
            return tooYoung || tooOld
                ? $"Passenger {position}: an infant must be at least 9 days old and under 2 years old on the travel dates."
                : null;
        }

        /// <summary>
        /// Business spec 3.3: every passenger of an international booking, infants included, needs a passport: a number, an
        /// expiry date after the last flight and an issuing country (the passenger's country, else the nationality).
        /// </summary>
        private static string? PassportProblem(FlightPassenger passenger, int position, TravelDates dates)
        {
            if (string.IsNullOrWhiteSpace(passenger.PassportNo) || passenger.PassportExpiry == default || PassportIssuer(passenger) == null)
            {
                return $"Passenger {position}: passport number, expiry date and issuing country are required for an international flight.";
            }

            return dates.LastFlight is { } last && passenger.PassportExpiry.Date <= last
                ? $"Passenger {position}: the passport expires before the last flight."
                : null;
        }

        /// <summary>The passport's issuing country code: the passenger's country, else the nationality; null when neither is a 2-letter code.</summary>
        internal static string? PassportIssuer(FlightPassenger passenger) => CountryCode(passenger.Country) ?? CountryCode(passenger.Nationality);

        /// <summary>A 2-letter country code in capitals, or null.</summary>
        internal static string? CountryCode(Country? country) =>
            country?.CountryCode?.Trim() is { Length: 2 } code ? code.ToUpperInvariant() : null;

        private static string? PassengerProblem(FlightPassenger passenger, int position)
        {
            string who = $"Passenger {position}:";
            if (string.IsNullOrWhiteSpace(passenger.FirstName) || string.IsNullOrWhiteSpace(passenger.LastName))
            {
                return $"{who} first and last name are required.";
            }

            if (string.IsNullOrWhiteSpace(passenger.Title))
            {
                return $"{who} title is required.";
            }

            if (GenderName(passenger.Gender) == null)
            {
                return $"{who} gender is required.";
            }

            return passenger.Type != PassengerType.Adult && passenger.DateOfBirth == default ? $"{who} date of birth is required." : null;
        }

        private static string? LeadProblem(FlightPassenger lead) =>
            string.IsNullOrWhiteSpace(lead.Email) || Digits(lead.CellPhone).Length == 0
                ? "The lead passenger's e-mail and mobile number are required."
                : null;

        private static FlightPassenger Lead(List<FlightPassenger> all, List<FlightPassenger> adults) =>
            all.FirstOrDefault(p => p.IsLeadPax && p.Type == PassengerType.Adult) ?? adults.FirstOrDefault() ?? all[0];

        /// <summary>The passenger's bag per journey, meal and seat per segment; null (with the reason) when they cannot be read.</summary>
        internal static ChosenExtras? Extras(FlightPassenger passenger, IReadOnlyList<FlightInfo[]> journeys, out string problem)
        {
            var bags = Bags(Tokens(string.IsNullOrWhiteSpace(passenger.BaggageCode) ? passenger.BaggageType : passenger.BaggageCode), journeys);
            var meals = Meals(Tokens(passenger.MealType), journeys);
            var seats = Seats(passenger, journeys);
            var specials = Specials(passenger, journeys.SelectMany(j => j).ToList());
            problem = string.Empty;
            if (bags == null)
            {
                problem = "The chosen baggage cannot be read. Please choose it again.";
            }
            else if (meals == null)
            {
                problem = "The chosen meals cannot be read. Please choose them again.";
            }
            else if (seats == null)
            {
                problem = "The chosen seats cannot be read. Please choose them again.";
            }
            else if (specials == null)
            {
                problem = "The chosen special requests cannot be read. Please choose them again.";
            }

            return problem.Length == 0 ? new ChosenExtras(bags!, meals!, seats!, specials!) : null;
        }

        /// <summary>
        /// The special requests per segment from <c>SSRInfos</c> of type <see cref="SpecialRequestSsrType"/>: <c>Code</c> is the
        /// AIX SSR code; the segments are the "ORIGIN-DESTINATION" values in <c>SuppInfo[].Keys</c> (as seats name theirs),
        /// none for every segment. Null when a named segment is not in the trip.
        /// </summary>
        private static List<IReadOnlyList<string>>? Specials(FlightPassenger passenger, IReadOnlyList<FlightInfo> segments)
        {
            var perSegment = segments.Select(_ => new List<string>()).ToList();
            foreach (var info in passenger.SSRInfos ?? Enumerable.Empty<SSRInfo>())
            {
                string code = info?.Code?.Trim().ToUpperInvariant() ?? string.Empty;
                if (code.Length == 0 || !string.Equals(info!.SSRType?.Trim(), SpecialRequestSsrType, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var named = (info.SuppInfo ?? new List<SSRResp>()).SelectMany(s => s?.Keys ?? Array.Empty<string>())
                    .Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).ToList();
                var indexes = named.Count == 0
                    ? Enumerable.Range(0, segments.Count).ToList()
                    : named.Select(route => SegmentIndex(segments, route)).ToList();
                if (indexes.Any(i => i < 0))
                {
                    return null;
                }

                indexes.Where(i => !perSegment[i].Contains(code)).ToList().ForEach(i => perSegment[i].Add(code));
            }

            return perSegment.Select(codes => (IReadOnlyList<string>)codes).ToList();
        }

        /// <summary>The index of the segment named "ORIGIN-DESTINATION", or -1.</summary>
        private static int SegmentIndex(IReadOnlyList<FlightInfo> segments, string route) =>
            segments.ToList().FindIndex(s => string.Equals($"{s.Origin?.AirportCode}-{s.Destination?.AirportCode}", route, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// <c>BaggageCode</c> is one code per segment (the UI repeats a journey's bag on each of its segments) or one per
        /// journey. A journey whose segments name two different bags cannot be read.
        /// </summary>
        private static List<string?>? Bags(List<string> tokens, IReadOnlyList<FlightInfo[]> journeys)
        {
            int segments = journeys.Sum(j => j.Length);
            if (tokens.All(t => t.Length == 0))
            {
                return journeys.Select(_ => (string?)null).ToList();
            }

            if (tokens.Count == journeys.Count && tokens.Count != segments)
            {
                return tokens.Select(t => t.Length == 0 ? null : t).ToList();
            }

            if (tokens.Count != segments)
            {
                return null;
            }

            var perJourney = new List<string?>();
            int start = 0;
            foreach (var journey in journeys)
            {
                var codes = tokens.Skip(start).Take(journey.Length).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (codes.Count > 1)
                {
                    return null;
                }

                perJourney.Add(codes.FirstOrDefault());
                start += journey.Length;
            }

            return perJourney;
        }

        /// <summary><c>MealType</c> is one code per segment across all journeys, in order.</summary>
        private static List<string?>? Meals(List<string> tokens, IReadOnlyList<FlightInfo[]> journeys)
        {
            int segments = journeys.Sum(j => j.Length);
            if (tokens.All(t => t.Length == 0))
            {
                return Enumerable.Range(0, segments).Select(_ => (string?)null).ToList();
            }

            return tokens.Count == segments ? tokens.Select(t => t.Length == 0 ? null : t).ToList() : null;
        }

        /// <summary>
        /// Seats from <c>liPaxSeatInfo</c> (seat and "ORIGIN-DESTINATION"), else <c>SeatInfo</c> ("12A(DEL-BOM)|…"); "NoSeat"
        /// is none. A seat without a segment is read only on a one-segment trip.
        /// </summary>
        private static List<string?>? Seats(FlightPassenger passenger, IReadOnlyList<FlightInfo[]> journeys)
        {
            var segments = journeys.SelectMany(j => j).ToList();
            var chosen = (passenger.liPaxSeatInfo ?? new List<PaxSeatInfo>())
                .Where(s => s != null && IsSeat(s.SeatNo))
                .Select(s => (Seat: s.SeatNo.Trim().ToUpperInvariant(), Segment: (string?)s.Segment))
                .ToList();
            if (chosen.Count == 0)
            {
                chosen = SeatsFromText(passenger.SeatInfo);
            }

            var seats = segments.Select(_ => (string?)null).ToList();
            foreach (var (seat, segment) in chosen)
            {
                int index = string.IsNullOrWhiteSpace(segment)
                    ? (segments.Count == 1 ? 0 : -1)
                    : SegmentIndex(segments, segment.Trim());
                if (index < 0 || seats[index] != null)
                {
                    return null;
                }

                seats[index] = seat;
            }

            return seats;
        }

        private static List<(string Seat, string? Segment)> SeatsFromText(string? text) =>
            (text ?? string.Empty).Split(SeatListSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part =>
                {
                    int open = part.IndexOf(SegmentOpen);
                    return open < 0 ? (part, (string?)null) : (part[..open].Trim(), part[(open + 1)..].TrimEnd(SegmentClose).Trim());
                })
                .Where(s => IsSeat(s.Item1))
                .Select(s => (s.Item1.ToUpperInvariant(), s.Item2))
                .ToList();

        private static bool IsSeat(string? seat) => !string.IsNullOrWhiteSpace(seat) && !string.Equals(seat.Trim(), NoSeat, StringComparison.OrdinalIgnoreCase);

        private static List<string> Tokens(string? list) =>
            string.IsNullOrWhiteSpace(list) ? new List<string>() : list.Split(ListSeparator).Select(t => t.Trim().ToUpperInvariant()).ToList();

        /// <summary>dotREZ's gender name, or null when none is given.</summary>
        internal static string? GenderName(Gender gender) => gender switch
        {
            Gender.Male => "Male",
            Gender.Female => "Female",
            _ => null
        };

        /// <summary>The digits of a phone number ("+91 98400-12345" → "919840012345").</summary>
        internal static string Digits(string? phone) => new((phone ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
    }
}
