using TheFactory.Contracts;

namespace TheFactory.Services;

public interface IPastTripService
{
    Task<IReadOnlyList<PastTripResponse>> GetPastTripsAsync(
        int? userId,
        int? operatorId,
        DateTime fromDate,
        DateTime toDate,
        CancellationToken cancellationToken);
}
