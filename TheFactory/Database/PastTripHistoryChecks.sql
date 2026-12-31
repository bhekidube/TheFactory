/*
    Safe, repeatable preflight/index script for the existing Ticket and TripHistory tables.
    The application database owns these tables; their full CREATE TABLE definitions are not
    present in this repository, so this script validates the required columns and only adds
    supporting indexes. Reconcile any missing columns against the deployed database before
    running the application query.
*/
IF OBJECT_ID(N'dbo.Ticket', N'U') IS NULL
    THROW 51000, 'Required table dbo.Ticket does not exist.', 1;

IF OBJECT_ID(N'dbo.TripHistory', N'U') IS NULL
    THROW 51001, 'Required table dbo.TripHistory does not exist.', 1;
GO

IF EXISTS (
    SELECT required.ColumnName
    FROM (VALUES
        (N'TicketId'),
        (N'UserId'),
        (N'RouteTripId'),
        (N'TripServiceDate'),
        (N'Price')
    ) AS required(ColumnName)
    WHERE COL_LENGTH(N'dbo.Ticket', required.ColumnName) IS NULL
)
    THROW 51002, 'dbo.Ticket is missing one or more required columns: TicketId, UserId, RouteTripId, TripServiceDate, Price.', 1;

IF EXISTS (
    SELECT required.ColumnName
    FROM (VALUES
        (N'TripId'),
        (N'ServiceDate'),
        (N'ActualDepartureDateTime'),
        (N'ActualArrivalDateTime')
    ) AS required(ColumnName)
    WHERE COL_LENGTH(N'dbo.TripHistory', required.ColumnName) IS NULL
)
    THROW 51003, 'dbo.TripHistory is missing one or more required columns: TripId, ServiceDate, ActualDepartureDateTime, ActualArrivalDateTime.', 1;

IF EXISTS (
    SELECT 1
    FROM sys.columns AS c
    INNER JOIN sys.types AS t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N'dbo.TripHistory')
      AND c.name IN (N'ActualDepartureDateTime', N'ActualArrivalDateTime')
      AND t.name <> N'datetimeoffset'
)
    THROW 51004, 'dbo.TripHistory actual-time columns must use datetimeoffset to preserve their stored offsets.', 1;
GO

IF OBJECT_ID(N'dbo.Ticket', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.Ticket', N'UserId') IS NOT NULL
   AND COL_LENGTH(N'dbo.Ticket', N'TripServiceDate') IS NOT NULL
   AND COL_LENGTH(N'dbo.Ticket', N'TicketId') IS NOT NULL
   AND COL_LENGTH(N'dbo.Ticket', N'RouteTripId') IS NOT NULL
   AND COL_LENGTH(N'dbo.Ticket', N'Price') IS NOT NULL
   AND NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Ticket')
      AND name = N'IX_Ticket_User_ServiceDate'
)
BEGIN
    CREATE INDEX IX_Ticket_User_ServiceDate
        ON dbo.Ticket (UserId, TripServiceDate)
        INCLUDE (TicketId, RouteTripId, Price);
END;
GO

IF OBJECT_ID(N'dbo.TripHistory', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.TripHistory', N'TripId') IS NOT NULL
   AND COL_LENGTH(N'dbo.TripHistory', N'ServiceDate') IS NOT NULL
   AND COL_LENGTH(N'dbo.TripHistory', N'ActualDepartureDateTime') IS NOT NULL
   AND COL_LENGTH(N'dbo.TripHistory', N'ActualArrivalDateTime') IS NOT NULL
   AND NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.TripHistory')
      AND name = N'IX_TripHistory_Trip_ServiceDate'
)
BEGIN
    CREATE INDEX IX_TripHistory_Trip_ServiceDate
        ON dbo.TripHistory (TripId, ServiceDate)
        INCLUDE (ActualDepartureDateTime, ActualArrivalDateTime);
END;
GO

IF OBJECT_ID(N'dbo.ArchiveDueTripHistory', N'P') IS NULL
    PRINT 'dbo.ArchiveDueTripHistory is not defined in this repository or database. TripHistoryArchiveService expects this procedure; obtain its approved definition separately.';
ELSE
    PRINT 'dbo.ArchiveDueTripHistory exists. Its definition is not maintained in this repository.';
GO
