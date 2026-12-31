using System.Data;
using Microsoft.Data.SqlClient;
using TheFactory.Contracts;

namespace TheFactory.Services;

public sealed class PastTripService(SqlConnectionService sqlConnectionService) : IPastTripService
{
    public async Task<IReadOnlyList<PastTripResponse>> GetPastTripsAsync(
        int? userId,
        int? operatorId,
        DateTime fromDate,
        DateTime toDate,
        CancellationToken cancellationToken)
    {
        using var connection = await sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        using var command = new SqlCommand(
            @"SELECT T.TicketId,
                     T.UserId,
                     RT.TripId,
                     T.TripServiceDate,
                     O.Name AS OperatorName,
                     FromLocation.Name AS Origin,
                     ToLocation.Name AS Destination,
                     Schedule.ScheduledDepartureDateTime,
                     Schedule.ScheduledArrivalDateTime,
                     H.ActualDepartureDateTime,
                     H.ActualArrivalDateTime,
                     T.Price,
                     CASE WHEN H.TripId IS NULL THEN N'Ticketed' ELSE N'Archived' END AS Status
              FROM dbo.Ticket AS T
              INNER JOIN dbo.RouteTrip AS RT ON RT.TripId = T.RouteTripId
              INNER JOIN dbo.[Route] AS R ON R.RouteId = RT.RouteId
              INNER JOIN dbo.Operator AS O ON O.OperatorId = R.OperatorId
              INNER JOIN dbo.[Location] AS FromLocation ON FromLocation.LocationId = R.FromId
              INNER JOIN dbo.[Location] AS ToLocation ON ToLocation.LocationId = R.ToId
              CROSS APPLY (
                  SELECT CASE
                             WHEN RT.Notes LIKE N'%Daily%'
                                 THEN DATEADD(SECOND,
                                      DATEDIFF(SECOND, CAST('00:00:00' AS time), CAST(RT.DepartureDateTime AS time)),
                                      CAST(T.TripServiceDate AS datetime2))
                             ELSE RT.DepartureDateTime
                         END AS ScheduledDepartureDateTime
              ) AS Departure
              CROSS APPLY (
                  SELECT Departure.ScheduledDepartureDateTime,
                         CASE
                             WHEN RT.Notes LIKE N'%Daily%'
                                 THEN DATEADD(SECOND,
                                      DATEDIFF(SECOND, RT.DepartureDateTime, RT.ArrivalDateTime),
                                      Departure.ScheduledDepartureDateTime)
                             ELSE RT.ArrivalDateTime
                         END AS ScheduledArrivalDateTime
              ) AS Schedule
              LEFT JOIN dbo.TripHistory AS H
                  ON H.TripId = RT.TripId
                 AND H.ServiceDate = T.TripServiceDate
              WHERE T.TripServiceDate >= @FromDate
                AND T.TripServiceDate <= @ToDate
                AND T.UserId IS NOT NULL
                AND (@UserId IS NULL OR T.UserId = @UserId)
                AND (@OperatorId IS NULL OR R.OperatorId = @OperatorId)
              ORDER BY T.TripServiceDate DESC, Schedule.ScheduledDepartureDateTime DESC, T.TicketId DESC;",
            connection);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId.HasValue ? userId.Value : DBNull.Value;
        command.Parameters.Add("@OperatorId", SqlDbType.Int).Value = operatorId.HasValue ? operatorId.Value : DBNull.Value;
        command.Parameters.Add("@FromDate", SqlDbType.Date).Value = fromDate.Date;
        command.Parameters.Add("@ToDate", SqlDbType.Date).Value = toDate.Date;

        var trips = new List<PastTripResponse>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            trips.Add(new PastTripResponse(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetDateTime(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetDateTime(7),
                reader.GetDateTime(8),
                reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9),
                reader.IsDBNull(10) ? null : reader.GetFieldValue<DateTimeOffset>(10),
                reader.GetDecimal(11),
                reader.GetString(12)));
        }

        return trips;
    }
}
