namespace TheFactory.Contracts;

/// <summary>Represents a read-only ticketed trip in a traveler's history.</summary>
public sealed record PastTripResponse(
    int TicketId,
    int TravelerUserId,
    int TripId,
    DateTime ServiceDate,
    string OperatorName,
    string Origin,
    string Destination,
    DateTime ScheduledDepartureDateTime,
    DateTime ScheduledArrivalDateTime,
    DateTimeOffset? ActualDepartureDateTime,
    DateTimeOffset? ActualArrivalDateTime,
    decimal Price,
    string Status);
