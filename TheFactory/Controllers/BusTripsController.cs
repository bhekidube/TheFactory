using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Identity.Client;
using Microsoft.Extensions.Caching.Memory;
using System.Data;
using TheFactory.Services;

[ApiController]
[Route("api/[controller]")]
public class BusTripsController : ControllerBase
{
    private static readonly ConcurrentDictionary<string, byte> TimetableCacheKeys = new();
    private static readonly object TimetableCacheSync = new();
    private static long _timetableCacheVersion;
    private readonly AppDbContext _context;
    private readonly IConfiguration _configuration;
    private readonly SqlConnectionService _sqlService;
    private readonly IMemoryCache _memoryCache;
    private readonly IScheduleSettingsService _scheduleSettingsService;
    private readonly ILogger<BusTripsController> _logger;

    public BusTripsController(
        AppDbContext context,
        IConfiguration configuration,
        SqlConnectionService sqlService,
        IMemoryCache memoryCache,
        IScheduleSettingsService scheduleSettingsService,
        ILogger<BusTripsController> logger)
    {
        _context = context;
        _configuration = configuration;
        _sqlService = sqlService;
        _memoryCache = memoryCache;
        _scheduleSettingsService = scheduleSettingsService;
        _logger = logger;
    }

    // [HttpGet]
    // public async Task<ActionResult<IEnumerable<Route>>> GetBusTrips()
    // {
    //     // var conn = await UseSqlConnection();
    //     // var command = new SqlCommand("SELECT * FROM BusTrips", conn);
    //     // var reader = await command.ExecuteReaderAsync();
    //     // var trips = new List<Route>();
    //     // while (await reader.ReadAsync())
    //     // {
    //     //     trips.Add(new Route
    //     //     {
    //     //         Operator = reader.GetString(0),
    //     //         From = reader.GetString(1),
    //     //         To = reader.GetString(2),
    //     //         DepartureDateTime = reader.GetString(3),
    //     //         ArrivalDateTime = reader.GetString(4)
    //     //     });
    //     // }
    //     // await conn.CloseAsync();
    //     // return trips;


    //     // var accessToken = await GetAccessToken();
    //     // UseSqlConnection();////// TESTING
    //     // var conn = _context.Database.GetDbConnection();
    //     // if (conn is SqlConnection sqlConn)
    //     // {
    //     //     sqlConn.AccessToken = accessToken;
    //     // }


    //     // await conn.CloseAsync();
    //     // return trips;


    //     // var accessToken = await GetAccessToken();       
    //     // UseSqlConnection();////// TESTING
    //     // var conn = _context.Database.GetDbConnection();
    //     // if (conn is SqlConnection sqlConn)
    //     // {
    //     //     sqlConn.AccessToken = accessToken;
    //     // }

    //     // // Use async EF Core call
    //     // var trips = await new Task<ActionResult<IEnumerable<Route>>>().tolistasync;
    //     // return trips;

    //     // return await new Task<ActionResult<IEnumerable<Route>>>();

    // }

    private async Task<string> GetAccessToken()
    {
        var tenantId = "00159d0c-a64d-4739-91a6-442253d89666";
        var clientId = "3e58a20c-ffee-49ff-8be0-7156d4fb1deb";
        var clientSecret = _configuration["AzureSqlClientSecret"]; // Fetched securely from Key Vault
        var sqlResource = "https://database.windows.net/";

        var app = ConfidentialClientApplicationBuilder.Create(clientId)
            .WithClientSecret(clientSecret)
            .WithAuthority(new Uri($"https://login.microsoftonline.com/{tenantId}"))
            .Build();

        var result = await app.AcquireTokenForClient(new[] { sqlResource + "/.default" }).ExecuteAsync();
        return result.AccessToken;
    }

    private async Task<SqlConnection> GetSqlConnection()
    {
        return await _sqlService.GetSqlConnectionAsync();
    }

