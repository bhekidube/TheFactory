using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Globalization;
using TheFactory.Contracts;
using TheFactory.Services;

namespace TheFactory.Controllers;

public sealed class CreateSchoolRequest
{
    public string Name { get; set; } = string.Empty;
    public string? LogoUrl { get; set; }
}

public sealed class AssignUserRoleRequest
{
    public int UserId { get; set; }
    public int UserRoleId { get; set; }
}

public sealed class UserLookupResult
{
    public int UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}

[ApiController]
[Route("api")]
public class ReportsController : ControllerBase
{
    private readonly ILearnerService _learnerService;
    private readonly IReportService _reportService;
    private readonly IPdfGeneratorService _pdfGeneratorService;
    private readonly SqlConnectionService _sqlConnectionService;
    private readonly IWebHostEnvironment _environment;

    public ReportsController(
        ILearnerService learnerService,
        IReportService reportService,
        IPdfGeneratorService pdfGeneratorService,
        SqlConnectionService sqlConnectionService,
        IWebHostEnvironment environment)
    {
        _learnerService = learnerService;
        _reportService = reportService;
        _pdfGeneratorService = pdfGeneratorService;
        _sqlConnectionService = sqlConnectionService;
        _environment = environment;
    }

    [HttpGet("schools")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> GetSchools(CancellationToken cancellationToken)
    {
        var schools = new List<object>();

        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        using var command = new SqlCommand(
            @"SELECT Id, Name
              FROM institution.Tenant
              ORDER BY Name ASC;",
            connection);

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            schools.Add(new
            {
                id = reader.GetInt32(0),
                name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1)
            });
        }

        return Ok(schools);
    }

    [HttpPost("schools")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult> CreateSchool([FromBody] CreateSchoolRequest request, CancellationToken cancellationToken)
    {
        if (!IsSystemAdminRequest())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { error = "School name is required." });
        }

        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);

        using var existsCommand = new SqlCommand(
            @"SELECT COUNT(1)
              FROM institution.Tenant
              WHERE Name = @Name;",
            connection);
        existsCommand.Parameters.AddWithValue("@Name", request.Name.Trim());

        var existingCount = Convert.ToInt32(await existsCommand.ExecuteScalarAsync(cancellationToken));
        if (existingCount > 0)
        {
            return BadRequest(new { error = "A tenant with this name already exists." });
        }

        using var idCommand = new SqlCommand("SELECT ISNULL(MAX(Id), 0) + 1 FROM institution.Tenant;", connection);
        var newId = Convert.ToInt32(await idCommand.ExecuteScalarAsync(cancellationToken));

        using var insertCommand = new SqlCommand(
            @"INSERT INTO institution.Tenant (Id, Name, LogoUrl)
              VALUES (@Id, @Name, @LogoUrl);",
            connection);
        insertCommand.Parameters.AddWithValue("@Id", newId);
        insertCommand.Parameters.AddWithValue("@Name", request.Name.Trim());
        insertCommand.Parameters.AddWithValue("@LogoUrl", string.IsNullOrWhiteSpace(request.LogoUrl)
            ? DBNull.Value
            : request.LogoUrl.Trim());

        await insertCommand.ExecuteNonQueryAsync(cancellationToken);

        return Created($"/api/schools/{newId}", new
        {
            id = newId,
            name = request.Name.Trim()
        });
    }

    [HttpGet("userroles")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult> GetUserRoles(CancellationToken cancellationToken)
    {
        if (!IsSystemAdminRequest())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var roles = new List<object>();

        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        using var command = new SqlCommand(
            @"SELECT UserRoleId, Name
              FROM [UserRole]
              ORDER BY Name ASC;",
            connection);

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            roles.Add(new
            {
                userRoleId = reader.GetInt32(0),
                name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1)
            });
        }

        return Ok(roles);
    }

    [HttpGet("userroles/users")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult> SearchUsers([FromQuery] string query, CancellationToken cancellationToken)
    {
        if (!IsSystemAdminRequest())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var searchTerm = query?.Trim();
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return Ok(Array.Empty<UserLookupResult>());
        }

        var results = new List<UserLookupResult>();

        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        using var command = new SqlCommand(
            @"SELECT TOP (10) UserId, Name, Email
              FROM [User]
              WHERE Name LIKE @Search OR Email LIKE @Search
              ORDER BY Name ASC, Email ASC;",
            connection);
        command.Parameters.AddWithValue("@Search", $"%{searchTerm}%");

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new UserLookupResult
            {
                UserId = reader.GetInt32(0),
                Name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                Email = reader.IsDBNull(2) ? string.Empty : reader.GetString(2)
            });
        }

        return Ok(results);
    }

    [HttpGet("admin/users")]
    [ProducesResponseType(typeof(IReadOnlyCollection<AllUsersDirectoryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyCollection<AllUsersDirectoryResponse>>> GetAllUsersDirectory(
        CancellationToken cancellationToken)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        if (!await IsSystemAdminUserRequestAsync(connection, cancellationToken))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        using var command = new SqlCommand(
            @"SELECT users.SourceId, users.SourceType, users.Name, users.Email, users.UserType,
                     users.AddressId, addresses.AddressLine1, addresses.AddressLine2,
                     addresses.City, addresses.ProvinceState, addresses.PostalCode, addresses.Country
              FROM institution.vw_AllUsers AS users
              LEFT JOIN institution.Addresses AS addresses ON addresses.AddressId = users.AddressId
              ORDER BY users.Name ASC, users.UserType ASC, users.SourceId ASC;",
            connection);

        var users = new List<AllUsersDirectoryResponse>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            users.Add(new AllUsersDirectoryResponse(
                reader.GetInt32(0),
                reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                new AddressDto
                {
                    AddressId = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    AddressLine1 = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                    AddressLine2 = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                    City = reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                    ProvinceState = reader.IsDBNull(9) ? string.Empty : reader.GetString(9),
                    PostalCode = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                    Country = reader.IsDBNull(11) ? string.Empty : reader.GetString(11)
                }));
        }

        return Ok(users);
    }

    [HttpDelete("admin/users/{userId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteDirectoryUser(
        int userId,
        [FromQuery] int reassignUserId,
        CancellationToken cancellationToken)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        if (!await IsSystemAdminUserRequestAsync(connection, cancellationToken))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (userId <= 0 || reassignUserId <= 0 || userId == reassignUserId)
        {
            return BadRequest(new { error = "Select a different existing user to receive required references." });
        }

        var callerId = GetRequestUserId();
        if (callerId == userId)
        {
            return BadRequest(new { error = "You cannot delete the account currently in use." });
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            using var validateCommand = new SqlCommand(
                @"SELECT
                    CASE WHEN EXISTS (SELECT 1 FROM dbo.[User] WHERE UserId = @UserId) THEN 1 ELSE 0 END,
                    CASE WHEN EXISTS (SELECT 1 FROM dbo.[User] WHERE UserId = @ReassignUserId) THEN 1 ELSE 0 END;",
                connection,
                transaction);
            validateCommand.Parameters.AddWithValue("@UserId", userId);
            validateCommand.Parameters.AddWithValue("@ReassignUserId", reassignUserId);
            using (var reader = await validateCommand.ExecuteReaderAsync(cancellationToken))
            {
                await reader.ReadAsync(cancellationToken);
                if (reader.GetInt32(0) != 1)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return NotFound(new { error = "User to delete was not found." });
                }

                if (reader.GetInt32(1) != 1)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return BadRequest(new { error = "The reassignment user was not found." });
                }
            }

            await ExecuteUserDeleteStepAsync(
                connection,
                transaction,
                @"UPDATE dbo.Route SET CreatedBy = @ReassignUserId WHERE CreatedBy = @UserId;
                  UPDATE dbo.RouteTrip SET CreatedBy = @ReassignUserId WHERE CreatedBy = @UserId;
                  UPDATE dbo.OperatorContact SET OperatorContactPersonId = @ReassignUserId WHERE OperatorContactPersonId = @UserId;
                  UPDATE institution.Staff SET UserId = NULL, UpdatedAt = SYSUTCDATETIME() WHERE UserId = @UserId;
                  IF COL_LENGTH('institution.Learner', 'ParentUserId') IS NOT NULL
                      EXEC sys.sp_executesql N'UPDATE institution.Learner SET ParentUserId = NULL WHERE ParentUserId = @UserId;',
                          N'@UserId INT', @UserId;
                  UPDATE dbo.Route SET UpdatedBy = NULL WHERE UpdatedBy = @UserId;
                  UPDATE dbo.RouteTrip SET UpdatedBy = NULL WHERE UpdatedBy = @UserId;
                  DELETE FROM dbo.Ticket WHERE UserId = @UserId;
                  DELETE roleLink FROM dbo.OperatorUserRole AS roleLink
                    INNER JOIN dbo.OperatorUser AS operatorLink ON operatorLink.OperatorUserId = roleLink.OperatorUserId
                    WHERE operatorLink.UserId = @UserId;
                  DELETE FROM dbo.OperatorUser WHERE UserId = @UserId;
                  DELETE FROM dbo.SystemUserRole WHERE UserId = @UserId;
                  DELETE FROM dbo.[User] WHERE UserId = @UserId;",
                userId,
                reassignUserId,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return Ok(new
            {
                message = "User deleted successfully. Required references were reassigned.",
                deletedUserId = userId,
                reassignedToUserId = reassignUserId
            });
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    [HttpPost("userroles/assign")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> AssignUserRole([FromBody] AssignUserRoleRequest request, CancellationToken cancellationToken)
    {
        if (!IsSystemAdminRequest())
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (request is null || request.UserId <= 0 || request.UserRoleId <= 0)
        {
            return BadRequest(new { error = "UserId and UserRoleId are required." });
        }

        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();

        try
        {
            using var roleExistsCommand = new SqlCommand(
                "SELECT COUNT(1) FROM [UserRole] WHERE UserRoleId = @UserRoleId;",
                connection,
                transaction);
            roleExistsCommand.Parameters.AddWithValue("@UserRoleId", request.UserRoleId);
            var roleCount = Convert.ToInt32(await roleExistsCommand.ExecuteScalarAsync(cancellationToken));
            if (roleCount == 0)
            {
                transaction.Rollback();
                return BadRequest(new { error = "Selected role does not exist." });
            }

            using var userCommand = new SqlCommand(
                "SELECT TOP (1) UserId FROM [User] WHERE UserId = @UserId;",
                connection,
                transaction);
            userCommand.Parameters.AddWithValue("@UserId", request.UserId);
            var userIdRaw = await userCommand.ExecuteScalarAsync(cancellationToken);
            if (userIdRaw is null)
            {
                transaction.Rollback();
                return NotFound(new { error = "User not found." });
            }

            var userId = Convert.ToInt32(userIdRaw);

            using var updateUserRoleCommand = new SqlCommand(
                "UPDATE [User] SET UserRoleId = @UserRoleId WHERE UserId = @UserId;",
                connection,
                transaction);
            updateUserRoleCommand.Parameters.AddWithValue("@UserRoleId", request.UserRoleId);
            updateUserRoleCommand.Parameters.AddWithValue("@UserId", userId);
            await updateUserRoleCommand.ExecuteNonQueryAsync(cancellationToken);

            using var operatorUserCommand = new SqlCommand(
                "SELECT TOP (1) OperatorUserId FROM [OperatorUser] WHERE UserId = @UserId;",
                connection,
                transaction);
            operatorUserCommand.Parameters.AddWithValue("@UserId", userId);
            var operatorUserIdRaw = await operatorUserCommand.ExecuteScalarAsync(cancellationToken);

            if (operatorUserIdRaw is not null)
            {
                var operatorUserId = Convert.ToInt32(operatorUserIdRaw);

                using var operatorRoleCountCommand = new SqlCommand(
                    "SELECT COUNT(1) FROM [OperatorUserRole] WHERE OperatorUserId = @OperatorUserId;",
                    connection,
                    transaction);
                operatorRoleCountCommand.Parameters.AddWithValue("@OperatorUserId", operatorUserId);
                var operatorRoleCount = Convert.ToInt32(await operatorRoleCountCommand.ExecuteScalarAsync(cancellationToken));

                if (operatorRoleCount > 0)
                {
                    using var updateOperatorRoleCommand = new SqlCommand(
                        "UPDATE [OperatorUserRole] SET UserRoleId = @UserRoleId WHERE OperatorUserId = @OperatorUserId;",
                        connection,
                        transaction);
                    updateOperatorRoleCommand.Parameters.AddWithValue("@UserRoleId", request.UserRoleId);
                    updateOperatorRoleCommand.Parameters.AddWithValue("@OperatorUserId", operatorUserId);
                    await updateOperatorRoleCommand.ExecuteNonQueryAsync(cancellationToken);
                }
                else
                {
                    using var insertOperatorRoleCommand = new SqlCommand(
                        "INSERT INTO [OperatorUserRole] (UserRoleId, OperatorUserId) VALUES (@UserRoleId, @OperatorUserId);",
                        connection,
                        transaction);
                    insertOperatorRoleCommand.Parameters.AddWithValue("@UserRoleId", request.UserRoleId);
                    insertOperatorRoleCommand.Parameters.AddWithValue("@OperatorUserId", operatorUserId);
                    await insertOperatorRoleCommand.ExecuteNonQueryAsync(cancellationToken);
                }
            }
            else
            {
                using var systemRoleCountCommand = new SqlCommand(
                    "SELECT COUNT(1) FROM [SystemUserRole] WHERE UserId = @UserId;",
                    connection,
                    transaction);
                systemRoleCountCommand.Parameters.AddWithValue("@UserId", userId);
                var systemRoleCount = Convert.ToInt32(await systemRoleCountCommand.ExecuteScalarAsync(cancellationToken));

                if (systemRoleCount > 0)
                {
                    using var updateSystemRoleCommand = new SqlCommand(
                        "UPDATE [SystemUserRole] SET UserRoleId = @UserRoleId WHERE UserId = @UserId;",
                        connection,
                        transaction);
                    updateSystemRoleCommand.Parameters.AddWithValue("@UserRoleId", request.UserRoleId);
                    updateSystemRoleCommand.Parameters.AddWithValue("@UserId", userId);
                    await updateSystemRoleCommand.ExecuteNonQueryAsync(cancellationToken);
                }
                else
                {
                    using var insertSystemRoleCommand = new SqlCommand(
                        "INSERT INTO [SystemUserRole] (UserId, UserRoleId) VALUES (@UserId, @UserRoleId);",
                        connection,
                        transaction);
                    insertSystemRoleCommand.Parameters.AddWithValue("@UserId", userId);
                    insertSystemRoleCommand.Parameters.AddWithValue("@UserRoleId", request.UserRoleId);
                    await insertSystemRoleCommand.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            transaction.Commit();
            return Ok(new { message = "User role updated successfully." });
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    /// <summary>
    /// Gets all active learners for the current school.
    /// </summary>
    [HttpGet("learners")]
    [ProducesResponseType(typeof(IReadOnlyCollection<LearnerDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<LearnerDto>>> GetLearners(CancellationToken cancellationToken)
    {
        var learners = await _learnerService.GetLearnersForCurrentSchoolAsync(cancellationToken);
        return Ok(learners);
    }

    [HttpGet("classes")]
    [ProducesResponseType(typeof(IReadOnlyCollection<ClassDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<ClassDto>>> GetClasses(
        [FromQuery] int? year,
        [FromQuery] bool includeHistoric,
        CancellationToken cancellationToken)
    {
        int? academicYear = includeHistoric ? null : year ?? DateTime.UtcNow.Year;
        var classes = await _learnerService.GetClassesForCurrentSchoolAsync(academicYear, cancellationToken);
        return Ok(classes);
    }

    [HttpGet("classes/years")]
    [ProducesResponseType(typeof(IReadOnlyCollection<int>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<int>>> GetAvailableClassYears(CancellationToken cancellationToken)
    {
        var years = await _learnerService.GetAvailableClassYearsForCurrentSchoolAsync(cancellationToken);
        return Ok(years);
    }

    [HttpGet("schools/{schoolId:int}/classes/active-count")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    public async Task<ActionResult<object>> GetActiveClassCountForSchool(int schoolId, CancellationToken cancellationToken)
    {
        var classesCount = await _learnerService.GetActiveClassCountForSchoolAsync(schoolId, cancellationToken);
        return Ok(new { totalClasses = classesCount });
    }

    [HttpGet("classes/{id:int}")]
    [ProducesResponseType(typeof(ClassDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClassDetailDto>> GetClassById(int id, CancellationToken cancellationToken)
    {
        var classDetail = await _learnerService.GetClassByIdAsync(id, cancellationToken);
        if (classDetail is null)
        {
            return NotFound();
        }

        return Ok(classDetail);
    }

    [HttpGet("teachers/search")]
    [ProducesResponseType(typeof(IReadOnlyCollection<TeacherLookupDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<TeacherLookupDto>>> SearchTeachers([FromQuery] string q, CancellationToken cancellationToken)
    {
        var teachers = await _learnerService.SearchTeachersAsync(q, cancellationToken);
        return Ok(teachers);
    }

    [HttpGet("learners/search")]
    [ProducesResponseType(typeof(IReadOnlyCollection<LearnerLookupDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<LearnerLookupDto>>> SearchLearners([FromQuery] string q, CancellationToken cancellationToken)
    {
        var learners = await _learnerService.SearchLearnersAsync(q, cancellationToken);
        return Ok(learners);
    }

    [HttpGet("subjects/search")]
    [ProducesResponseType(typeof(IReadOnlyCollection<ClassAssignedSubjectDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<ClassAssignedSubjectDto>>> SearchSubjects([FromQuery] string q, CancellationToken cancellationToken)
    {
        var subjects = await _learnerService.SearchSubjectsAsync(q, cancellationToken);
        return Ok(subjects);
    }

    [HttpPost("classes")]
    [ProducesResponseType(typeof(ClassDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ClassDto>> CreateClass([FromBody] CreateClassRequestDto request, CancellationToken cancellationToken)
    {
        if (!TryValidateCreateClassRequest(request, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var createdClass = await _learnerService.CreateClassAsync(request, cancellationToken);
            return CreatedAtAction(nameof(GetClasses), new { id = createdClass.Id }, createdClass);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to create class: {ex.Message}");
        }
    }

    [HttpPut("classes/{id:int}")]
    [ProducesResponseType(typeof(ClassDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClassDto>> UpdateClass(
        int id,
        [FromBody] UpdateClassRequestDto request,
        CancellationToken cancellationToken)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.Name)
            || string.IsNullOrWhiteSpace(request.Grade)
            || request.TeacherId <= 0
            || request.AcademicYear is < 1900 or > 9999)
        {
            return BadRequest("Class name, grade, teacher, and a valid academic year are required.");
        }

        try
        {
            var updatedClass = await _learnerService.UpdateClassAsync(id, request, cancellationToken);
            return updatedClass is null ? NotFound() : Ok(updatedClass);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to update class: {ex.Message}");
        }
    }

    [HttpPost("classes/{id:int}/subjects")]
    [ProducesResponseType(typeof(ClassAssignedSubjectDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClassAssignedSubjectDto>> AssignSubjectToClass(
        int id,
        [FromBody] AssignClassSubjectRequestDto request,
        CancellationToken cancellationToken)
    {
        if (request is null || request.SubjectId <= 0)
        {
            return BadRequest("SubjectId is required.");
        }

        try
        {
            var assignedSubject = await _learnerService.AssignSubjectToClassAsync(id, request.SubjectId, cancellationToken);
            if (assignedSubject is null)
            {
                return NotFound();
            }

            return Ok(assignedSubject);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to assign subject: {ex.Message}");
        }
    }

    [HttpPost("classes/{id:int}/learners")]
    [ProducesResponseType(typeof(LearnerLookupDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LearnerLookupDto>> AssignLearnerToClass(
        int id,
        [FromBody] AssignClassLearnerRequestDto request,
        CancellationToken cancellationToken)
    {
        if (request is null || request.LearnerId <= 0)
        {
            return BadRequest("LearnerId is required.");
        }

        try
        {
            var assignedLearner = await _learnerService.AssignLearnerToClassAsync(id, request.LearnerId, cancellationToken);
            if (assignedLearner is null)
            {
                return NotFound();
            }

            return Ok(assignedLearner);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to enroll learner: {ex.Message}");
        }
    }

    [HttpGet("work")]
    [ProducesResponseType(typeof(IReadOnlyCollection<WorkDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<WorkDto>>> GetWorkItems(CancellationToken cancellationToken)
    {
        var workItems = await _learnerService.GetWorkItemsForCurrentSchoolAsync(cancellationToken);
        return Ok(workItems);
    }

    [HttpGet("work-types")]
    [ProducesResponseType(typeof(IReadOnlyCollection<WorkTypeLookupDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<WorkTypeLookupDto>>> GetWorkTypes(CancellationToken cancellationToken)
    {
        var workTypes = await _learnerService.GetWorkTypesAsync(cancellationToken);
        return Ok(workTypes);
    }

    [HttpPost("work")]
    [ProducesResponseType(typeof(WorkDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<WorkDto>> CreateWorkItem([FromBody] WorkUpsertRequestDto request, CancellationToken cancellationToken)
    {
        if (!TryValidateWorkRequest(request, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var created = await _learnerService.CreateWorkItemAsync(request, cancellationToken);
            return Created($"/api/work/{created.Id}", created);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to create work item: {ex.Message}");
        }
    }

    [HttpPut("work/{id:int}")]
    [ProducesResponseType(typeof(WorkDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkDto>> UpdateWorkItem(int id, [FromBody] WorkUpsertRequestDto request, CancellationToken cancellationToken)
    {
        if (!TryValidateWorkRequest(request, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var updated = await _learnerService.UpdateWorkItemAsync(id, request, cancellationToken);
            if (updated is null)
            {
                return NotFound();
            }

            return Ok(updated);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to update work item: {ex.Message}");
        }
    }

    [HttpDelete("work/{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ArchiveWorkItem(int id, CancellationToken cancellationToken)
    {
        try
        {
            var archived = await _learnerService.ArchiveWorkItemAsync(id, cancellationToken);
            if (!archived)
            {
                return NotFound();
            }

            return Ok(new { message = "Work item archived successfully." });
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to archive work item: {ex.Message}");
        }
    }

    [HttpGet("classes/{classId:int}/work")]
    [ProducesResponseType(typeof(IReadOnlyCollection<WorkDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<WorkDto>>> GetClassWorkItems(int classId, CancellationToken cancellationToken)
    {
        var workItems = await _learnerService.GetWorkItemsForClassAsync(classId, cancellationToken);
        return Ok(workItems);
    }

    [HttpPost("classes/{classId:int}/work")]
    [ProducesResponseType(typeof(WorkDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<WorkDto>> CreateClassWorkItem(int classId, [FromBody] WorkUpsertRequestDto request, CancellationToken cancellationToken)
    {
        if (!TryValidateWorkRequest(request, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var created = await _learnerService.CreateWorkItemForClassAsync(classId, request, cancellationToken);
            return Created($"/api/classes/{classId}/work/{created.Id}", created);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to create class work item: {ex.Message}");
        }
    }

    [HttpPut("classes/{classId:int}/work/{workId:int}")]
    [ProducesResponseType(typeof(WorkDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkDto>> UpdateClassWorkItem(int classId, int workId, [FromBody] WorkUpsertRequestDto request, CancellationToken cancellationToken)
    {
        if (!TryValidateWorkRequest(request, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var updated = await _learnerService.UpdateWorkItemForClassAsync(classId, workId, request, cancellationToken);
            if (updated is null)
            {
                return NotFound();
            }

            return Ok(updated);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to update class work item: {ex.Message}");
        }
    }

    [HttpDelete("classes/{classId:int}/work/{workId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ArchiveClassWorkItem(int classId, int workId, CancellationToken cancellationToken)
    {
        try
        {
            var archived = await _learnerService.ArchiveWorkItemForClassAsync(classId, workId, cancellationToken);
            if (!archived)
            {
                return NotFound();
            }

            return Ok(new { message = "Class work item archived successfully." });
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to archive class work item: {ex.Message}");
        }
    }

    [HttpGet("classes/{classId:int}/work/{workId:int}")]
    [ProducesResponseType(typeof(WorkDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkDetailDto>> GetClassWorkDetail(int classId, int workId, CancellationToken cancellationToken)
    {
        var detail = await _learnerService.GetWorkDetailForClassAsync(classId, workId, cancellationToken);
        if (detail is null)
        {
            return NotFound();
        }

        return Ok(detail);
    }

    [HttpPost("classes/{classId:int}/work/{workId:int}/marks")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> SaveClassWorkMarks(int classId, int workId, [FromBody] SaveWorkMarksRequestDto request, CancellationToken cancellationToken)
    {
        if (!TryValidateSaveWorkMarksRequest(request, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var saved = await _learnerService.SaveWorkMarksAsync(classId, workId, request.Marks, cancellationToken);
            if (!saved)
            {
                return NotFound();
            }

            return Ok(new { message = "Work marks saved successfully." });
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to save work marks: {ex.Message}");
        }
    }

    [HttpGet("subjects")]
    [ProducesResponseType(typeof(IReadOnlyCollection<SubjectDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<SubjectDto>>> GetSubjectsForCurriculum(CancellationToken cancellationToken)
    {
        var subjects = await _learnerService.GetAllSubjectsForCurrentTenantAsync(cancellationToken);
        return Ok(subjects);
    }

    [HttpPost("subjects")]
    [ProducesResponseType(typeof(SubjectDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SubjectDto>> CreateSubject([FromBody] SubjectUpsertRequestDto request, CancellationToken cancellationToken)
    {
        if (!TryValidateSubjectUpsertRequest(request, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var created = await _learnerService.CreateSubjectAsync(request, cancellationToken);
            return Created($"/api/subjects/{created.Id}", created);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to create subject: {ex.Message}");
        }
    }

    [HttpPost("subjects/{id:int}")]
    [ProducesResponseType(typeof(SubjectDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SubjectDto>> UpdateSubject(int id, [FromBody] SubjectUpsertRequestDto request, CancellationToken cancellationToken)
    {
        if (!TryValidateSubjectUpsertRequest(request, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var updated = await _learnerService.UpdateSubjectAsync(id, request, cancellationToken);
            if (updated is null)
            {
                return NotFound();
            }

            return Ok(updated);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to update subject: {ex.Message}");
        }
    }

    /// <summary>
    /// Gets a learner by ID.
    /// </summary>
    [HttpGet("learners/{id:int}")]
    [ProducesResponseType(typeof(LearnerDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LearnerDetailDto>> GetLearnerById(int id, CancellationToken cancellationToken)
    {
        var learner = await _learnerService.GetLearnerDetailByIdAsync(id, cancellationToken);
        if (learner is null)
        {
            return NotFound();
        }

        return Ok(learner);
    }

    [HttpGet("learners/{id:int}/academic-records")]
    [ProducesResponseType(typeof(IReadOnlyCollection<LearnerAcademicRecordDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<LearnerAcademicRecordDto>>> GetLearnerAcademicRecords(int id, CancellationToken cancellationToken)
    {
        var records = await _learnerService.GetLearnerAcademicRecordsAsync(id, cancellationToken);
        return Ok(records);
    }

    /// <summary>
    /// Registers a new learner.
    /// </summary>
    [HttpPost("learners")]
    [ProducesResponseType(typeof(LearnerDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<LearnerDto>> CreateLearner([FromBody] LearnerDto learnerDto, CancellationToken cancellationToken)
    {
        if (!TryValidateLearnerDto(learnerDto, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var createdLearner = await _learnerService.CreateLearnerAsync(learnerDto, cancellationToken);
            return CreatedAtAction(nameof(GetLearnerById), new { id = createdLearner.Id }, createdLearner);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to register learner: {ex.Message}");
        }
    }

    /// <summary>
    /// Updates learner profile details by ID.
    /// </summary>
    [HttpPut("learners/{id:int}")]
    [ProducesResponseType(typeof(LearnerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LearnerDto>> UpdateLearner(int id, [FromBody] LearnerDto learnerDto, CancellationToken cancellationToken)
    {
        if (!TryValidateLearnerDto(learnerDto, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var updatedLearner = await _learnerService.UpdateLearnerAsync(id, learnerDto, cancellationToken);
            if (updatedLearner is null)
            {
                return NotFound();
            }

            return Ok(updatedLearner);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to update learner: {ex.Message}");
        }
    }

    /// <summary>
    /// Deletes or archives learner profile details by ID.
    /// </summary>
    [HttpDelete("learners/{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteLearner(int id, CancellationToken cancellationToken)
    {
        try
        {
            var wasArchived = await _learnerService.ArchiveLearnerAsync(id, cancellationToken);
            if (!wasArchived)
            {
                return NotFound();
            }

            return Ok(new { Message = "Learner archived successfully." });
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to archive learner: {ex.Message}");
        }
    }

    /// <summary>
    /// Adds or updates subject score for a learner.
    /// </summary>
    [HttpPost("reports/{learnerId:int}/scores")]
    [ProducesResponseType(typeof(SubjectScoreDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SubjectScoreDto>> UpsertSubjectScore(int learnerId, [FromBody] SubjectScoreDto subjectScoreDto, CancellationToken cancellationToken)
    {
        if (!TryValidateSubjectScoreDto(subjectScoreDto, out var validationError))
        {
            return BadRequest(validationError);
        }

        try
        {
            var updatedScore = await _learnerService.UpsertSubjectScoreAsync(learnerId, subjectScoreDto, cancellationToken);
            if (updatedScore is null)
            {
                return NotFound();
            }

            return Ok(updatedScore);
        }
        catch (Exception ex)
        {
            return BadRequest($"Failed to add or update score: {ex.Message}");
        }
    }

    /// <summary>
    /// Gets learner performance report by learner ID.
    /// </summary>
    [HttpGet("reports/{learnerId:int}")]
    [ProducesResponseType(typeof(LearnerReportResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LearnerReportResponseDto>> GetReport(int learnerId, CancellationToken cancellationToken)
    {
        var report = await _reportService.GetLearnerReportAsync(learnerId, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        var response = new LearnerReportResponseDto
        {
            SchoolName = report.SchoolName,
            LearnerName = $"{report.FirstName} {report.Surname}",
            Grade = report.Grade,
            Subjects = report.Subjects,
            Average = report.Average
        };

        return Ok(response);
    }

    /// <summary>
    /// Gets learner performance report PDF by learner ID.
    /// </summary>
    [HttpGet("reports/{learnerId:int}/pdf")]
    [ProducesResponseType(typeof(FileResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> GetReportPdf(int learnerId, CancellationToken cancellationToken)
    {
        var report = await _reportService.GetLearnerReportAsync(learnerId, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        var pdfBytes = await _pdfGeneratorService.GenerateLearnerReportPdfAsync(report, cancellationToken);
        var fileName = $"{report.FirstName}_{report.Surname}_Report.pdf";

        return File(pdfBytes, "application/pdf", fileName);
    }

    [HttpGet("reports/{learnerId:int}/term-assessments")]
    [ProducesResponseType(typeof(IReadOnlyCollection<TermAssessmentReportItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyCollection<TermAssessmentReportItemDto>>> GetLearnerTermAssessmentReport(
        int learnerId,
        [FromQuery] string term,
        CancellationToken cancellationToken)
    {
        var normalizedTerm = (term ?? string.Empty).Trim();
        if (!IsValidTerm(normalizedTerm))
        {
            return BadRequest("A valid term is required (Term 1, Term 2, Term 3, or Term 4).");
        }

        var results = await _learnerService.GetLearnerTermAssessmentMarksAsync(learnerId, normalizedTerm, null, cancellationToken);
        return Ok(results);
    }

    [HttpGet("learners/{learnerId:int}/reports")]
    [ProducesResponseType(typeof(IReadOnlyCollection<LearnerReportPreviewDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyCollection<LearnerReportPreviewDto>>> GetLearnerReportPreviews(int learnerId, CancellationToken cancellationToken)
    {
        var previews = await _learnerService.GetLearnerReportPreviewsAsync(learnerId, cancellationToken);
        return Ok(previews);
    }

    [HttpGet("learners/{learnerId:int}/reports/preview")]
    [ProducesResponseType(typeof(FileResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> PreviewLearnerReport(int learnerId, [FromQuery] string term, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var normalizedTerm = (term ?? string.Empty).Trim();
        if (!IsValidTerm(normalizedTerm))
        {
            return BadRequest("A valid term is required (Term 1, Term 2, Term 3, or Term 4).");
        }

        if (year < 2000 || year > 2100)
        {
            return BadRequest("A valid year is required.");
        }

        var report = await _reportService.GetLearnerTermReportPreviewAsync(learnerId, normalizedTerm, year, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        var pdfBytes = await _pdfGeneratorService.GenerateLearnerTermReportPdfAsync(report, cancellationToken);
        var fileName = $"Learner_{learnerId}_{normalizedTerm.Replace(' ', '_')}_{year}.pdf";
        Response.Headers.ContentDisposition = $"inline; filename=\"{fileName}\"";
        return File(pdfBytes, "application/pdf");
    }

    [HttpGet("learners/{learnerId:int}/reports/download")]
    [ProducesResponseType(typeof(FileResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DownloadLearnerReport(int learnerId, [FromQuery] string term, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var normalizedTerm = (term ?? string.Empty).Trim();
        if (!IsValidTerm(normalizedTerm))
        {
            return BadRequest("A valid term is required (Term 1, Term 2, Term 3, or Term 4).");
        }

        if (year < 2000 || year > 2100)
        {
            return BadRequest("A valid year is required.");
        }

        var report = await _reportService.GetLearnerTermReportPreviewAsync(learnerId, normalizedTerm, year, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        var pdfBytes = await _pdfGeneratorService.GenerateLearnerTermReportPdfAsync(report, cancellationToken);
        var fileName = $"Learner_{learnerId}_{normalizedTerm.Replace(' ', '_')}_{year}.pdf";
        return File(pdfBytes, "application/pdf", fileName);
    }

    private static bool TryValidateLearnerDto(LearnerDto learnerDto, out string error)
    {
        if (learnerDto is null)
        {
            error = "Learner payload is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(learnerDto.FirstName))
        {
            error = "FirstName is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(learnerDto.Surname))
        {
            error = "Surname is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(learnerDto.Grade))
        {
            error = "Grade is required.";
            return false;
        }

        if (!string.Equals(learnerDto.LearnerType, "FullDay", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(learnerDto.LearnerType, "HalfDay", StringComparison.OrdinalIgnoreCase))
        {
            error = "LearnerType must be FullDay or HalfDay.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(learnerDto.DateOfBirth)
            && (!DateTime.TryParseExact(
                    learnerDto.DateOfBirth,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var dateOfBirth)
                || dateOfBirth.Date > DateTime.UtcNow.Date))
        {
            error = "Date of birth must be a valid date in YYYY-MM-DD format and cannot be in the future.";
            return false;
        }

        if (learnerDto.ParentGuardian is null)
        {
            error = "Parent/guardian details are required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(learnerDto.ParentGuardian.FirstName))
        {
            error = "Parent first name is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(learnerDto.ParentGuardian.Surname))
        {
            error = "Parent surname is required.";
            return false;
        }

        var phoneDigits = new string((learnerDto.ParentGuardian.PhoneNumber ?? string.Empty)
            .Where(char.IsDigit)
            .ToArray());

        if (string.IsNullOrWhiteSpace(phoneDigits)
            || !System.Text.RegularExpressions.Regex.IsMatch(phoneDigits, "^(07\\d{8}|2637\\d{8})$"))
        {
            error = "Parent phone number must be a valid Zimbabwe mobile number (07XXXXXXXX or 2637XXXXXXXX).";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(learnerDto.ParentGuardian.EmailAddress))
        {
            try
            {
                _ = new System.Net.Mail.MailAddress(learnerDto.ParentGuardian.EmailAddress.Trim());
            }
            catch
            {
                error = "Parent email address format is invalid.";
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(learnerDto.ParentGuardian.RelationshipToLearner))
        {
            error = "Relationship to learner is required.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private bool IsSystemAdminRequest()
    {
        if (_environment.IsDevelopment() && GetRequestUserId().HasValue)
        {
            // TODO: Dev-only: treat a locally signed-in request as SystemAdmin.
            return true;
        }

        if (!Request.Headers.TryGetValue("X-User-Role", out var roleHeader))
        {
            return false;
        }

        return string.Equals(roleHeader.FirstOrDefault(), "SystemAdmin", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> IsSystemAdminUserRequestAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        var userId = GetRequestUserId();
        if (!userId.HasValue)
        {
            return false;
        }

        if (_environment.IsDevelopment())
        {
            // TODO: Dev-only: bypass the database role assignment for local admin workflows.
            return true;
        }

        using var command = new SqlCommand(
            @"SELECT CASE WHEN EXISTS (
                    SELECT 1
                    FROM dbo.[User] AS users
                    INNER JOIN dbo.UserRole AS roles ON roles.UserRoleId = 1 AND roles.Name = N'SystemAdmin'
                    WHERE users.UserId = @UserId
                      AND (
                          users.UserRoleId = roles.UserRoleId
                          OR EXISTS (
                              SELECT 1
                              FROM dbo.SystemUserRole AS systemRoles
                              WHERE systemRoles.UserId = users.UserId
                                AND systemRoles.UserRoleId = roles.UserRoleId
                          )
                      )
                ) THEN 1 ELSE 0 END;",
            connection);
        command.Parameters.AddWithValue("@UserId", userId.Value);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1;
    }

    private int? GetRequestUserId()
    {
        return Request.Headers.TryGetValue("X-User-Id", out var userIdHeader)
            && int.TryParse(userIdHeader.FirstOrDefault(), out var userId)
            && userId > 0
                ? userId
                : null;
    }

    private static async Task ExecuteUserDeleteStepAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string commandText,
        int userId,
        int reassignUserId,
        CancellationToken cancellationToken)
    {
        using var command = new SqlCommand(commandText, connection, transaction);
        command.Parameters.AddWithValue("@UserId", userId);
        command.Parameters.AddWithValue("@ReassignUserId", reassignUserId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static bool TryValidateSubjectScoreDto(SubjectScoreDto subjectScoreDto, out string error)
    {
        if (subjectScoreDto is null)
        {
            error = "Subject score payload is required.";
            return false;
        }

        if (subjectScoreDto.SubjectId <= 0)
        {
            error = "SubjectId is required.";
            return false;
        }

        if (subjectScoreDto.PossibleMark <= 0)
        {
            error = "PossibleMark must be greater than zero.";
            return false;
        }

        if (subjectScoreDto.PupilMark < 0 || subjectScoreDto.PupilMark > subjectScoreDto.PossibleMark)
        {
            error = "PupilMark must be between 0 and PossibleMark.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryValidateCreateClassRequest(CreateClassRequestDto request, out string error)
    {
        if (request is null)
        {
            error = "Class payload is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            error = "Class name is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.Grade))
        {
            error = "Class grade is required.";
            return false;
        }

        if (request.TeacherId <= 0)
        {
            error = "Teacher is required.";
            return false;
        }

        if (request.AcademicYear is < 1900 or > 9999)
        {
            error = "Academic year must be between 1900 and 9999.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryValidateSubjectUpsertRequest(SubjectUpsertRequestDto request, out string error)
    {
        if (request is null)
        {
            error = "Subject payload is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            error = "Subject name is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.Code))
        {
            error = "Subject code is required.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryValidateWorkRequest(WorkUpsertRequestDto request, out string error)
    {
        if (request is null)
        {
            error = "Work payload is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            error = "Title is required.";
            return false;
        }

        if (request.SubjectId <= 0)
        {
            error = "SubjectId is required.";
            return false;
        }

        if (request.WorkTypeId <= 0)
        {
            error = "WorkTypeId is required.";
            return false;
        }

        if (!IsValidTerm(request.Term))
        {
            error = "Term is required and must be one of: Term 1, Term 2, Term 3, Term 4.";
            return false;
        }

        if (request.ClassId <= 0)
        {
            error = "ClassId is required.";
            return false;
        }

        if (request.TotalMark <= 0)
        {
            error = "TotalMark must be greater than zero.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool IsValidTerm(string? term)
    {
        if (string.IsNullOrWhiteSpace(term))
        {
            return false;
        }

        var normalized = term.Trim();
        return normalized.Equals("Term 1", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Term 2", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Term 3", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Term 4", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryValidateSaveWorkMarksRequest(SaveWorkMarksRequestDto request, out string error)
    {
        if (request is null)
        {
            error = "Marks payload is required.";
            return false;
        }

        if (request.Marks is null || request.Marks.Count == 0)
        {
            error = "At least one learner mark entry is required.";
            return false;
        }

        foreach (var mark in request.Marks)
        {
            if (mark.LearnerId <= 0)
            {
                error = "LearnerId is required for each mark entry.";
                return false;
            }

            if (mark.MarkObtained.HasValue && mark.MarkObtained.Value < 0)
            {
                error = "MarkObtained cannot be negative.";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }
}