    private async Task<IActionResult?> ValidateCurrentOperatorAsync(SqlConnection connection, int userId, int requestedOperatorId, string operationName)
    {
        if (userId <= 0)
        {
            return new BadRequestObjectResult(new { error = $"{operationName} requires a valid current user context." });
        }

        var currentOperatorId = await OperatorScopeValidator.ResolveCurrentOperatorIdAsync(connection, userId);
        if (!currentOperatorId.HasValue)
        {
            return new ForbidResult();
        }

        if (!OperatorScopeValidator.ValidateOperatorMutationScope(requestedOperatorId, currentOperatorId.Value))
        {
            return new ObjectResult(new { error = OperatorScopeValidator.GetOperatorScopeErrorMessage(requestedOperatorId, currentOperatorId.Value) })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
        }

        return null;
    }

    public static DataTable GetTableFromProcedure(string tableName, SqlConnection connection)
    {

        // Create a new DataTable to hold the results
        DataTable dataTable = new DataTable();

        using (connection)
        {
            // Open the connection
            connection.Open();

            // Create a command object for the stored procedure
            using (SqlCommand command = new SqlCommand("dbo.DynamicSelectFromTable", connection))
            {
                // Indicate that the command type is a stored procedure
                command.CommandType = CommandType.StoredProcedure;

                // Add the parameter for the table name
                command.Parameters.Add(new SqlParameter("@TableName", SqlDbType.NVarChar, 128));
                command.Parameters["@TableName"].Value = tableName;

                // Use a SqlDataAdapter to fill the DataTable
                using (SqlDataAdapter adapter = new SqlDataAdapter(command))
                {
                    adapter.Fill(dataTable);
                }
            }
        }
        return dataTable; 
    }

    // public DataTable GetTripsFromStoredProcedure(SqlConnection connection)
    // {
    //     DataTable dataTable = new DataTable();

    //     using (SqlCommand command = new SqlCommand("dbo.GetEmployeesAndProjectsByDepartment", connection))
    //     {
    //         command.CommandType = CommandType.StoredProcedure;
    //         command.Parameters.AddWithValue("@DepartmentName", departmentName);

    //         using (SqlDataAdapter adapter = new SqlDataAdapter(command))
    //         {
    //             connection.Open();
    //             adapter.Fill(dataTable);
    //         }
    //     }
    //     return dataTable;
    // }


    [HttpPost("InsertRoute")]
    public async Task<IActionResult> InsertRoute([FromBody] RouteInsertModel model)
    {
        try
        {
            using (var conn = await GetSqlConnection())
            {
                var validationResult = await ValidateCurrentOperatorAsync(conn, model.CreatedBy, model.OperatorId, "Route creation");
                if (validationResult != null)
                {
                    return validationResult;
                }

                using (var command = new SqlCommand("dbo.InsertRoute", conn))
                {
                    command.CommandType = CommandType.StoredProcedure;
                    command.Parameters.AddWithValue("@OperatorId", model.OperatorId);
                    command.Parameters.AddWithValue("@FromId", model.FromId);
                    command.Parameters.AddWithValue("@ToId", model.ToId);
                    command.Parameters.AddWithValue("@CreatedBy", model.CreatedBy);

                    var result = await command.ExecuteNonQueryAsync();
                    return Ok(new { RowsAffected = result, operatorId = model.OperatorId });
                }
            }
        }
        catch (SqlException ex)
        {
            // Log exception as needed
            return StatusCode(500, new { error = "A database error occurred.", details = ex.Message });
        }
        catch (Exception ex)
        {
            // Log exception as needed
            return StatusCode(500, new { error = "An unexpected error occurred.", details = ex.Message });
        }
    }

    [HttpPost("InsertRouteTrip")]
    public async Task<IActionResult> InsertRouteTrip([FromBody] RouteTripInsertModel model)
    {
        try
        {
            using (var conn = await GetSqlConnection())
            {
                var routeOperatorId = await OperatorScopeValidator.ResolveRouteOperatorIdAsync(conn, model.RouteId);
                if (!routeOperatorId.HasValue)
                {
                    return BadRequest(new { error = "The selected route does not exist." });
                }

                var validationResult = await ValidateCurrentOperatorAsync(conn, model.CreatedBy, routeOperatorId.Value, "Route trip creation");
                if (validationResult != null)
                {
                    return validationResult;
                }

                using (var command = new SqlCommand(@"
                    INSERT INTO [dbo].[RouteTrip] 
                        ([RouteId], [DepartureDateTime], [ArrivalDateTime], [Price], [CreatedBy], [CreatedDate], [UpdatedBy], [UpdatedDate], [Notes], [Active])
                    VALUES 
                        (@RouteId, @DepartureDateTime, @ArrivalDateTime, @Price, @CreatedBy, GETDATE(), @UpdatedBy, @UpdatedDate, @Notes, @Active);
                    SELECT SCOPE_IDENTITY();
                ", conn))
                {
                    command.Parameters.AddWithValue("@RouteId", model.RouteId);
                    command.Parameters.AddWithValue("@DepartureDateTime", model.DepartureDateTime);
                    command.Parameters.AddWithValue("@ArrivalDateTime", model.ArrivalDateTime);
                    command.Parameters.AddWithValue("@Price", model.Price);
                    command.Parameters.AddWithValue("@CreatedBy", model.CreatedBy);
                    command.Parameters.AddWithValue("@UpdatedBy", (object?)model.UpdatedBy ?? DBNull.Value);
                    command.Parameters.AddWithValue("@UpdatedDate", (object?)model.UpdatedDate ?? DBNull.Value);
                    command.Parameters.AddWithValue("@Notes", (object?)model.Notes ?? DBNull.Value);
                    command.Parameters.AddWithValue("@Active", model.Active);

                    var insertedId = Convert.ToInt32(await command.ExecuteScalarAsync());
                    EvictTimetableCache();
                    return Ok(new { TripId = insertedId, operatorId = routeOperatorId.Value });
                }
            }
        }
        catch (SqlException ex)
        {
            // Log exception as needed
            return StatusCode(500, new { error = "A database error occurred.", details = ex.Message });
        }
        catch (Exception ex)
        {
            // Log exception as needed
            return StatusCode(500, new { error = "An unexpected error occurred.", details = ex.Message });
        }
    }

    [HttpPut("UpdateRouteTrip")]
    public async Task<IActionResult> UpdateRouteTrip(
        [FromBody] RouteTripUpdateModel model,
        CancellationToken cancellationToken)
    {
        try
        {
            using (var conn = await GetSqlConnection())
            {
                var routeTripOperatorId = await OperatorScopeValidator.ResolveRouteTripOperatorIdAsync(conn, model.TripId);
                if (!routeTripOperatorId.HasValue)
                {
                    return BadRequest(new { error = "The selected trip does not exist." });
                }

                var isSystemAdmin = await _scheduleSettingsService.IsSystemAdminAsync(model.UpdatedBy, cancellationToken);
                if (!isSystemAdmin)
                {
                    var validationResult = await ValidateCurrentOperatorAsync(conn, model.UpdatedBy, routeTripOperatorId.Value, "Route trip update");
                    if (validationResult != null)
                    {
                        return validationResult;
                    }
                }

                using (var command = new SqlCommand(@"
                    UPDATE [dbo].[RouteTrip]
                    SET
                        DepartureDateTime = @DepartureDateTime,
                        ArrivalDateTime = @ArrivalDateTime,
                        Price = @Price,
                        Notes = @Notes,
                        Active = @Active,
                        UpdatedBy = @UpdatedBy,
                        UpdatedDate = GETDATE()
                    WHERE TripId = @TripId
                ", conn))
                {
                    command.Parameters.AddWithValue("@TripId", model.TripId);
                    command.Parameters.AddWithValue("@DepartureDateTime", model.DepartureDateTime);
                    command.Parameters.AddWithValue("@ArrivalDateTime", model.ArrivalDateTime);
                    command.Parameters.AddWithValue("@Price", model.Price);
                    command.Parameters.AddWithValue("@Notes", (object?)model.Notes ?? DBNull.Value);
                    command.Parameters.AddWithValue("@Active", model.Active);
                    command.Parameters.AddWithValue("@UpdatedBy", model.UpdatedBy);

                    var rowsAffected = await command.ExecuteNonQueryAsync();
                    if (rowsAffected > 0)
                    {
                        EvictTimetableCache();
                    }
                    return Ok(new { RowsAffected = rowsAffected, operatorId = routeTripOperatorId.Value });
                }
            }
        }
        catch (SqlException ex)
        {
            _logger.LogError(ex, "Database error updating route trip {TripId}", model.TripId);
            return StatusCode(500, new { error = "A database error occurred." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error updating route trip {TripId}", model.TripId);
            return StatusCode(500, new { error = "An unexpected error occurred." });
        }
    }

    [HttpGet("whoami")]
    public async Task<IActionResult> WhoAmI()
    {
        using (var conn = await GetSqlConnection())
        using (var command = new SqlCommand("SELECT SUSER_SNAME()", conn))
        {
            var user = (string)await command.ExecuteScalarAsync();
            return Ok(new { SqlUser = user });
        }
    }

    [HttpGet("GetTripsByRoute/{routeId}")]
    public async Task<IActionResult> GetTripsByRoute(int routeId)
    {
        try
        {
            var trips = new List<RouteTripDto>();
            using (var conn = await GetSqlConnection())
            using (var command = new SqlCommand(@"
                SELECT 
                    TripId,
                    RouteId,
                    DepartureDateTime,
                    ArrivalDateTime,
                    Price,
                    CreatedBy,
                    CreatedDate,
                    UpdatedBy,
                    UpdatedDate,
                    Notes,
                    Active
                FROM [dbo].[RouteTrip]
                WHERE RouteId = @RouteId
                ORDER BY DepartureDateTime DESC
            ", conn))
            {
                command.Parameters.AddWithValue("@RouteId", routeId);

                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        trips.Add(new RouteTripDto
                        {
                            TripId = reader.GetInt32(0),
                            RouteId = reader.GetInt32(1),
                            DepartureDateTime = reader.GetDateTime(2),
                            ArrivalDateTime = reader.GetDateTime(3),
                            Price = reader.GetDecimal(4),
                            CreatedBy = reader.GetInt32(5),
                            CreatedDate = reader.GetDateTime(6),
                            UpdatedBy = reader.IsDBNull(7) ? (int?)null : reader.GetInt32(7),
                            UpdatedDate = reader.IsDBNull(8) ? (DateTime?)null : reader.GetDateTime(8),
                            Notes = reader.IsDBNull(9) ? null : reader.GetString(9),
                            Active = reader.GetBoolean(10)
                        });
                    }
                }
            }
            return Ok(trips);
        }
        catch (SqlException ex)
        {
            return StatusCode(500, new { error = "A database error occurred.", details = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = "An unexpected error occurred.", details = ex.Message });
        }
    }

    [HttpGet("GetRouteTrips")]
    public async Task<IActionResult> GetRouteTrips([FromQuery] DateTime departureDate, [FromQuery] int fromId, [FromQuery] int toId)
    {
        try
        {
            var cacheKey = $"timetable_{fromId}_{toId}_{departureDate:yyyy-MM-dd}";
            if (_memoryCache.TryGetValue(cacheKey, out List<TimetableSearchRowDto>? cachedTrips))
            {
                return Ok(cachedTrips);
            }

            var cacheVersion = Volatile.Read(ref _timetableCacheVersion);
            var trips = new List<TimetableSearchRowDto>();
            using (var conn = await GetSqlConnection())
            using (var command = new SqlCommand(@"
                SELECT 
                    RT.TripId,
                    RT.RouteId,
                    CASE WHEN RT.Notes LIKE '%Daily%' THEN DATEADD(SECOND, DATEDIFF(SECOND, 0, CAST(RT.DepartureDateTime AS time)), CAST(@DepartureDate AS datetime)) ELSE RT.DepartureDateTime END AS DepartureDateTime,
                    RT.ArrivalDateTime,
                    RT.Price,
                    RT.Notes,
                    RT.Active,
                    O.Name AS OperatorName,
                    CASE WHEN (CASE WHEN RT.Notes LIKE '%Daily%' THEN DATEADD(SECOND, DATEDIFF(SECOND, 0, CAST(RT.DepartureDateTime AS time)), CAST(@DepartureDate AS datetime)) ELSE RT.DepartureDateTime END) < GETDATE() THEN 'Departed' ELSE 'Available' END AS Status
                FROM [dbo].[RouteTrip] RT
                INNER JOIN [ROUTE] R ON RT.RouteId = R.RouteId
                INNER JOIN Operator O ON O.OperatorId = R.OperatorId
                INNER JOIN [Location] toL ON R.ToId = toL.LocationId
                INNER JOIN [Location] fromL on r.FromId = fromL.LocationId
                WHERE 
                    (CAST(RT.DepartureDateTime AS DATE) = CAST(@DepartureDate AS DATE) OR RT.Notes LIKE '%Daily%')
                    AND RT.Active = 1
                    AND fromL.TownId IN (SELECT TownId FROM LOCATION WHERE LocationId = @FromId)
                    AND toL.TownId IN (SELECT TownId FROM LOCATION WHERE LocationId = @ToId)
                ORDER BY DATEADD(SECOND, DATEDIFF(SECOND, 0, CAST(RT.DepartureDateTime AS time)), CAST(@DepartureDate AS datetime)) ASC
            ", conn))
            {
                command.Parameters.AddWithValue("@DepartureDate", departureDate.Date);
                command.Parameters.AddWithValue("@FromId", fromId);
                command.Parameters.AddWithValue("@ToId", toId);

                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        trips.Add(new TimetableSearchRowDto
                        {
                            TripId = reader.GetInt32(0),
                            RouteId = reader.GetInt32(1),
                            DepartureDateTime = reader.GetDateTime(2),
                            ArrivalDateTime = reader.GetDateTime(3),
                            Price = reader.GetDecimal(4),
                            Notes = reader.IsDBNull(5) ? null : reader.GetString(5),
                            Active = reader.GetBoolean(6),
                            OperatorName = reader.GetString(7),
                            Status = reader.GetString(8)
                        });
                    }
                }
            }

            var cacheOptions = new MemoryCacheEntryOptions()
                .SetAbsoluteExpiration(TimeSpan.FromSeconds(30))
                .RegisterPostEvictionCallback(static (key, _, _, _) =>
                {
                    if (key is string evictedKey)
                    {
                        TimetableCacheKeys.TryRemove(evictedKey, out _);
                    }
                });
            lock (TimetableCacheSync)
            {
                if (cacheVersion == _timetableCacheVersion)
                {
                    TimetableCacheKeys.TryAdd(cacheKey, 0);
                    _memoryCache.Set(cacheKey, trips, cacheOptions);
                }
            }
            return Ok(trips);
        }
        catch (SqlException ex)
        {
            return StatusCode(500, new { error = "A database error occurred.", details = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = "An unexpected error occurred.", details = ex.Message });
        }
    }

    [HttpGet("GetRouteTripsByOperatorId")]
    public async Task<IActionResult> GetRouteTripsByOperatorId([FromQuery] int operatorId, [FromQuery] DateTime departureDate, [FromQuery] int fromId, [FromQuery] int toId)
    {
        try
        {
            var trips = new List<object>();
            using (var conn = await GetSqlConnection())
            using (var command = new SqlCommand(@"
                SELECT 
                    FORMAT(GETDATE(), 'MMM d, yyyy') AS FormattedDate,
                    RT.TripId,
                    RT.RouteId,
                    CASE WHEN RT.Notes LIKE '%Daily%' THEN DATEADD(SECOND, DATEDIFF(SECOND, 0, CAST(RT.DepartureDateTime AS time)), CAST(@DepartureDate AS datetime)) ELSE RT.DepartureDateTime END AS DepartureDateTime,
                    RT.ArrivalDateTime,
                    RT.Price,
                    RT.CreatedBy,
                    RT.CreatedDate,
                    RT.UpdatedBy,
                    RT.UpdatedDate,
                    RT.Notes,
                    RT.Active,
                    R.RouteId AS Route_RouteId,
                    O.OperatorId AS Operator_OperatorId,
                    O.Name AS OperatorName,
                    t.Name AS DestinationTown,
                    toL.Name AS DestinationBusStation,
                    frT.Name AS FromTown,
                    toL.Name AS FromBusStation
                FROM [dbo].[RouteTrip] RT
                INNER JOIN [ROUTE] R ON RT.RouteId = R.RouteId
                INNER JOIN Operator O ON O.OperatorId = R.OperatorId
                INNER JOIN [Location] toL on r.ToId = toL.LocationId
                INNER JOIN [Location] fromL on r.FromId = fromL.LocationId
                INNER JOIN [Town] T ON T.TownId = toL.TownId
                INNER JOIN [Town] frT ON frT.TownId = fromL.TownId
                WHERE 
                    O.OperatorId = @OperatorId
                    AND (CAST(RT.DepartureDateTime AS DATE) = CAST(@DepartureDate AS DATE) OR RT.Notes LIKE '%Daily%')
                    AND rt.Active = 1
                    AND fromL.TownId IN (SELECT TownId FROM LOCATION WHERE LocationId = @FromId) 
                    AND toL.TownId IN (SELECT TownId FROM LOCATION WHERE LocationId = @ToId)
                ORDER BY DATEADD(SECOND, DATEDIFF(SECOND, 0, CAST(RT.DepartureDateTime AS time)), CAST(@DepartureDate AS datetime)) ASC
            ", conn))
            {
                command.Parameters.AddWithValue("@OperatorId", operatorId);
                command.Parameters.AddWithValue("@DepartureDate", departureDate.Date);
                command.Parameters.AddWithValue("@FromId", fromId);
                command.Parameters.AddWithValue("@ToId", toId);

                using (var reader = await command.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        trips.Add(new
                        {
                            FormattedDate = reader.GetString(0),
                            TripId = reader.GetInt32(1),
                            RouteId = reader.GetInt32(2),
                            DepartureDateTime = reader.GetDateTime(3),
                            ArrivalDateTime = reader.GetDateTime(4),
                            Price = reader.GetDecimal(5),
                            CreatedBy = reader.GetInt32(6),
                            CreatedDate = reader.GetDateTime(7),
                            UpdatedBy = reader.IsDBNull(8) ? (int?)null : reader.GetInt32(8),
                            UpdatedDate = reader.IsDBNull(9) ? (DateTime?)null : reader.GetDateTime(9),
                            Notes = reader.IsDBNull(10) ? null : reader.GetString(10),
                            Active = reader.GetBoolean(11),
                            Route_RouteId = reader.GetInt32(12),
                            Operator_OperatorId = reader.GetInt32(13),
                            OperatorName = reader.GetString(14),
                            DestinationTown = reader.GetString(15),
                            DestinationBusStation = reader.GetString(16)
                        });
                    }
                }
            }
            return Ok(trips);
        }
        catch (SqlException ex)
        {
            return StatusCode(500, new { error = "A database error occurred.", details = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = "An unexpected error occurred.", details = ex.Message });
        }
    }

    private void EvictTimetableCache()
    {
        lock (TimetableCacheSync)
        {
            Interlocked.Increment(ref _timetableCacheVersion);
            foreach (var cacheKey in TimetableCacheKeys.Keys)
            {
                _memoryCache.Remove(cacheKey);
            }
        }
    }

    [HttpPost("InsertRouteTripTicketPrice")]
    public async Task<IActionResult> InsertRouteTripTicketPrice([FromBody] RouteTripTicketPriceInsertModel model)
    {
        try
        {
            using (var conn = await GetSqlConnection())
            {
                var routeTripOperatorId = await OperatorScopeValidator.ResolveRouteTripOperatorIdAsync(conn, model.RouteTripId);
                if (!routeTripOperatorId.HasValue)
                {
                    return BadRequest(new { error = "The selected trip does not exist." });
                }

                var validationResult = await ValidateCurrentOperatorAsync(conn, model.CreatedBy, model.OperatorId, "Ticket price creation");
                if (validationResult != null)
                {
                    return validationResult;
                }

                if (routeTripOperatorId.Value != model.OperatorId)
                {
                    return Forbid();
                }

                using (var command = new SqlCommand(@"
                    INSERT INTO [dbo].[RouteTripTicketPrice] (
                        OperatorId,
                        RouteTripId,
                        Price,
                        Currency,
                        StartDate,
                        EndDate,
                        EffectiveDate,
                        Active
                    )
                    VALUES (
                        @OperatorId,
                        @RouteTripId,
                        @Price,
                        @Currency,
                        @StartDate,
                        @EndDate,
                        SYSUTCDATETIME(),
                        @Active
                    );
                    SELECT SCOPE_IDENTITY();
                ", conn))
                {
                    command.Parameters.AddWithValue("@OperatorId", model.OperatorId);
                    command.Parameters.AddWithValue("@RouteTripId", model.RouteTripId);
                    command.Parameters.AddWithValue("@Price", model.Price);
                    command.Parameters.AddWithValue("@Currency", model.Currency);
                    command.Parameters.AddWithValue("@StartDate", model.StartDate);
                    command.Parameters.AddWithValue("@EndDate", (object?)model.EndDate ?? DBNull.Value);
                    command.Parameters.AddWithValue("@Active", model.Active);

                    var insertedId = Convert.ToInt32(await command.ExecuteScalarAsync());
                    return Ok(new { RouteTripTicketPriceId = insertedId, operatorId = model.OperatorId });
                }
            }
        }
        catch (SqlException ex)
        {
            // Unique constraint violation (duplicate for same OperatorId, RouteTripId, Currency, StartDate)
            if (ex.Number == 2627 || ex.Number == 2601)
            {
                return BadRequest(new { error = "A ticket price for this operator, trip, currency, and start date already exists." });
            }
            return StatusCode(500, new { error = "A database error occurred.", details = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = "An unexpected error occurred.", details = ex.Message });
        }
    }
}

public sealed class TimetableSearchRowDto
{
    public int TripId { get; init; }
    public int RouteId { get; init; }
    public DateTime DepartureDateTime { get; init; }
    public DateTime ArrivalDateTime { get; init; }
    public decimal Price { get; init; }
    public string? Notes { get; init; }
    public bool Active { get; init; }
    public required string OperatorName { get; init; }
    public required string Status { get; init; }
}

// Place this model in the same file or in a shared models file
public class RouteTripInsertModel
{
    public int RouteId { get; set; }
    public DateTime DepartureDateTime { get; set; }
    public DateTime ArrivalDateTime { get; set; }
    public decimal Price { get; set; }
    public int CreatedBy { get; set; }
    public int? UpdatedBy { get; set; }
    public DateTime? UpdatedDate { get; set; }
    public string? Notes { get; set; }
    public bool Active { get; set; }
}

// DTO for returning trip data
public class RouteTripDto
{
    public int TripId { get; set; }
    public int RouteId { get; set; }
    public DateTime DepartureDateTime { get; set; }
    public DateTime ArrivalDateTime { get; set; }
    public decimal Price { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; }
    public int? UpdatedBy { get; set; }
    public DateTime? UpdatedDate { get; set; }
    public string? Notes { get; set; }
    public bool Active { get; set; }
}

// Place this model in the same file or in a shared models file
public class RouteTripUpdateModel
{
    public int TripId { get; set; }
    public DateTime DepartureDateTime { get; set; }
    public DateTime ArrivalDateTime { get; set; }
    public decimal Price { get; set; }
    public string? Notes { get; set; }
    public bool Active { get; set; }
    public int UpdatedBy { get; set; }
}

// Place this model in the same file or in a shared models file
public class RouteTripTicketPriceInsertModel
{
    public int OperatorId { get; set; }
    public int RouteTripId { get; set; }
    public int CreatedBy { get; set; }
    public decimal Price { get; set; }
    public string Currency { get; set; } = "ZAR";
    public DateTime StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public bool Active { get; set; } = true;
}