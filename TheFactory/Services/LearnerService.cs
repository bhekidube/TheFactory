using Microsoft.Data.SqlClient;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using TheFactory.Contracts;

namespace TheFactory.Services;

public sealed class LearnerService : ILearnerService
{
    private const int DefaultPossibleMark = 100;
    private readonly SqlConnectionService _sqlConnectionService;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public LearnerService(SqlConnectionService sqlConnectionService, IHttpContextAccessor httpContextAccessor)
    {
        _sqlConnectionService = sqlConnectionService;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task<IReadOnlyCollection<ClassDto>> GetClassesForCurrentSchoolAsync(int? academicYear = null, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<ClassDto>();
        }

        var classes = new List<ClassDto>();
        using (var command = new SqlCommand(
                        @"SELECT c.Id, c.SchoolId, c.Name, c.Grade, c.TeacherId, c.AcademicYear,
                                         LTRIM(RTRIM(CONCAT(ISNULL(s.FirstName, ''), ' ', ISNULL(s.Surname, ''))))
              FROM institution.Class AS c
                            LEFT JOIN institution.Staff AS s
                                ON s.Id = c.TeacherId
                             AND s.SchoolId = c.SchoolId
              WHERE c.SchoolId = @SchoolId
                AND (@AcademicYear IS NULL OR c.AcademicYear = @AcademicYear)
              ORDER BY c.Name ASC;",
            connection))
        {
            command.Parameters.AddWithValue("@SchoolId", tenantId.Value);
            command.Parameters.Add("@AcademicYear", SqlDbType.Int).Value =
                academicYear.HasValue ? academicYear.Value : DBNull.Value;

            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                classes.Add(new ClassDto
                {
                    Id = reader.GetInt32(0),
                    SchoolId = reader.GetInt32(1),
                    Name = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    Grade = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    TeacherId = reader.GetInt32(4),
                    AcademicYear = reader.GetInt32(5),
                    TeacherName = reader.IsDBNull(6) ? string.Empty : reader.GetString(6)
                });
            }
        }

        foreach (var schoolClass in classes)
        {
            using var learnersCommand = new SqlCommand(
                @"SELECT ce.LearnerId
                  FROM institution.ClassEnrolment AS ce
                  WHERE ce.ClassId = @ClassId
                  ORDER BY ce.LearnerId ASC;",
                connection);
            learnersCommand.Parameters.AddWithValue("@ClassId", schoolClass.Id);

            var learnerIds = new List<int>();
            using var learnersReader = await learnersCommand.ExecuteReaderAsync(cancellationToken);
            while (await learnersReader.ReadAsync(cancellationToken))
            {
                learnerIds.Add(learnersReader.GetInt32(0));
            }

            schoolClass.LearnerIds = learnerIds;
        }

        return classes;
    }

    public async Task<IReadOnlyCollection<int>> GetAvailableClassYearsForCurrentSchoolAsync(CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<int>();
        }

        using var command = new SqlCommand(
            @"SELECT DISTINCT AcademicYear
              FROM institution.Class
              WHERE SchoolId = @SchoolId
              ORDER BY AcademicYear DESC;",
            connection);
        command.Parameters.AddWithValue("@SchoolId", tenantId.Value);

        var years = new List<int>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            years.Add(reader.GetInt32(0));
        }

        return years;
    }

    public async Task<int> GetActiveClassCountForSchoolAsync(int schoolId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);

        var hasIsArchivedColumn = await HasColumnAsync(connection, "institution", "Class", "IsArchived", cancellationToken);
        var hasIsActiveColumn = await HasColumnAsync(connection, "institution", "Class", "IsActive", cancellationToken);

        var activeFilter = hasIsArchivedColumn
            ? "AND ISNULL(c.IsArchived, 0) = 0"
            : hasIsActiveColumn
                ? "AND ISNULL(c.IsActive, 1) = 1"
                : string.Empty;

        using var command = new SqlCommand(
            $@"SELECT COUNT(1)
               FROM institution.Class AS c
               WHERE c.SchoolId = @SchoolId
                 {activeFilter};",
            connection);
        command.Parameters.AddWithValue("@SchoolId", schoolId);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null || value == DBNull.Value ? 0 : Convert.ToInt32(value);
    }

    public async Task<ClassDetailDto?> GetClassByIdAsync(int classId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        ClassDetailDto? detail;
        using (var classCommand = new SqlCommand(
                        @"SELECT c.Id, c.SchoolId, c.Name, c.Grade, c.TeacherId,
                                         LTRIM(RTRIM(CONCAT(ISNULL(s.FirstName, ''), ' ', ISNULL(s.Surname, ''))))
              FROM institution.Class AS c
                            LEFT JOIN institution.Staff AS s
                                ON s.Id = c.TeacherId
                             AND s.SchoolId = c.SchoolId
              WHERE c.Id = @ClassId
                AND c.SchoolId = @SchoolId;",
            connection))
        {
            classCommand.Parameters.AddWithValue("@ClassId", classId);
            classCommand.Parameters.AddWithValue("@SchoolId", tenantId.Value);

            using var reader = await classCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            detail = new ClassDetailDto
            {
                Id = reader.GetInt32(0),
                SchoolId = reader.GetInt32(1),
                Name = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                Grade = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                TeacherId = reader.GetInt32(4),
                TeacherName = reader.IsDBNull(5) ? string.Empty : reader.GetString(5)
            };
        }

        var learners = new List<LearnerLookupDto>();
        using (var learnersCommand = new SqlCommand(
            @"SELECT l.Id, l.FirstName, l.Surname, l.Grade
              FROM institution.ClassEnrolment AS ce
              INNER JOIN institution.Learner AS l ON l.Id = ce.LearnerId
              WHERE ce.ClassId = @ClassId
                AND l.TenantId = @TenantId
                AND l.IsArchived = 0
              ORDER BY l.FirstName ASC, l.Surname ASC;",
            connection))
        {
            learnersCommand.Parameters.AddWithValue("@ClassId", classId);
            learnersCommand.Parameters.AddWithValue("@TenantId", tenantId.Value);

            using var reader = await learnersCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                learners.Add(new LearnerLookupDto
                {
                    LearnerId = reader.GetInt32(0),
                    FirstName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                    Surname = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    Grade = reader.IsDBNull(3) ? string.Empty : reader.GetString(3)
                });
            }
        }

        var subjects = new List<ClassAssignedSubjectDto>();
        using (var subjectsCommand = new SqlCommand(
            @"SELECT s.Id, s.Name, ISNULL(s.Code, '')
              FROM institution.ClassSubject AS cs
              INNER JOIN institution.Subject AS s ON s.Id = cs.SubjectId
              WHERE cs.ClassId = @ClassId
                AND s.TenantId = @TenantId
                AND s.IsActive = 1
              ORDER BY s.Name ASC;",
            connection))
        {
            subjectsCommand.Parameters.AddWithValue("@ClassId", classId);
            subjectsCommand.Parameters.AddWithValue("@TenantId", tenantId.Value);

            using var reader = await subjectsCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                subjects.Add(new ClassAssignedSubjectDto
                {
                    SubjectId = reader.GetInt32(0),
                    Name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                    Code = reader.IsDBNull(2) ? string.Empty : reader.GetString(2)
                });
            }
        }

        detail.Learners = learners;
        detail.Subjects = subjects;
        return detail;
    }

    public async Task<IReadOnlyCollection<TeacherLookupDto>> SearchTeachersAsync(string query, CancellationToken cancellationToken = default)
    {
        var searchTerm = query?.Trim();
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return Array.Empty<TeacherLookupDto>();
        }

        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<TeacherLookupDto>();
        }

        using var command = new SqlCommand(
            @"SELECT TOP (20)
                    s.Id,
                    CONCAT(s.FirstName, ' ', s.Surname),
                    s.Email,
                    s.Role
               FROM institution.Staff AS s
               WHERE s.SchoolId = @TenantId
                 AND s.Status = 'Active'
                 AND (s.FirstName LIKE @Search
                      OR s.Surname LIKE @Search
                      OR CONCAT(s.FirstName, ' ', s.Surname) LIKE @Search
                      OR s.Email LIKE @Search
                      OR s.Role LIKE @Search)
               ORDER BY s.FirstName ASC, s.Surname ASC, s.Email ASC;",
            connection);
        command.Parameters.AddWithValue("@TenantId", tenantId.Value);
        command.Parameters.AddWithValue("@Search", $"%{searchTerm}%");

        var teachers = new List<TeacherLookupDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            teachers.Add(new TeacherLookupDto
            {
                TeacherId = reader.GetInt32(0),
                Name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                Email = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                Role = reader.IsDBNull(3) ? string.Empty : reader.GetString(3)
            });
        }

        return teachers;
    }

    public async Task<IReadOnlyCollection<LearnerLookupDto>> SearchLearnersAsync(string query, CancellationToken cancellationToken = default)
    {
        var searchTerm = query?.Trim();
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return Array.Empty<LearnerLookupDto>();
        }

        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<LearnerLookupDto>();
        }

        using var command = new SqlCommand(
            @"SELECT TOP (30) Id, FirstName, Surname, Grade
              FROM institution.Learner
              WHERE TenantId = @TenantId
                AND IsArchived = 0
                AND (
                    FirstName LIKE @Search
                    OR Surname LIKE @Search
                    OR CONCAT(FirstName, ' ', Surname) LIKE @Search
                    OR CAST(Id AS NVARCHAR(20)) LIKE @Search)
              ORDER BY FirstName ASC, Surname ASC;",
            connection);
        command.Parameters.AddWithValue("@TenantId", tenantId.Value);
        command.Parameters.AddWithValue("@Search", $"%{searchTerm}%");

        var learners = new List<LearnerLookupDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            learners.Add(new LearnerLookupDto
            {
                LearnerId = reader.GetInt32(0),
                FirstName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                Surname = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                Grade = reader.IsDBNull(3) ? string.Empty : reader.GetString(3)
            });
        }

        return learners;
    }

    public async Task<IReadOnlyCollection<ClassAssignedSubjectDto>> SearchSubjectsAsync(string query, CancellationToken cancellationToken = default)
    {
        var searchTerm = query?.Trim();
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return Array.Empty<ClassAssignedSubjectDto>();
        }

        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<ClassAssignedSubjectDto>();
        }

        using var command = new SqlCommand(
            @"SELECT TOP (20) Id, Name, ISNULL(Code, '')
              FROM institution.Subject
              WHERE TenantId = @TenantId
                AND IsActive = 1
                AND (Name LIKE @Search OR Code LIKE @Search)
              ORDER BY Name ASC;",
            connection);
        command.Parameters.AddWithValue("@TenantId", tenantId.Value);
        command.Parameters.AddWithValue("@Search", $"%{searchTerm}%");

        var subjects = new List<ClassAssignedSubjectDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            subjects.Add(new ClassAssignedSubjectDto
            {
                SubjectId = reader.GetInt32(0),
                Name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                Code = reader.IsDBNull(2) ? string.Empty : reader.GetString(2)
            });
        }

        return subjects;
    }

    public async Task<ClassDto> CreateClassAsync(CreateClassRequestDto request, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            throw new InvalidOperationException("No tenant found in institution.Tenant.");
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            using (var teacherCommand = new SqlCommand(
                @"SELECT COUNT(1)
                   FROM institution.Staff
                   WHERE Id = @TeacherId
                     AND SchoolId = @SchoolId
                     AND Status = 'Active';",
                connection,
                transaction))
            {
                teacherCommand.Parameters.AddWithValue("@TeacherId", request.TeacherId);
                teacherCommand.Parameters.AddWithValue("@SchoolId", tenantId.Value);
                var teacherExists = Convert.ToInt32(await teacherCommand.ExecuteScalarAsync(cancellationToken)) > 0;
                if (!teacherExists)
                {
                    throw new InvalidOperationException("Selected teacher was not found or is inactive.");
                }
            }

            var classId = await GetNextIdAsync(connection, transaction, "institution.Class", cancellationToken);
            using (var insertClassCommand = new SqlCommand(
                @"INSERT INTO institution.Class (Id, SchoolId, Name, Grade, TeacherId, AcademicYear)
                  VALUES (@Id, @SchoolId, @Name, @Grade, @TeacherId, @AcademicYear);",
                connection,
                transaction))
            {
                insertClassCommand.Parameters.AddWithValue("@Id", classId);
                insertClassCommand.Parameters.AddWithValue("@SchoolId", tenantId.Value);
                insertClassCommand.Parameters.AddWithValue("@Name", request.Name.Trim());
                insertClassCommand.Parameters.AddWithValue("@Grade", request.Grade.Trim());
                insertClassCommand.Parameters.AddWithValue("@TeacherId", request.TeacherId);
                insertClassCommand.Parameters.AddWithValue("@AcademicYear", request.AcademicYear);
                await insertClassCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            var distinctLearners = request.LearnerIds
                .Where(id => id > 0)
                .Distinct()
                .ToArray();

            foreach (var learnerId in distinctLearners)
            {
                using var learnerCheckCommand = new SqlCommand(
                    @"SELECT COUNT(1)
                      FROM institution.Learner
                      WHERE Id = @LearnerId
                        AND TenantId = @TenantId
                        AND IsArchived = 0;",
                    connection,
                    transaction);
                learnerCheckCommand.Parameters.AddWithValue("@LearnerId", learnerId);
                learnerCheckCommand.Parameters.AddWithValue("@TenantId", tenantId.Value);

                var learnerExists = Convert.ToInt32(await learnerCheckCommand.ExecuteScalarAsync(cancellationToken)) > 0;
                if (!learnerExists)
                {
                    continue;
                }

                using var insertEnrolmentCommand = new SqlCommand(
                    @"INSERT INTO institution.ClassEnrolment (ClassId, LearnerId)
                      VALUES (@ClassId, @LearnerId);",
                    connection,
                    transaction);
                insertEnrolmentCommand.Parameters.AddWithValue("@ClassId", classId);
                insertEnrolmentCommand.Parameters.AddWithValue("@LearnerId", learnerId);
                await insertEnrolmentCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            return new ClassDto
            {
                Id = classId,
                SchoolId = tenantId.Value,
                Name = request.Name.Trim(),
                Grade = request.Grade.Trim(),
                AcademicYear = request.AcademicYear,
                TeacherId = request.TeacherId,
                LearnerIds = distinctLearners
            };
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<ClassDto?> UpdateClassAsync(int classId, UpdateClassRequestDto request, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            using var teacherCommand = new SqlCommand(
                @"SELECT COUNT(1)
                  FROM institution.Staff
                  WHERE Id = @TeacherId
                    AND SchoolId = @SchoolId
                    AND Status = 'Active';",
                connection,
                transaction);
            teacherCommand.Parameters.AddWithValue("@TeacherId", request.TeacherId);
            teacherCommand.Parameters.AddWithValue("@SchoolId", tenantId.Value);
            if (Convert.ToInt32(await teacherCommand.ExecuteScalarAsync(cancellationToken)) == 0)
            {
                return null;
            }

            using var updateCommand = new SqlCommand(
                @"UPDATE institution.Class
                  SET Name = @Name, Grade = @Grade, TeacherId = @TeacherId, AcademicYear = @AcademicYear
                  OUTPUT INSERTED.AcademicYear
                  WHERE Id = @ClassId AND SchoolId = @SchoolId;",
                connection,
                transaction);
            updateCommand.Parameters.AddWithValue("@ClassId", classId);
            updateCommand.Parameters.AddWithValue("@SchoolId", tenantId.Value);
            updateCommand.Parameters.AddWithValue("@Name", request.Name.Trim());
            updateCommand.Parameters.AddWithValue("@Grade", request.Grade.Trim());
            updateCommand.Parameters.AddWithValue("@TeacherId", request.TeacherId);
            updateCommand.Parameters.AddWithValue("@AcademicYear", request.AcademicYear);
            var academicYearResult = await updateCommand.ExecuteScalarAsync(cancellationToken);
            if (academicYearResult is null || academicYearResult == DBNull.Value)
            {
                return null;
            }
            var academicYear = Convert.ToInt32(academicYearResult);

            using var learnersCommand = new SqlCommand(
                @"SELECT LearnerId
                  FROM institution.ClassEnrolment
                  WHERE ClassId = @ClassId
                  ORDER BY LearnerId ASC;",
                connection,
                transaction);
            learnersCommand.Parameters.AddWithValue("@ClassId", classId);
            var learnerIds = new List<int>();
            using (var reader = await learnersCommand.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    learnerIds.Add(reader.GetInt32(0));
                }
            }

            await transaction.CommitAsync(cancellationToken);
            return new ClassDto
            {
                Id = classId,
                SchoolId = tenantId.Value,
                Name = request.Name.Trim(),
                Grade = request.Grade.Trim(),
                AcademicYear = academicYear,
                TeacherId = request.TeacherId,
                LearnerIds = learnerIds
            };
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<LearnerLookupDto?> AssignLearnerToClassAsync(int classId, int learnerId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            using (var classCheckCommand = new SqlCommand(
                @"SELECT COUNT(1)
                  FROM institution.Class
                  WHERE Id = @ClassId
                    AND SchoolId = @SchoolId;",
                connection,
                transaction))
            {
                classCheckCommand.Parameters.AddWithValue("@ClassId", classId);
                classCheckCommand.Parameters.AddWithValue("@SchoolId", tenantId.Value);
                if (Convert.ToInt32(await classCheckCommand.ExecuteScalarAsync(cancellationToken)) == 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return null;
                }
            }

            LearnerLookupDto learner;
            using (var learnerCommand = new SqlCommand(
                @"SELECT Id, FirstName, Surname, Grade
                  FROM institution.Learner
                  WHERE Id = @LearnerId
                    AND TenantId = @TenantId
                    AND IsArchived = 0;",
                connection,
                transaction))
            {
                learnerCommand.Parameters.AddWithValue("@LearnerId", learnerId);
                learnerCommand.Parameters.AddWithValue("@TenantId", tenantId.Value);
                using var reader = await learnerCommand.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return null;
                }

                learner = new LearnerLookupDto
                {
                    LearnerId = reader.GetInt32(0),
                    FirstName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                    Surname = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    Grade = reader.IsDBNull(3) ? string.Empty : reader.GetString(3)
                };
            }

            using (var existingCommand = new SqlCommand(
                @"SELECT COUNT(1)
                  FROM institution.ClassEnrolment
                  WHERE ClassId = @ClassId
                    AND LearnerId = @LearnerId;",
                connection,
                transaction))
            {
                existingCommand.Parameters.AddWithValue("@ClassId", classId);
                existingCommand.Parameters.AddWithValue("@LearnerId", learnerId);
                if (Convert.ToInt32(await existingCommand.ExecuteScalarAsync(cancellationToken)) > 0)
                {
                    throw new InvalidOperationException("Learner is already enrolled in this class.");
                }
            }

            using (var insertCommand = new SqlCommand(
                @"INSERT INTO institution.ClassEnrolment (ClassId, LearnerId)
                  VALUES (@ClassId, @LearnerId);",
                connection,
                transaction))
            {
                insertCommand.Parameters.AddWithValue("@ClassId", classId);
                insertCommand.Parameters.AddWithValue("@LearnerId", learnerId);
                await insertCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return learner;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<ClassAssignedSubjectDto?> AssignSubjectToClassAsync(int classId, int subjectId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            using (var classCheckCommand = new SqlCommand(
                @"SELECT COUNT(1)
                  FROM institution.Class
                  WHERE Id = @ClassId
                    AND SchoolId = @SchoolId;",
                connection,
                transaction))
            {
                classCheckCommand.Parameters.AddWithValue("@ClassId", classId);
                classCheckCommand.Parameters.AddWithValue("@SchoolId", tenantId.Value);
                var classExists = Convert.ToInt32(await classCheckCommand.ExecuteScalarAsync(cancellationToken)) > 0;
                if (!classExists)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return null;
                }
            }

            string subjectName;
            string subjectCode;
            using (var subjectCommand = new SqlCommand(
                @"SELECT TOP (1) Name, ISNULL(Code, '')
                  FROM institution.Subject
                  WHERE Id = @SubjectId
                    AND TenantId = @TenantId
                    AND IsActive = 1;",
                connection,
                transaction))
            {
                subjectCommand.Parameters.AddWithValue("@SubjectId", subjectId);
                subjectCommand.Parameters.AddWithValue("@TenantId", tenantId.Value);

                using var subjectReader = await subjectCommand.ExecuteReaderAsync(cancellationToken);
                if (!await subjectReader.ReadAsync(cancellationToken))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return null;
                }

                subjectName = subjectReader.IsDBNull(0) ? string.Empty : subjectReader.GetString(0);
                subjectCode = subjectReader.IsDBNull(1) ? string.Empty : subjectReader.GetString(1);
            }

            using (var existsCommand = new SqlCommand(
                @"SELECT COUNT(1)
                  FROM institution.ClassSubject
                  WHERE ClassId = @ClassId
                    AND SubjectId = @SubjectId;",
                connection,
                transaction))
            {
                existsCommand.Parameters.AddWithValue("@ClassId", classId);
                existsCommand.Parameters.AddWithValue("@SubjectId", subjectId);

                var exists = Convert.ToInt32(await existsCommand.ExecuteScalarAsync(cancellationToken)) > 0;
                if (!exists)
                {
                    using var insertCommand = new SqlCommand(
                        @"INSERT INTO institution.ClassSubject (ClassId, SubjectId)
                          VALUES (@ClassId, @SubjectId);",
                        connection,
                        transaction);
                    insertCommand.Parameters.AddWithValue("@ClassId", classId);
                    insertCommand.Parameters.AddWithValue("@SubjectId", subjectId);
                    await insertCommand.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            return new ClassAssignedSubjectDto
            {
                SubjectId = subjectId,
                Name = subjectName,
                Code = subjectCode
            };
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<IReadOnlyCollection<LearnerDto>> GetLearnersForCurrentSchoolAsync(CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<LearnerDto>();
        }

        var hasDateOfBirth = await HasColumnAsync(connection, "institution", "Learner", "DateOfBirth", cancellationToken);
        var hasLearnerType = await HasColumnAsync(connection, "institution", "Learner", "LearnerType", cancellationToken);
        var hasAddressId = await HasColumnAsync(connection, "institution", "Learner", "AddressId", cancellationToken);
        var learnerTypeSelect = hasLearnerType
            ? "l.LearnerType"
            : "CAST('FullDay' AS NVARCHAR(20)) AS LearnerType";
        var addressColumns = hasAddressId
            ? "l.AddressId, a.AddressLine1, a.AddressLine2, a.City, a.ProvinceState, a.PostalCode, a.Country"
            : "CAST(NULL AS INT), CAST(NULL AS NVARCHAR(200)), CAST(NULL AS NVARCHAR(200)), CAST(NULL AS NVARCHAR(100)), CAST(NULL AS NVARCHAR(100)), CAST(NULL AS NVARCHAR(20)), CAST(NULL AS NVARCHAR(100))";
        using var command = new SqlCommand(
            $@"SELECT l.Id, l.FirstName, l.Surname, l.Grade,
                      {(hasDateOfBirth ? "CONVERT(NVARCHAR(10), l.DateOfBirth, 23)" : "CAST(NULL AS NVARCHAR(10))")} AS DateOfBirth,
                      {addressColumns},
                      {learnerTypeSelect}
              FROM institution.Learner l
              {(hasAddressId ? "LEFT JOIN institution.Addresses a ON a.AddressId = l.AddressId" : string.Empty)}
              WHERE l.TenantId = @TenantId
                AND l.IsArchived = 0
              ORDER BY l.Id ASC;",
            connection);
        command.Parameters.AddWithValue("@TenantId", tenantId.Value);

        var learners = new List<LearnerDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            learners.Add(new LearnerDto
            {
                Id = reader.GetInt32(0),
                FirstName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                Surname = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                Grade = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                DateOfBirth = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                LearnerType = reader.IsDBNull(12) ? "FullDay" : reader.GetString(12),
                Address = AddressPersistence.ReadAddress(reader, 5)
            });
        }

        return learners;
    }

    public async Task<IReadOnlyCollection<SubjectDto>> GetAllSubjectsForCurrentTenantAsync(CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<SubjectDto>();
        }

        using var command = new SqlCommand(
            @"SELECT Id, Name, Code, IsActive
              FROM institution.Subject
              WHERE TenantId = @TenantId
              ORDER BY Name ASC;",
            connection);
        command.Parameters.AddWithValue("@TenantId", tenantId.Value);

        var subjects = new List<SubjectDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            subjects.Add(new SubjectDto
            {
                Id = reader.GetInt32(0),
                Name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                Code = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                IsActive = !reader.IsDBNull(3) && reader.GetBoolean(3)
            });
        }

        return subjects;
    }

    public async Task<IReadOnlyCollection<WorkDto>> GetWorkItemsForCurrentSchoolAsync(CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<WorkDto>();
        }

        var hasWorkTermColumn = await HasColumnAsync(connection, "institution", "Work", "Term", cancellationToken);
        var termProjection = hasWorkTermColumn ? "ISNULL(w.Term, '')" : "CAST('' AS NVARCHAR(20))";

        using var command = new SqlCommand(
            $@"SELECT w.Id,
                     w.SchoolId,
                     ISNULL(w.Title, ''),
                                         ISNULL(w.SubjectId, 0),
                                         ISNULL(s.Name, ''),
                     ISNULL(w.Description, ''),
                                         ISNULL(w.WorkTypeId, 0),
                                         ISNULL(wt.Name, ''),
                     {termProjection},
                     w.ClassId,
                     ISNULL(c.Name, ''),
                     ISNULL(CONVERT(NVARCHAR(10), w.DueDate, 23), ''),
                                         ISNULL(w.TotalMark, ISNULL(w.MaxScore, 0)),
                     w.IsArchived
              FROM institution.Work AS w
              LEFT JOIN institution.Class AS c ON c.Id = w.ClassId
                            LEFT JOIN institution.Subject AS s ON s.Id = w.SubjectId AND s.TenantId = w.SchoolId
                            LEFT JOIN institution.WorkTypes AS wt ON wt.Id = w.WorkTypeId
              WHERE w.SchoolId = @SchoolId
                AND w.IsArchived = 0
              ORDER BY w.DueDate ASC, w.Id DESC;",
            connection);
        command.Parameters.AddWithValue("@SchoolId", tenantId.Value);

        var workItems = new List<WorkDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            workItems.Add(new WorkDto
            {
                Id = reader.GetInt32(0),
                SchoolId = reader.GetInt32(1),
                Title = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                SubjectId = reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                SubjectName = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                Description = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                WorkTypeId = reader.IsDBNull(6) ? 0 : reader.GetInt32(6),
                WorkType = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                Term = reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                ClassId = reader.GetInt32(9),
                ClassName = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                DueDate = reader.IsDBNull(11) ? string.Empty : reader.GetString(11),
                TotalMark = reader.IsDBNull(12) ? 0 : reader.GetInt32(12),
                IsArchived = !reader.IsDBNull(13) && reader.GetBoolean(13)
            });
        }

        return workItems;
    }

    public async Task<IReadOnlyCollection<WorkTypeLookupDto>> GetWorkTypesAsync(CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        using var command = new SqlCommand(
            @"SELECT Id, Name
              FROM institution.WorkTypes
              ORDER BY Id ASC;",
            connection);

        var workTypes = new List<WorkTypeLookupDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            workTypes.Add(new WorkTypeLookupDto
            {
                Id = reader.GetInt32(0),
                Name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1)
            });
        }

        return workTypes;
    }

    public async Task<IReadOnlyCollection<WorkDto>> GetWorkItemsForClassAsync(int classId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<WorkDto>();
        }

        var hasWorkTermColumn = await HasColumnAsync(connection, "institution", "Work", "Term", cancellationToken);
        var termProjection = hasWorkTermColumn ? "ISNULL(w.Term, '')" : "CAST('' AS NVARCHAR(20))";

        using var command = new SqlCommand(
            $@"SELECT w.Id,
                     w.SchoolId,
                     ISNULL(w.Title, ''),
                     ISNULL(w.SubjectId, 0),
                     ISNULL(s.Name, ''),
                     ISNULL(w.Description, ''),
                                         ISNULL(w.WorkTypeId, 0),
                                         ISNULL(wt.Name, ''),
                     {termProjection},
                     w.ClassId,
                     ISNULL(c.Name, ''),
                     ISNULL(CONVERT(NVARCHAR(10), w.DueDate, 23), ''),
                                         ISNULL(w.TotalMark, ISNULL(w.MaxScore, 0)),
                     w.IsArchived
              FROM institution.Work AS w
              LEFT JOIN institution.Class AS c ON c.Id = w.ClassId
              LEFT JOIN institution.Subject AS s ON s.Id = w.SubjectId AND s.TenantId = w.SchoolId
                            LEFT JOIN institution.WorkTypes AS wt ON wt.Id = w.WorkTypeId
              WHERE w.SchoolId = @SchoolId
                AND w.ClassId = @ClassId
                AND w.IsArchived = 0
              ORDER BY w.DueDate ASC, w.Id DESC;",
            connection);
        command.Parameters.AddWithValue("@SchoolId", tenantId.Value);
        command.Parameters.AddWithValue("@ClassId", classId);

        var workItems = new List<WorkDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            workItems.Add(new WorkDto
            {
                Id = reader.GetInt32(0),
                SchoolId = reader.GetInt32(1),
                Title = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                SubjectId = reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                SubjectName = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                Description = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                WorkTypeId = reader.IsDBNull(6) ? 0 : reader.GetInt32(6),
                WorkType = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                Term = reader.IsDBNull(8) ? string.Empty : reader.GetString(8),
                ClassId = reader.GetInt32(9),
                ClassName = reader.IsDBNull(10) ? string.Empty : reader.GetString(10),
                DueDate = reader.IsDBNull(11) ? string.Empty : reader.GetString(11),
                TotalMark = reader.IsDBNull(12) ? 0 : reader.GetInt32(12),
                IsArchived = !reader.IsDBNull(13) && reader.GetBoolean(13)
            });
        }

        return workItems;
    }

    public async Task<WorkDetailDto?> GetWorkDetailForClassAsync(int classId, int workId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var hasMarkCommentColumn = await HasColumnAsync(connection, "institution", "Mark", "Comment", cancellationToken);
        var hasTeacherCommentsColumn = await HasColumnAsync(connection, "institution", "Mark", "TeacherComments", cancellationToken);

        WorkDetailDto? detail;
        var schoolId = 0;
        var workSubjectId = 0;
        var workSubjectName = string.Empty;
        using (var workCommand = new SqlCommand(
            @"SELECT w.Id,
                     w.ClassId,
                     ISNULL(w.SchoolId, 0),
                     ISNULL(w.SubjectId, 0),
                     ISNULL(s.Name, ''),
                     ISNULL(w.Title, ''),
                     ISNULL(wt.Name, ''),
                     ISNULL(CONVERT(NVARCHAR(10), w.DueDate, 23), ''),
                     ISNULL(w.TotalMark, ISNULL(w.MaxScore, 0))
              FROM institution.Work AS w
              LEFT JOIN institution.Subject AS s ON s.Id = w.SubjectId AND s.TenantId = w.SchoolId
              LEFT JOIN institution.WorkTypes AS wt ON wt.Id = w.WorkTypeId
              WHERE w.Id = @WorkId
                AND w.ClassId = @ClassId
                AND w.IsArchived = 0;",
            connection))
        {
            workCommand.Parameters.AddWithValue("@WorkId", workId);
            workCommand.Parameters.AddWithValue("@ClassId", classId);

            using var reader = await workCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            detail = new WorkDetailDto
            {
                WorkId = reader.GetInt32(0),
                ClassId = reader.GetInt32(1),
                Title = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                SubjectName = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
                WorkType = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                DueDate = reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                TotalMark = reader.IsDBNull(8) ? 0 : reader.GetInt32(8)
            };

            schoolId = reader.IsDBNull(2) ? 0 : reader.GetInt32(2);
            workSubjectId = reader.IsDBNull(3) ? 0 : reader.GetInt32(3);
            workSubjectName = reader.IsDBNull(4) ? string.Empty : reader.GetString(4);
        }

        if (workSubjectId <= 0)
        {
            return detail;
        }

        var markCommentProjection = hasMarkCommentColumn
            ? "ISNULL(m.Comment, '')"
            : hasTeacherCommentsColumn
                ? "ISNULL(m.TeacherComments, '')"
                : "CAST('' AS NVARCHAR(500))";

        var learners = new List<WorkLearnerMarkDto>();
        using var marksCommand = new SqlCommand(
            $@"SELECT l.Id,
                     ISNULL(l.FirstName, ''),
                     ISNULL(l.Surname, ''),
                     ISNULL(l.Grade, ''),
                     m.Score,
                     {markCommentProjection} AS Comment
              FROM institution.ClassEnrolment AS ce
              INNER JOIN institution.Learner AS l ON l.Id = ce.LearnerId
              LEFT JOIN institution.Mark AS m
                     ON m.LearnerId = l.Id
                    AND m.TenantId = @SchoolId
                                        AND (m.SubjectId = @SubjectId OR (@SubjectName <> '' AND m.Subject = @SubjectName))
              WHERE ce.ClassId = @ClassId
                AND l.TenantId = @SchoolId
                AND l.IsArchived = 0
              ORDER BY l.FirstName ASC, l.Surname ASC;",
            connection);
        marksCommand.Parameters.AddWithValue("@ClassId", classId);
        marksCommand.Parameters.AddWithValue("@SchoolId", schoolId);
        marksCommand.Parameters.AddWithValue("@SubjectId", workSubjectId);
                marksCommand.Parameters.AddWithValue("@SubjectName", workSubjectName);

        using var marksReader = await marksCommand.ExecuteReaderAsync(cancellationToken);
        while (await marksReader.ReadAsync(cancellationToken))
        {
            var firstName = marksReader.IsDBNull(1) ? string.Empty : marksReader.GetString(1);
            var surname = marksReader.IsDBNull(2) ? string.Empty : marksReader.GetString(2);

            learners.Add(new WorkLearnerMarkDto
            {
                LearnerId = marksReader.GetInt32(0),
                LearnerName = string.Join(" ", new[] { firstName, surname }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim(),
                Grade = marksReader.IsDBNull(3) ? string.Empty : marksReader.GetString(3),
                TotalMark = detail.TotalMark,
                MarkObtained = marksReader.IsDBNull(4) ? null : Convert.ToInt32(Math.Round(Convert.ToDecimal(marksReader.GetValue(4)), MidpointRounding.AwayFromZero)),
                Comment = marksReader.IsDBNull(5) ? string.Empty : marksReader.GetString(5)
            });
        }

        detail.Learners = learners;
        return detail;
    }

    public async Task<bool> SaveWorkMarksAsync(int classId, int workId, IReadOnlyCollection<SaveLearnerMarkDto> marks, CancellationToken cancellationToken = default)
    {
        if (marks is null)
        {
            return false;
        }

        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            int totalMark;
            int subjectId;
            int schoolId;
                        string subjectName;
            using (var workCommand = new SqlCommand(
                                @"SELECT ISNULL(TotalMark, ISNULL(MaxScore, 0)),
                                                 ISNULL(SubjectId, 0),
                                                                                                 ISNULL(SchoolId, 0),
                                                                                                 ISNULL(s.Name, '')
                                    FROM institution.Work w
                                    LEFT JOIN institution.Subject s ON s.Id = w.SubjectId AND s.TenantId = w.SchoolId
                                    WHERE w.Id = @WorkId
                                        AND w.ClassId = @ClassId
                                        AND w.IsArchived = 0;",
                connection,
                transaction))
            {
                workCommand.Parameters.AddWithValue("@WorkId", workId);
                workCommand.Parameters.AddWithValue("@ClassId", classId);

                using var reader = await workCommand.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return false;
                }

                totalMark = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0));
                subjectId = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
                schoolId = reader.IsDBNull(2) ? 0 : reader.GetInt32(2);
                subjectName = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                if (subjectId <= 0 || schoolId <= 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return false;
                }
            }

            var hasMarkCommentColumn = await HasColumnAsync(connection, "institution", "Mark", "Comment", cancellationToken, transaction);
            var hasTeacherCommentsColumn = await HasColumnAsync(connection, "institution", "Mark", "TeacherComments", cancellationToken, transaction);

            foreach (var mark in marks)
            {
                using var learnerCheckCommand = new SqlCommand(
                    @"SELECT COUNT(1)
                      FROM institution.ClassEnrolment AS ce
                      INNER JOIN institution.Learner AS l ON l.Id = ce.LearnerId
                      WHERE ce.ClassId = @ClassId
                        AND ce.LearnerId = @LearnerId
                        AND l.TenantId = @SchoolId
                        AND l.IsArchived = 0;",
                    connection,
                    transaction);
                learnerCheckCommand.Parameters.AddWithValue("@ClassId", classId);
                learnerCheckCommand.Parameters.AddWithValue("@LearnerId", mark.LearnerId);
                learnerCheckCommand.Parameters.AddWithValue("@SchoolId", schoolId);

                var learnerExists = Convert.ToInt32(await learnerCheckCommand.ExecuteScalarAsync(cancellationToken)) > 0;
                if (!learnerExists)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return false;
                }

                var markValue = mark.MarkObtained;
                if (markValue.HasValue && (markValue.Value < 0 || markValue.Value > totalMark))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return false;
                }

                if (!markValue.HasValue)
                {
                    continue;
                }

                var commentSetClause = hasMarkCommentColumn
                    ? "Comment = @Comment,"
                    : hasTeacherCommentsColumn
                        ? "TeacherComments = @Comment,"
                        : string.Empty;

                using var updateCommand = new SqlCommand(
                    $@"UPDATE institution.Mark
                      SET Score = @Score,
                          {commentSetClause}
                          Subject = @Subject,
                          SubjectId = @SubjectId
                      WHERE LearnerId = @LearnerId
                        AND TenantId = @SchoolId
                        AND (SubjectId = @SubjectId OR (@Subject <> '' AND Subject = @Subject));",
                    connection,
                    transaction);
                updateCommand.Parameters.AddWithValue("@LearnerId", mark.LearnerId);
                updateCommand.Parameters.AddWithValue("@SchoolId", schoolId);
                updateCommand.Parameters.AddWithValue("@SubjectId", subjectId);
                updateCommand.Parameters.AddWithValue("@Subject", subjectName);
                updateCommand.Parameters.AddWithValue("@Score", markValue.Value);
                if (hasMarkCommentColumn || hasTeacherCommentsColumn)
                {
                    updateCommand.Parameters.AddWithValue("@Comment", string.IsNullOrWhiteSpace(mark.Comment) ? DBNull.Value : mark.Comment.Trim());
                }

                var affected = await updateCommand.ExecuteNonQueryAsync(cancellationToken);
                if (affected > 0)
                {
                    continue;
                }

                var insertColumns = new List<string> { "Id", "TenantId", "LearnerId", "Subject", "SubjectId", "Score" };
                var insertValues = new List<string> { "@Id", "@TenantId", "@LearnerId", "@Subject", "@SubjectId", "@Score" };
                if (hasMarkCommentColumn)
                {
                    insertColumns.Add("Comment");
                    insertValues.Add("@Comment");
                }
                else if (hasTeacherCommentsColumn)
                {
                    insertColumns.Add("TeacherComments");
                    insertValues.Add("@Comment");
                }

                var nextId = await GetNextIdAsync(connection, transaction, "institution.Mark", cancellationToken);
                using var insertCommand = new SqlCommand(
                    $@"INSERT INTO institution.Mark ({string.Join(", ", insertColumns)})
                       VALUES ({string.Join(", ", insertValues)});",
                    connection,
                    transaction);
                insertCommand.Parameters.AddWithValue("@Id", nextId);
                insertCommand.Parameters.AddWithValue("@TenantId", schoolId);
                insertCommand.Parameters.AddWithValue("@LearnerId", mark.LearnerId);
                insertCommand.Parameters.AddWithValue("@Subject", subjectName);
                insertCommand.Parameters.AddWithValue("@SubjectId", subjectId);
                insertCommand.Parameters.AddWithValue("@Score", markValue.Value);
                if (hasMarkCommentColumn || hasTeacherCommentsColumn)
                {
                    insertCommand.Parameters.AddWithValue("@Comment", string.IsNullOrWhiteSpace(mark.Comment) ? DBNull.Value : mark.Comment.Trim());
                }

                await insertCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<WorkDto> CreateWorkItemForClassAsync(int classId, WorkUpsertRequestDto request, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            throw new InvalidOperationException("No tenant found in institution.Tenant.");
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            var hasWorkTermColumn = await HasColumnAsync(connection, "institution", "Work", "Term", cancellationToken, transaction);
            var className = await ResolveClassNameAsync(connection, transaction, tenantId.Value, classId, cancellationToken);
            if (string.IsNullOrWhiteSpace(className))
            {
                throw new InvalidOperationException("Selected class does not exist for this school.");
            }

            var subjectName = await ResolveClassAssignedSubjectNameAsync(connection, transaction, classId, tenantId.Value, request.SubjectId, cancellationToken);
            if (string.IsNullOrWhiteSpace(subjectName))
            {
                throw new InvalidOperationException("Selected subject is not assigned to this class.");
            }

                        var workTypeName = await ResolveWorkTypeNameAsync(connection, transaction, request.WorkTypeId, cancellationToken);
                        if (string.IsNullOrWhiteSpace(workTypeName))
                        {
                                throw new InvalidOperationException("Selected work type is invalid.");
                        }

            var nextId = await GetNextIdAsync(connection, transaction, "institution.Work", cancellationToken);
            var insertColumns = hasWorkTermColumn
                ? "Id, SchoolId, Title, SubjectId, Description, WorkTypeId, WorkType, Term, ClassId, DueDate, TotalMark, MaxScore, IsArchived"
                : "Id, SchoolId, Title, SubjectId, Description, WorkTypeId, WorkType, ClassId, DueDate, TotalMark, MaxScore, IsArchived";
            var insertValues = hasWorkTermColumn
                ? "@Id, @SchoolId, @Title, @SubjectId, @Description, @WorkTypeId, @WorkType, @Term, @ClassId, @DueDate, @TotalMark, @TotalMark, 0"
                : "@Id, @SchoolId, @Title, @SubjectId, @Description, @WorkTypeId, @WorkType, @ClassId, @DueDate, @TotalMark, @TotalMark, 0";
            using var command = new SqlCommand(
                                $@"INSERT INTO institution.Work ({insertColumns})
                                    VALUES ({insertValues});",
                connection,
                transaction);
            command.Parameters.AddWithValue("@Id", nextId);
            command.Parameters.AddWithValue("@SchoolId", tenantId.Value);
            command.Parameters.AddWithValue("@Title", request.Title.Trim());
            command.Parameters.AddWithValue("@SubjectId", request.SubjectId);
            command.Parameters.AddWithValue("@Description", string.IsNullOrWhiteSpace(request.Description) ? DBNull.Value : request.Description.Trim());
            command.Parameters.AddWithValue("@WorkTypeId", request.WorkTypeId);
            command.Parameters.AddWithValue("@WorkType", workTypeName);
            if (hasWorkTermColumn)
            {
                command.Parameters.AddWithValue("@Term", request.Term.Trim());
            }
            command.Parameters.AddWithValue("@ClassId", classId);
            command.Parameters.AddWithValue("@DueDate", string.IsNullOrWhiteSpace(request.DueDate) ? DBNull.Value : request.DueDate.Trim());
            command.Parameters.AddWithValue("@TotalMark", request.TotalMark);

            await command.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new WorkDto
            {
                Id = nextId,
                SchoolId = tenantId.Value,
                Title = request.Title.Trim(),
                SubjectId = request.SubjectId,
                SubjectName = subjectName,
                Description = request.Description?.Trim() ?? string.Empty,
                WorkTypeId = request.WorkTypeId,
                WorkType = workTypeName,
                Term = hasWorkTermColumn ? request.Term.Trim() : string.Empty,
                ClassId = classId,
                ClassName = className,
                DueDate = request.DueDate?.Trim() ?? string.Empty,
                TotalMark = request.TotalMark,
                IsArchived = false
            };
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<WorkDto?> UpdateWorkItemForClassAsync(int classId, int workId, WorkUpsertRequestDto request, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        var className = await ResolveClassNameAsync(connection, null, tenantId.Value, classId, cancellationToken);
        if (string.IsNullOrWhiteSpace(className))
        {
            return null;
        }

        var subjectName = await ResolveClassAssignedSubjectNameAsync(connection, null, classId, tenantId.Value, request.SubjectId, cancellationToken);
        if (string.IsNullOrWhiteSpace(subjectName))
        {
            return null;
        }

        var workTypeName = await ResolveWorkTypeNameAsync(connection, null, request.WorkTypeId, cancellationToken);
        if (string.IsNullOrWhiteSpace(workTypeName))
        {
            return null;
        }

        var hasWorkTermColumn = await HasColumnAsync(connection, "institution", "Work", "Term", cancellationToken);
        var termSetClause = hasWorkTermColumn ? "Term = @Term," : string.Empty;

        using var command = new SqlCommand(
            $@"UPDATE institution.Work
              SET Title = @Title,
                  SubjectId = @SubjectId,
                  Description = @Description,
                  WorkTypeId = @WorkTypeId,
                  WorkType = @WorkType,
                  {termSetClause}
                  DueDate = @DueDate,
                                    TotalMark = @TotalMark,
                                    MaxScore = @TotalMark
              WHERE Id = @Id
                AND SchoolId = @SchoolId
                AND ClassId = @ClassId
                AND IsArchived = 0;",
            connection);
        command.Parameters.AddWithValue("@Id", workId);
        command.Parameters.AddWithValue("@SchoolId", tenantId.Value);
        command.Parameters.AddWithValue("@ClassId", classId);
        command.Parameters.AddWithValue("@Title", request.Title.Trim());
        command.Parameters.AddWithValue("@SubjectId", request.SubjectId);
        command.Parameters.AddWithValue("@Description", string.IsNullOrWhiteSpace(request.Description) ? DBNull.Value : request.Description.Trim());
        command.Parameters.AddWithValue("@WorkTypeId", request.WorkTypeId);
        command.Parameters.AddWithValue("@WorkType", workTypeName);
        if (hasWorkTermColumn)
        {
            command.Parameters.AddWithValue("@Term", request.Term.Trim());
        }
        command.Parameters.AddWithValue("@DueDate", string.IsNullOrWhiteSpace(request.DueDate) ? DBNull.Value : request.DueDate.Trim());
        command.Parameters.AddWithValue("@TotalMark", request.TotalMark);

        var affected = await command.ExecuteNonQueryAsync(cancellationToken);
        if (affected == 0)
        {
            return null;
        }

        return new WorkDto
        {
            Id = workId,
            SchoolId = tenantId.Value,
            Title = request.Title.Trim(),
            SubjectId = request.SubjectId,
            SubjectName = subjectName,
            Description = request.Description?.Trim() ?? string.Empty,
            WorkTypeId = request.WorkTypeId,
            WorkType = workTypeName,
            Term = hasWorkTermColumn ? request.Term.Trim() : string.Empty,
            ClassId = classId,
            ClassName = className,
            DueDate = request.DueDate?.Trim() ?? string.Empty,
            TotalMark = request.TotalMark,
            IsArchived = false
        };
    }

    public async Task<bool> ArchiveWorkItemForClassAsync(int classId, int workId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return false;
        }

        using var command = new SqlCommand(
            @"UPDATE institution.Work
              SET IsArchived = 1
              WHERE Id = @Id
                AND SchoolId = @SchoolId
                AND ClassId = @ClassId
                AND IsArchived = 0;",
            connection);
        command.Parameters.AddWithValue("@Id", workId);
        command.Parameters.AddWithValue("@SchoolId", tenantId.Value);
        command.Parameters.AddWithValue("@ClassId", classId);

        var affected = await command.ExecuteNonQueryAsync(cancellationToken);
        return affected > 0;
    }

    public async Task<WorkDto> CreateWorkItemAsync(WorkUpsertRequestDto request, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            throw new InvalidOperationException("No tenant found in institution.Tenant.");
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            var hasWorkTermColumn = await HasColumnAsync(connection, "institution", "Work", "Term", cancellationToken, transaction);
            var className = await ResolveClassNameAsync(connection, transaction, tenantId.Value, request.ClassId, cancellationToken);
            if (string.IsNullOrWhiteSpace(className))
            {
                throw new InvalidOperationException("Selected class does not exist for this school.");
            }

            var subjectName = await ResolveSubjectNameAsync(connection, transaction, tenantId.Value, request.SubjectId, cancellationToken);
            if (string.IsNullOrWhiteSpace(subjectName))
            {
                throw new InvalidOperationException("Selected subject does not exist for this school.");
            }

                        var workTypeName = await ResolveWorkTypeNameAsync(connection, transaction, request.WorkTypeId, cancellationToken);
                        if (string.IsNullOrWhiteSpace(workTypeName))
                        {
                                throw new InvalidOperationException("Selected work type is invalid.");
                        }

            var nextId = await GetNextIdAsync(connection, transaction, "institution.Work", cancellationToken);
            var insertColumns = hasWorkTermColumn
                ? "Id, SchoolId, Title, SubjectId, Description, WorkTypeId, WorkType, Term, ClassId, DueDate, TotalMark, MaxScore, IsArchived"
                : "Id, SchoolId, Title, SubjectId, Description, WorkTypeId, WorkType, ClassId, DueDate, TotalMark, MaxScore, IsArchived";
            var insertValues = hasWorkTermColumn
                ? "@Id, @SchoolId, @Title, @SubjectId, @Description, @WorkTypeId, @WorkType, @Term, @ClassId, @DueDate, @TotalMark, @TotalMark, 0"
                : "@Id, @SchoolId, @Title, @SubjectId, @Description, @WorkTypeId, @WorkType, @ClassId, @DueDate, @TotalMark, @TotalMark, 0";
            using var command = new SqlCommand(
                                $@"INSERT INTO institution.Work ({insertColumns})
                                    VALUES ({insertValues});",
                connection,
                transaction);
            command.Parameters.AddWithValue("@Id", nextId);
            command.Parameters.AddWithValue("@SchoolId", tenantId.Value);
                        command.Parameters.AddWithValue("@Title", request.Title.Trim());
            command.Parameters.AddWithValue("@SubjectId", request.SubjectId);
            command.Parameters.AddWithValue("@Description", string.IsNullOrWhiteSpace(request.Description) ? DBNull.Value : request.Description.Trim());
                        command.Parameters.AddWithValue("@WorkTypeId", request.WorkTypeId);
                        command.Parameters.AddWithValue("@WorkType", workTypeName);
            if (hasWorkTermColumn)
            {
                command.Parameters.AddWithValue("@Term", request.Term.Trim());
            }
            command.Parameters.AddWithValue("@ClassId", request.ClassId);
            command.Parameters.AddWithValue("@DueDate", string.IsNullOrWhiteSpace(request.DueDate) ? DBNull.Value : request.DueDate.Trim());
            command.Parameters.AddWithValue("@TotalMark", request.TotalMark);

            await command.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new WorkDto
            {
                Id = nextId,
                SchoolId = tenantId.Value,
                Title = request.Title.Trim(),
                SubjectId = request.SubjectId,
                SubjectName = subjectName,
                Description = request.Description?.Trim() ?? string.Empty,
                WorkTypeId = request.WorkTypeId,
                WorkType = workTypeName,
                Term = hasWorkTermColumn ? request.Term.Trim() : string.Empty,
                ClassId = request.ClassId,
                ClassName = className,
                DueDate = request.DueDate?.Trim() ?? string.Empty,
                TotalMark = request.TotalMark,
                IsArchived = false
            };
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<WorkDto?> UpdateWorkItemAsync(int workId, WorkUpsertRequestDto request, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        var className = await ResolveClassNameAsync(connection, null, tenantId.Value, request.ClassId, cancellationToken);
        if (string.IsNullOrWhiteSpace(className))
        {
            return null;
        }

        var subjectName = await ResolveSubjectNameAsync(connection, null, tenantId.Value, request.SubjectId, cancellationToken);
        if (string.IsNullOrWhiteSpace(subjectName))
        {
            return null;
        }

        var workTypeName = await ResolveWorkTypeNameAsync(connection, null, request.WorkTypeId, cancellationToken);
        if (string.IsNullOrWhiteSpace(workTypeName))
        {
            return null;
        }

        var hasWorkTermColumn = await HasColumnAsync(connection, "institution", "Work", "Term", cancellationToken);
        var termSetClause = hasWorkTermColumn ? "Term = @Term," : string.Empty;

        using var command = new SqlCommand(
            $@"UPDATE institution.Work
              SET Title = @Title,
                  SubjectId = @SubjectId,
                  Description = @Description,
                  WorkTypeId = @WorkTypeId,
                  WorkType = @WorkType,
                  {termSetClause}
                  ClassId = @ClassId,
                  DueDate = @DueDate,
                                    TotalMark = @TotalMark,
                                    MaxScore = @TotalMark
              WHERE Id = @Id
                AND SchoolId = @SchoolId
                AND IsArchived = 0;",
            connection);
        command.Parameters.AddWithValue("@Id", workId);
        command.Parameters.AddWithValue("@SchoolId", tenantId.Value);
        command.Parameters.AddWithValue("@Title", request.Title.Trim());
        command.Parameters.AddWithValue("@SubjectId", request.SubjectId);
        command.Parameters.AddWithValue("@Description", string.IsNullOrWhiteSpace(request.Description) ? DBNull.Value : request.Description.Trim());
        command.Parameters.AddWithValue("@WorkTypeId", request.WorkTypeId);
        command.Parameters.AddWithValue("@WorkType", workTypeName);
        if (hasWorkTermColumn)
        {
            command.Parameters.AddWithValue("@Term", request.Term.Trim());
        }
        command.Parameters.AddWithValue("@ClassId", request.ClassId);
        command.Parameters.AddWithValue("@DueDate", string.IsNullOrWhiteSpace(request.DueDate) ? DBNull.Value : request.DueDate.Trim());
        command.Parameters.AddWithValue("@TotalMark", request.TotalMark);

        var affected = await command.ExecuteNonQueryAsync(cancellationToken);
        if (affected == 0)
        {
            return null;
        }

        return new WorkDto
        {
            Id = workId,
            SchoolId = tenantId.Value,
            Title = request.Title.Trim(),
            SubjectId = request.SubjectId,
            SubjectName = subjectName,
            Description = request.Description?.Trim() ?? string.Empty,
            WorkTypeId = request.WorkTypeId,
            WorkType = workTypeName,
            Term = hasWorkTermColumn ? request.Term.Trim() : string.Empty,
            ClassId = request.ClassId,
            ClassName = className,
            DueDate = request.DueDate?.Trim() ?? string.Empty,
            TotalMark = request.TotalMark,
            IsArchived = false
        };
    }

    public async Task<bool> ArchiveWorkItemAsync(int workId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return false;
        }

        using var command = new SqlCommand(
            @"UPDATE institution.Work
              SET IsArchived = 1
              WHERE Id = @Id
                AND SchoolId = @SchoolId
                AND IsArchived = 0;",
            connection);
        command.Parameters.AddWithValue("@Id", workId);
        command.Parameters.AddWithValue("@SchoolId", tenantId.Value);

        var affected = await command.ExecuteNonQueryAsync(cancellationToken);
        return affected > 0;
    }

    public async Task<LearnerDetailDto?> GetLearnerDetailByIdAsync(int learnerId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        var hasDateOfBirth = await HasColumnAsync(connection, "institution", "Learner", "DateOfBirth", cancellationToken);
        var hasLearnerType = await HasColumnAsync(connection, "institution", "Learner", "LearnerType", cancellationToken);
        var hasParentGuardianContact = await HasColumnAsync(connection, "institution", "Learner", "ParentGuardianContact", cancellationToken);
        var hasParentUserId = await HasColumnAsync(connection, "institution", "Learner", "ParentUserId", cancellationToken);
        var hasAddressId = await HasColumnAsync(connection, "institution", "Learner", "AddressId", cancellationToken);
        var hasUserAddressId = await HasColumnAsync(connection, "dbo", "User", "AddressId", cancellationToken);
        var hasLearnerParentGuardianTable = await HasTableAsync(connection, "institution", "LearnerParentGuardian", cancellationToken);

        var parentUserIdSelect = hasParentUserId
            ? "l.ParentUserId"
            : "CAST(NULL AS INT) AS ParentUserId";
        var parentJoin = hasParentUserId
            ? "LEFT JOIN [User] pu ON pu.UserId = l.ParentUserId"
            : string.Empty;
        var parentUserNameSelect = hasParentUserId
            ? "ISNULL(pu.Name, '') AS ParentUserName"
            : "CAST('' AS NVARCHAR(200)) AS ParentUserName";
        var parentUserEmailSelect = hasParentUserId
            ? "ISNULL(pu.Email, '') AS ParentUserEmail"
            : "CAST('' AS NVARCHAR(255)) AS ParentUserEmail";
        var parentUserPhoneSelect = hasParentUserId
            ? "ISNULL(pu.CellPhoneNo, '') AS ParentUserPhone"
            : "CAST('' AS NVARCHAR(50)) AS ParentUserPhone";

        var learnerColumns = new List<string>
        {
            "Id",
            "FirstName",
            "Surname",
            "Grade",
            hasDateOfBirth ? "CONVERT(NVARCHAR(30), DateOfBirth, 23) AS DateOfBirth" : "CAST(NULL AS NVARCHAR(30)) AS DateOfBirth",
            hasParentGuardianContact ? "ParentGuardianContact" : "CAST(NULL AS NVARCHAR(200)) AS ParentGuardianContact",
            parentUserIdSelect,
            parentUserNameSelect,
            parentUserEmailSelect,
            parentUserPhoneSelect,
            hasParentUserId && hasUserAddressId ? "pu.AddressId AS ParentAddressId" : "CAST(NULL AS INT) AS ParentAddressId",
            hasParentUserId && hasUserAddressId ? "pa.AddressLine1 AS ParentAddressLine1" : "CAST(NULL AS NVARCHAR(200)) AS ParentAddressLine1",
            hasParentUserId && hasUserAddressId ? "pa.AddressLine2 AS ParentAddressLine2" : "CAST(NULL AS NVARCHAR(200)) AS ParentAddressLine2",
            hasParentUserId && hasUserAddressId ? "pa.City AS ParentCity" : "CAST(NULL AS NVARCHAR(100)) AS ParentCity",
            hasParentUserId && hasUserAddressId ? "pa.ProvinceState AS ParentProvinceState" : "CAST(NULL AS NVARCHAR(100)) AS ParentProvinceState",
            hasParentUserId && hasUserAddressId ? "pa.PostalCode AS ParentPostalCode" : "CAST(NULL AS NVARCHAR(20)) AS ParentPostalCode",
            hasParentUserId && hasUserAddressId ? "pa.Country AS ParentCountry" : "CAST(NULL AS NVARCHAR(100)) AS ParentCountry",
            hasAddressId ? "l.AddressId" : "CAST(NULL AS INT) AS AddressId",
            hasAddressId ? "la.AddressLine1 AS AddressLine1" : "CAST(NULL AS NVARCHAR(200)) AS AddressLine1",
            hasAddressId ? "la.AddressLine2 AS AddressLine2" : "CAST(NULL AS NVARCHAR(200)) AS AddressLine2",
            hasAddressId ? "la.City AS City" : "CAST(NULL AS NVARCHAR(100)) AS City",
            hasAddressId ? "la.ProvinceState AS ProvinceState" : "CAST(NULL AS NVARCHAR(100)) AS ProvinceState",
            hasAddressId ? "la.PostalCode AS PostalCode" : "CAST(NULL AS NVARCHAR(20)) AS PostalCode",
            hasAddressId ? "la.Country AS Country" : "CAST(NULL AS NVARCHAR(100)) AS Country",
            hasLearnerType ? "l.LearnerType" : "CAST('FullDay' AS NVARCHAR(20)) AS LearnerType"
        };

        using var learnerCommand = new SqlCommand(
            $@"SELECT {string.Join(", ", learnerColumns)}
               FROM institution.Learner l
               {parentJoin}
               {(hasParentUserId && hasUserAddressId ? "LEFT JOIN institution.Addresses pa ON pa.AddressId = pu.AddressId" : string.Empty)}
               {(hasAddressId ? "LEFT JOIN institution.Addresses la ON la.AddressId = l.AddressId" : string.Empty)}
               WHERE l.Id = @LearnerId
                 AND l.TenantId = @TenantId
                 AND l.IsArchived = 0;",
            connection);
        learnerCommand.Parameters.AddWithValue("@LearnerId", learnerId);
        learnerCommand.Parameters.AddWithValue("@TenantId", tenantId.Value);

        using var reader = await learnerCommand.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var learnerIdValue = reader.GetInt32(0);
        var firstName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
        var surname = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
        var grade = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
        var dateOfBirth = reader.IsDBNull(4) ? string.Empty : reader.GetString(4);
        var parentGuardianContact = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
        var parentGuardian = DeserializeParentGuardian(parentGuardianContact);
        var parentUserName = reader.IsDBNull(7) ? string.Empty : reader.GetString(7);
        var parentUserEmail = reader.IsDBNull(8) ? string.Empty : reader.GetString(8);
        var parentUserPhone = reader.IsDBNull(9) ? string.Empty : reader.GetString(9);
        parentGuardian = MergeParentGuardianFromLinkedUser(parentGuardian, parentUserName, parentUserEmail, parentUserPhone);
        var linkedParentAddress = AddressPersistence.ReadAddress(reader, 10);
        if (AddressIsEmpty(parentGuardian.Address))
        {
            parentGuardian.Address = linkedParentAddress;
        }
        var learnerAddress = AddressPersistence.ReadAddress(reader, 17);
        var learnerType = reader.IsDBNull(24) ? "FullDay" : reader.GetString(24);

        reader.Close();

        if (hasLearnerParentGuardianTable)
        {
            var tableParentGuardian = await TryGetParentGuardianFromFallbackTableAsync(connection, learnerId, cancellationToken);
            if (tableParentGuardian is not null)
            {
                parentGuardian = MergeParentGuardianFromFallbackTable(parentGuardian, tableParentGuardian);
            }
        }

        var detail = new LearnerDetailDto
        {
            LearnerId = learnerIdValue,
            FirstName = firstName,
            Surname = surname,
            Grade = grade,
            DateOfBirth = dateOfBirth,
            LearnerType = learnerType,
            Address = learnerAddress,
            ParentGuardianContact = parentGuardianContact,
            ParentGuardian = parentGuardian
        };

        detail.AcademicRecords = await GetLearnerAcademicRecordsAsync(learnerId, cancellationToken);
        return detail;
    }

    public async Task<LearnerDocumentDto?> CreateLearnerDocumentAsync(
        int learnerId,
        string documentName,
        string documentType,
        string filePath,
        CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        using var command = new SqlCommand(
            @"INSERT INTO institution.LearnerDocuments (LearnerId, DocumentName, DocumentType, Filepath)
              OUTPUT INSERTED.DocumentId, INSERTED.LearnerId, INSERTED.DocumentName, INSERTED.DocumentType, INSERTED.UploadedAt
              SELECT Id, @DocumentName, @DocumentType, @Filepath
              FROM institution.Learner
              WHERE Id = @LearnerId
                AND TenantId = @TenantId
                AND IsArchived = 0;",
            connection);
        command.Parameters.Add("@LearnerId", SqlDbType.Int).Value = learnerId;
        command.Parameters.Add("@TenantId", SqlDbType.Int).Value = tenantId.Value;
        command.Parameters.Add("@DocumentName", SqlDbType.NVarChar, 255).Value = documentName;
        command.Parameters.Add("@DocumentType", SqlDbType.NVarChar, 100).Value = documentType;
        command.Parameters.Add("@Filepath", SqlDbType.NVarChar, 500).Value = filePath;

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new LearnerDocumentDto
        {
            DocumentId = reader.GetInt32(0),
            LearnerId = reader.GetInt32(1),
            DocumentName = reader.GetString(2),
            DocumentType = reader.GetString(3),
            UploadedAt = reader.GetDateTime(4)
        };
    }

    public async Task<IReadOnlyCollection<LearnerDocumentDto>?> GetLearnerDocumentsAsync(
        int learnerId,
        CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        using var command = new SqlCommand(
            @"SELECT d.DocumentId, d.LearnerId, d.DocumentName, d.DocumentType, d.UploadedAt
              FROM institution.Learner AS l
              LEFT JOIN institution.LearnerDocuments AS d ON d.LearnerId = l.Id
              WHERE l.Id = @LearnerId
                AND l.TenantId = @TenantId
                AND l.IsArchived = 0
              ORDER BY d.UploadedAt DESC;",
            connection);
        command.Parameters.Add("@LearnerId", SqlDbType.Int).Value = learnerId;
        command.Parameters.Add("@TenantId", SqlDbType.Int).Value = tenantId.Value;

        var documents = new List<LearnerDocumentDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        do
        {
            if (reader.IsDBNull(0))
            {
                continue;
            }

            documents.Add(new LearnerDocumentDto
            {
                DocumentId = reader.GetInt32(0),
                LearnerId = reader.GetInt32(1),
                DocumentName = reader.GetString(2),
                DocumentType = reader.GetString(3),
                UploadedAt = reader.GetDateTime(4)
            });
        } while (await reader.ReadAsync(cancellationToken));

        return documents;
    }

    public async Task<string?> GetLearnerDocumentFilePathAsync(
        int learnerId,
        int documentId,
        CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        using var command = new SqlCommand(
            @"SELECT d.Filepath
              FROM institution.LearnerDocuments AS d
              INNER JOIN institution.Learner AS l ON l.Id = d.LearnerId
              WHERE d.DocumentId = @DocumentId
                AND l.Id = @LearnerId
                AND l.TenantId = @TenantId
                AND l.IsArchived = 0;",
            connection);
        command.Parameters.Add("@DocumentId", SqlDbType.Int).Value = documentId;
        command.Parameters.Add("@LearnerId", SqlDbType.Int).Value = learnerId;
        command.Parameters.Add("@TenantId", SqlDbType.Int).Value = tenantId.Value;

        var filePath = await command.ExecuteScalarAsync(cancellationToken);
        return filePath is null || filePath == DBNull.Value ? null : Convert.ToString(filePath);
    }

    public async Task<string?> DeleteLearnerDocumentAsync(
        int learnerId,
        int documentId,
        CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        using var command = new SqlCommand(
            @"DELETE d
              OUTPUT DELETED.Filepath
              FROM institution.LearnerDocuments AS d
              INNER JOIN institution.Learner AS l ON l.Id = d.LearnerId
              WHERE d.DocumentId = @DocumentId
                AND l.Id = @LearnerId
                AND l.TenantId = @TenantId
                AND l.IsArchived = 0;",
            connection);
        command.Parameters.Add("@DocumentId", SqlDbType.Int).Value = documentId;
        command.Parameters.Add("@LearnerId", SqlDbType.Int).Value = learnerId;
        command.Parameters.Add("@TenantId", SqlDbType.Int).Value = tenantId.Value;

        var filePath = await command.ExecuteScalarAsync(cancellationToken);
        return filePath is null || filePath == DBNull.Value ? null : Convert.ToString(filePath);
    }

    public async Task<IReadOnlyCollection<LearnerAcademicRecordDto>> GetLearnerAcademicRecordsAsync(int learnerId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<LearnerAcademicRecordDto>();
        }

        var hasTeacherComments = await HasColumnAsync(connection, "institution", "Mark", "TeacherComments", cancellationToken);
        var hasTermColumn = await HasColumnAsync(connection, "institution", "Mark", "TermOrPeriod", cancellationToken);
        var hasAssessmentNameColumn = await HasColumnAsync(connection, "institution", "Mark", "AssessmentName", cancellationToken);
        var hasAssessmentOrExamColumn = await HasColumnAsync(connection, "institution", "Mark", "AssessmentOrExamName", cancellationToken);
        var hasExamNameColumn = await HasColumnAsync(connection, "institution", "Mark", "ExamName", cancellationToken);

        var termProjection = hasTermColumn
            ? "ISNULL(CAST(m.TermOrPeriod AS NVARCHAR(100)), '')"
            : "CAST('' AS NVARCHAR(100))";

        var assessmentProjection = hasAssessmentNameColumn
            ? "ISNULL(CAST(m.AssessmentName AS NVARCHAR(200)), '')"
            : hasAssessmentOrExamColumn
                ? "ISNULL(CAST(m.AssessmentOrExamName AS NVARCHAR(200)), '')"
                : hasExamNameColumn
                    ? "ISNULL(CAST(m.ExamName AS NVARCHAR(200)), '')"
                    : "CAST('' AS NVARCHAR(200))";

        var commentsProjection = hasTeacherComments
            ? "ISNULL(m.TeacherComments, '')"
            : "CAST('' AS NVARCHAR(MAX))";

        using var command = new SqlCommand(
            $@"SELECT
                    ISNULL(s.Name, 'Unknown Subject') AS SubjectName,
                    {assessmentProjection} AS AssessmentOrExamName,
                    ISNULL(s.Code, '') AS SubjectCode,
                    {termProjection} AS TermOrPeriod,
                    CASE
                        WHEN ISNULL(m.Score, 0) < 0 THEN 0
                        WHEN ISNULL(m.Score, 0) > 100 THEN 100
                        ELSE CONVERT(DECIMAL(5,2), ISNULL(m.Score, 0))
                    END AS GradeOrMarkPercent,
                    {commentsProjection} AS TeacherRemarks
            FROM institution.Mark AS m
            INNER JOIN institution.Learner AS l
                ON l.Id = m.LearnerId
                AND l.TenantId = @TenantId
                AND l.IsArchived = 0
            LEFT JOIN institution.Subject AS s
                ON s.Id = m.SubjectId
               WHERE m.LearnerId = @LearnerId
               ORDER BY s.Name ASC;",
            connection);
        command.Parameters.AddWithValue("@LearnerId", learnerId);
        command.Parameters.AddWithValue("@TenantId", tenantId.Value);

        var records = new List<LearnerAcademicRecordDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            records.Add(new LearnerAcademicRecordDto
            {
                SubjectName = reader.IsDBNull(0) ? string.Empty : reader.GetString(0),
                AssessmentOrExamName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                SubjectCode = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                TermOrPeriod = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                GradeOrMarkPercent = reader.IsDBNull(4) ? 0m : Convert.ToDecimal(reader.GetValue(4)),
                Grade = ResolveGrade(Convert.ToInt32(Math.Round(reader.IsDBNull(4) ? 0m : Convert.ToDecimal(reader.GetValue(4)), MidpointRounding.AwayFromZero)), 100),
                TeacherRemarks = reader.IsDBNull(5) ? string.Empty : reader.GetString(5)
            });
        }

        return records;
    }

    public async Task<SubjectDto> CreateSubjectAsync(SubjectUpsertRequestDto request, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            throw new InvalidOperationException("No tenant found in institution.Tenant.");
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            var nextId = await GetNextIdAsync(connection, transaction, "institution.Subject", cancellationToken);

            using var command = new SqlCommand(
                @"INSERT INTO institution.Subject (Id, TenantId, Name, Code, IsActive)
                  VALUES (@Id, @TenantId, @Name, @Code, @IsActive);",
                connection,
                transaction);
            command.Parameters.AddWithValue("@Id", nextId);
            command.Parameters.AddWithValue("@TenantId", tenantId.Value);
            command.Parameters.AddWithValue("@Name", request.Name.Trim());
            command.Parameters.AddWithValue("@Code", request.Code.Trim());
            command.Parameters.AddWithValue("@IsActive", request.IsActive);

            await command.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new SubjectDto
            {
                Id = nextId,
                Name = request.Name.Trim(),
                Code = request.Code.Trim(),
                IsActive = request.IsActive
            };
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<SubjectDto?> UpdateSubjectAsync(int subjectId, SubjectUpsertRequestDto request, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        using var command = new SqlCommand(
            @"UPDATE institution.Subject
              SET Name = @Name,
                  Code = @Code,
                  IsActive = @IsActive
              WHERE Id = @SubjectId
                AND TenantId = @TenantId;",
            connection);
        command.Parameters.AddWithValue("@SubjectId", subjectId);
        command.Parameters.AddWithValue("@TenantId", tenantId.Value);
        command.Parameters.AddWithValue("@Name", request.Name.Trim());
        command.Parameters.AddWithValue("@Code", request.Code.Trim());
        command.Parameters.AddWithValue("@IsActive", request.IsActive);

        var affected = await command.ExecuteNonQueryAsync(cancellationToken);
        if (affected == 0)
        {
            return null;
        }

        return new SubjectDto
        {
            Id = subjectId,
            Name = request.Name.Trim(),
            Code = request.Code.Trim(),
            IsActive = request.IsActive
        };
    }

    public async Task<LearnerDto?> GetLearnerByIdAsync(int learnerId, CancellationToken cancellationToken = default)
    {
                using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
                var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
                if (!tenantId.HasValue)
                {
                        return null;
                }

        var hasDateOfBirth = await HasColumnAsync(connection, "institution", "Learner", "DateOfBirth", cancellationToken);
        var hasParentGuardianContact = await HasColumnAsync(connection, "institution", "Learner", "ParentGuardianContact", cancellationToken);
        var hasParentUserId = await HasColumnAsync(connection, "institution", "Learner", "ParentUserId", cancellationToken);
        var hasAddressId = await HasColumnAsync(connection, "institution", "Learner", "AddressId", cancellationToken);
        var hasUserAddressId = await HasColumnAsync(connection, "dbo", "User", "AddressId", cancellationToken);
        var hasLearnerType = await HasColumnAsync(connection, "institution", "Learner", "LearnerType", cancellationToken);
        var hasLearnerParentGuardianTable = await HasTableAsync(connection, "institution", "LearnerParentGuardian", cancellationToken);
        var parentContactSelect = hasParentGuardianContact
            ? "ParentGuardianContact"
            : "CAST(NULL AS NVARCHAR(MAX)) AS ParentGuardianContact";
        var parentUserIdSelect = hasParentUserId
            ? "l.ParentUserId"
            : "CAST(NULL AS INT) AS ParentUserId";
        var parentJoin = hasParentUserId
            ? "LEFT JOIN [User] pu ON pu.UserId = l.ParentUserId"
            : string.Empty;
        var parentUserDetailsSelect = hasParentUserId
            ? "ISNULL(pu.Name, ''), ISNULL(pu.Email, ''), ISNULL(pu.CellPhoneNo, '')"
            : "CAST('' AS NVARCHAR(200)), CAST('' AS NVARCHAR(255)), CAST('' AS NVARCHAR(50))";
        var parentAddressSelect = hasParentUserId && hasUserAddressId
            ? "pu.AddressId, pa.AddressLine1, pa.AddressLine2, pa.City, pa.ProvinceState, pa.PostalCode, pa.Country"
            : "CAST(NULL AS INT), CAST(NULL AS NVARCHAR(200)), CAST(NULL AS NVARCHAR(200)), CAST(NULL AS NVARCHAR(100)), CAST(NULL AS NVARCHAR(100)), CAST(NULL AS NVARCHAR(20)), CAST(NULL AS NVARCHAR(100))";
        var parentAddressJoin = hasParentUserId && hasUserAddressId ? "LEFT JOIN institution.Addresses pa ON pa.AddressId = pu.AddressId" : string.Empty;
        var learnerAddressSelect = hasAddressId
            ? "l.AddressId, la.AddressLine1, la.AddressLine2, la.City, la.ProvinceState, la.PostalCode, la.Country"
            : "CAST(NULL AS INT), CAST(NULL AS NVARCHAR(200)), CAST(NULL AS NVARCHAR(200)), CAST(NULL AS NVARCHAR(100)), CAST(NULL AS NVARCHAR(100)), CAST(NULL AS NVARCHAR(20)), CAST(NULL AS NVARCHAR(100))";
        var learnerAddressJoin = hasAddressId ? "LEFT JOIN institution.Addresses la ON la.AddressId = l.AddressId" : string.Empty;
        var learnerTypeSelect = hasLearnerType
            ? "l.LearnerType"
            : "CAST('FullDay' AS NVARCHAR(20)) AS LearnerType";

        using var command = new SqlCommand(
            $@"SELECT l.Id,
                      l.FirstName,
                      l.Surname,
                      l.Grade,
                      {(hasDateOfBirth ? "CONVERT(NVARCHAR(10), l.DateOfBirth, 23)" : "CAST(NULL AS NVARCHAR(10))")},
                      {parentContactSelect},
                      {parentUserIdSelect},
                      {parentUserDetailsSelect},
                      {parentAddressSelect},
                      {learnerAddressSelect},
                      {learnerTypeSelect}
               FROM institution.Learner l
               {parentJoin}
               {parentAddressJoin}
               {learnerAddressJoin}
               WHERE l.Id = @LearnerId
                 AND l.TenantId = @TenantId
                 AND l.IsArchived = 0;",
            connection);
        command.Parameters.AddWithValue("@LearnerId", learnerId);
                command.Parameters.AddWithValue("@TenantId", tenantId.Value);

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var learnerIdValue = reader.GetInt32(0);
        var firstName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
        var surname = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
        var grade = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
        var dateOfBirth = reader.IsDBNull(4) ? string.Empty : reader.GetString(4);
        var parentGuardianContact = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
        var parentGuardian = DeserializeParentGuardian(parentGuardianContact);
        var parentUserName = reader.IsDBNull(7) ? string.Empty : reader.GetString(7);
        var parentUserEmail = reader.IsDBNull(8) ? string.Empty : reader.GetString(8);
        var parentUserPhone = reader.IsDBNull(9) ? string.Empty : reader.GetString(9);
        parentGuardian = MergeParentGuardianFromLinkedUser(parentGuardian, parentUserName, parentUserEmail, parentUserPhone);
        var linkedParentAddress = AddressPersistence.ReadAddress(reader, 10);
        if (AddressIsEmpty(parentGuardian.Address))
        {
            parentGuardian.Address = linkedParentAddress;
        }
        var learnerAddress = AddressPersistence.ReadAddress(reader, 17);
        var learnerType = reader.IsDBNull(24) ? "FullDay" : reader.GetString(24);

        reader.Close();

        if (hasLearnerParentGuardianTable)
        {
            var tableParentGuardian = await TryGetParentGuardianFromFallbackTableAsync(connection, learnerId, cancellationToken);
            if (tableParentGuardian is not null)
            {
                parentGuardian = MergeParentGuardianFromFallbackTable(parentGuardian, tableParentGuardian);
            }
        }

        return new LearnerDto
        {
            Id = learnerIdValue,
            FirstName = firstName,
            Surname = surname,
            Grade = grade,
            DateOfBirth = dateOfBirth,
            LearnerType = learnerType,
            Address = learnerAddress,
            ParentGuardian = parentGuardian
        };
    }

    public async Task<LearnerDto> CreateLearnerAsync(LearnerDto learner, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            throw new InvalidOperationException("No tenant found in institution.Tenant.");
        }

        var hasParentGuardianContact = await HasColumnAsync(connection, "institution", "Learner", "ParentGuardianContact", cancellationToken);
        var hasParentUserId = await HasColumnAsync(connection, "institution", "Learner", "ParentUserId", cancellationToken);
        var hasDateOfBirth = await HasColumnAsync(connection, "institution", "Learner", "DateOfBirth", cancellationToken);
        var hasLearnerType = await HasColumnAsync(connection, "institution", "Learner", "LearnerType", cancellationToken);
        var hasAddressId = await HasColumnAsync(connection, "institution", "Learner", "AddressId", cancellationToken);
        var hasUserAddressId = await HasColumnAsync(connection, "dbo", "User", "AddressId", cancellationToken);
        var hasLearnerParentGuardianTable = await HasTableAsync(connection, "institution", "LearnerParentGuardian", cancellationToken);
        if (!hasDateOfBirth && !string.IsNullOrWhiteSpace(learner.DateOfBirth))
        {
            throw new InvalidOperationException("Learner DateOfBirth column is missing. Run the learner date-of-birth migration.");
        }
        if (!hasLearnerType)
        {
            throw new InvalidOperationException("Learner LearnerType column is missing. Run the learner type migration.");
        }
        if (!hasAddressId && !AddressIsEmpty(learner.Address))
        {
            throw new InvalidOperationException("Learner AddressId column is missing. Run the shared addresses migration.");
        }
        if (!hasUserAddressId && !AddressIsEmpty(learner.ParentGuardian?.Address))
        {
            throw new InvalidOperationException("User AddressId column is missing. Run the shared addresses migration.");
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            var learnerType = NormalizeLearnerType(learner.LearnerType);
            var linkedParentUserId = await TryFindExistingParentUserIdAsync(connection, transaction, learner.ParentGuardian, cancellationToken);
            var learnerAddressId = await AddressPersistence.GetOrCreateAddressIdAsync(connection, transaction, learner.Address, cancellationToken);
            var parentAddressId = await AddressPersistence.GetOrCreateAddressIdAsync(connection, transaction, learner.ParentGuardian?.Address, cancellationToken);
            var nextId = await GetNextIdAsync(connection, transaction, "institution.Learner", cancellationToken);
            await UpdateLinkedParentAddressAsync(connection, transaction, linkedParentUserId, parentAddressId, hasUserAddressId, cancellationToken);
            using var command = new SqlCommand(
                BuildCreateLearnerInsertSql(hasParentGuardianContact, hasParentUserId, hasDateOfBirth, hasAddressId, hasLearnerType),
                connection,
                transaction);

            command.Parameters.AddWithValue("@Id", nextId);
            command.Parameters.AddWithValue("@TenantId", tenantId.Value);
            command.Parameters.AddWithValue("@FirstName", learner.FirstName.Trim());
            command.Parameters.AddWithValue("@Surname", learner.Surname.Trim());
            command.Parameters.AddWithValue("@Grade", learner.Grade.Trim());
            command.Parameters.AddWithValue("@LearnerType", learnerType);
            if (hasAddressId)
            {
                command.Parameters.Add("@AddressId", SqlDbType.Int).Value = (object?)learnerAddressId ?? DBNull.Value;
            }
            if (hasDateOfBirth)
            {
                command.Parameters.Add("@DateOfBirth", SqlDbType.Date).Value = ParseDateOfBirthOrDbNull(learner.DateOfBirth);
            }
            if (hasParentGuardianContact)
            {
                command.Parameters.AddWithValue("@ParentGuardianContact", SerializeParentGuardian(learner.ParentGuardian));
            }
            if (hasParentUserId)
            {
                command.Parameters.AddWithValue("@ParentUserId", (object?)linkedParentUserId ?? DBNull.Value);
            }

            await command.ExecuteNonQueryAsync(cancellationToken);

            if (hasLearnerParentGuardianTable)
            {
                await UpsertParentGuardianFallbackAsync(
                    connection,
                    transaction,
                    nextId,
                    NormalizeParentGuardian(learner.ParentGuardian),
                    parentAddressId,
                    cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            return new LearnerDto
            {
                Id = nextId,
                FirstName = learner.FirstName.Trim(),
                Surname = learner.Surname.Trim(),
                Grade = learner.Grade.Trim(),
                DateOfBirth = learner.DateOfBirth?.Trim() ?? string.Empty,
                LearnerType = learnerType,
                Address = learner.Address,
                ParentGuardian = NormalizeParentGuardian(learner.ParentGuardian)
            };
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<LearnerDto?> UpdateLearnerAsync(int learnerId, LearnerDto learner, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        var hasParentGuardianContact = await HasColumnAsync(connection, "institution", "Learner", "ParentGuardianContact", cancellationToken);
        var hasParentUserId = await HasColumnAsync(connection, "institution", "Learner", "ParentUserId", cancellationToken);
        var hasDateOfBirth = await HasColumnAsync(connection, "institution", "Learner", "DateOfBirth", cancellationToken);
        var hasLearnerType = await HasColumnAsync(connection, "institution", "Learner", "LearnerType", cancellationToken);
        var hasAddressId = await HasColumnAsync(connection, "institution", "Learner", "AddressId", cancellationToken);
        var hasUserAddressId = await HasColumnAsync(connection, "dbo", "User", "AddressId", cancellationToken);
        var hasLearnerParentGuardianTable = await HasTableAsync(connection, "institution", "LearnerParentGuardian", cancellationToken);
        if (!hasDateOfBirth && !string.IsNullOrWhiteSpace(learner.DateOfBirth))
        {
            throw new InvalidOperationException("Learner DateOfBirth column is missing. Run the learner date-of-birth migration.");
        }
        if (!hasLearnerType)
        {
            throw new InvalidOperationException("Learner LearnerType column is missing. Run the learner type migration.");
        }
        if (!hasAddressId && !AddressIsEmpty(learner.Address))
        {
            throw new InvalidOperationException("Learner AddressId column is missing. Run the shared addresses migration.");
        }
        if (!hasUserAddressId && !AddressIsEmpty(learner.ParentGuardian?.Address))
        {
            throw new InvalidOperationException("User AddressId column is missing. Run the shared addresses migration.");
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            var learnerType = NormalizeLearnerType(learner.LearnerType);
            var linkedParentUserId = await TryFindExistingParentUserIdAsync(connection, transaction, learner.ParentGuardian, cancellationToken);
            var learnerAddressId = await AddressPersistence.GetOrCreateAddressIdAsync(connection, transaction, learner.Address, cancellationToken);
            var parentAddressId = await AddressPersistence.GetOrCreateAddressIdAsync(connection, transaction, learner.ParentGuardian?.Address, cancellationToken);
            await UpdateLinkedParentAddressAsync(connection, transaction, linkedParentUserId, parentAddressId, hasUserAddressId, cancellationToken);

            using var command = new SqlCommand(
                BuildUpdateLearnerSql(hasParentGuardianContact, hasParentUserId, hasDateOfBirth, hasAddressId && !AddressIsEmpty(learner.Address), hasLearnerType),
                connection,
                transaction);

            command.Parameters.AddWithValue("@LearnerId", learnerId);
            command.Parameters.AddWithValue("@TenantId", tenantId.Value);
            command.Parameters.AddWithValue("@FirstName", learner.FirstName.Trim());
            command.Parameters.AddWithValue("@Surname", learner.Surname.Trim());
            command.Parameters.AddWithValue("@Grade", learner.Grade.Trim());
            command.Parameters.AddWithValue("@LearnerType", learnerType);
            if (hasDateOfBirth)
            {
                command.Parameters.Add("@DateOfBirth", SqlDbType.Date).Value = ParseDateOfBirthOrDbNull(learner.DateOfBirth);
            }
            if (hasAddressId && !AddressIsEmpty(learner.Address))
            {
                command.Parameters.Add("@AddressId", SqlDbType.Int).Value = (object?)learnerAddressId ?? DBNull.Value;
            }
            if (hasParentGuardianContact)
            {
                command.Parameters.AddWithValue("@ParentGuardianContact", SerializeParentGuardian(learner.ParentGuardian));
            }
            if (hasParentUserId)
            {
                command.Parameters.AddWithValue("@ParentUserId", (object?)linkedParentUserId ?? DBNull.Value);
            }

            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return null;
            }

            if (hasLearnerParentGuardianTable)
            {
                await UpsertParentGuardianFallbackAsync(
                    connection,
                    transaction,
                    learnerId,
                    NormalizeParentGuardian(learner.ParentGuardian),
                    parentAddressId,
                    cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return new LearnerDto
            {
                Id = learnerId,
                FirstName = learner.FirstName.Trim(),
                Surname = learner.Surname.Trim(),
                Grade = learner.Grade.Trim(),
                DateOfBirth = learner.DateOfBirth?.Trim() ?? string.Empty,
                LearnerType = learnerType,
                Address = learner.Address,
                ParentGuardian = NormalizeParentGuardian(learner.ParentGuardian)
            };
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static ParentGuardianDto NormalizeParentGuardian(ParentGuardianDto? parentGuardian)
    {
        var value = parentGuardian ?? new ParentGuardianDto();
        return new ParentGuardianDto
        {
            FirstName = value.FirstName?.Trim() ?? string.Empty,
            Surname = value.Surname?.Trim() ?? string.Empty,
            PhoneNumber = value.PhoneNumber?.Trim() ?? string.Empty,
            EmailAddress = value.EmailAddress?.Trim() ?? string.Empty,
            RelationshipToLearner = value.RelationshipToLearner?.Trim() ?? string.Empty,
            Address = new AddressDto
            {
                AddressId = value.Address?.AddressId,
                AddressLine1 = value.Address?.AddressLine1?.Trim() ?? string.Empty,
                AddressLine2 = value.Address?.AddressLine2?.Trim() ?? string.Empty,
                City = value.Address?.City?.Trim() ?? string.Empty,
                ProvinceState = value.Address?.ProvinceState?.Trim() ?? string.Empty,
                PostalCode = value.Address?.PostalCode?.Trim() ?? string.Empty,
                Country = value.Address?.Country?.Trim() ?? string.Empty
            }
        };
    }

    private static string SerializeParentGuardian(ParentGuardianDto? parentGuardian)
    {
        var normalized = NormalizeParentGuardian(parentGuardian);
        return JsonSerializer.Serialize(normalized);
    }

    private static ParentGuardianDto DeserializeParentGuardian(string rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return new ParentGuardianDto();
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<ParentGuardianDto>(rawValue);
            var normalized = NormalizeParentGuardian(parsed);
            if (string.IsNullOrWhiteSpace(normalized.FirstName)
                && string.IsNullOrWhiteSpace(normalized.Surname)
                && string.IsNullOrWhiteSpace(normalized.PhoneNumber)
                && string.IsNullOrWhiteSpace(normalized.EmailAddress))
            {
                return ParseLegacyParentGuardianContact(rawValue);
            }

            return normalized;
        }
        catch
        {
            return ParseLegacyParentGuardianContact(rawValue);
        }
    }

    private static ParentGuardianDto ParseLegacyParentGuardianContact(string rawValue)
    {
        var value = (rawValue ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            return new ParentGuardianDto();
        }

        var emailMatch = Regex.Match(value, @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", RegexOptions.IgnoreCase);
        var email = emailMatch.Success ? emailMatch.Value.Trim() : string.Empty;

        var phoneMatch = Regex.Match(value, @"(?:\+?2637\d{8}|07\d{8})");
        var phone = phoneMatch.Success ? phoneMatch.Value.Trim() : string.Empty;

        // Remove known labels and extracted values to isolate an optional person name fragment.
        var nameCandidate = value;
        nameCandidate = Regex.Replace(nameCandidate, @"(?i)parent\s*/?\s*guardian", " ");
        nameCandidate = Regex.Replace(nameCandidate, @"(?i)name|contact|phone|mobile|cell|email|relationship", " ");
        if (!string.IsNullOrWhiteSpace(email))
        {
            nameCandidate = nameCandidate.Replace(email, " ", StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(phone))
        {
            nameCandidate = nameCandidate.Replace(phone, " ", StringComparison.OrdinalIgnoreCase);
        }

        nameCandidate = Regex.Replace(nameCandidate, @"[,:;|()\[\]\-]+", " ");
        nameCandidate = Regex.Replace(nameCandidate, @"\s+", " ").Trim();

        var firstName = string.Empty;
        var surname = string.Empty;
        var nameParts = nameCandidate
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (nameParts.Length > 0)
        {
            firstName = nameParts[0];
            if (nameParts.Length > 1)
            {
                surname = string.Join(' ', nameParts.Skip(1));
            }
        }

        return NormalizeParentGuardian(new ParentGuardianDto
        {
            FirstName = firstName,
            Surname = surname,
            PhoneNumber = phone,
            EmailAddress = email,
            RelationshipToLearner = string.Empty
        });
    }

    private static ParentGuardianDto MergeParentGuardianFromLinkedUser(
        ParentGuardianDto baseParentGuardian,
        string linkedUserName,
        string linkedUserEmail,
        string linkedUserPhone)
    {
        var merged = NormalizeParentGuardian(baseParentGuardian);
        if (string.IsNullOrWhiteSpace(linkedUserName)
            && string.IsNullOrWhiteSpace(linkedUserEmail)
            && string.IsNullOrWhiteSpace(linkedUserPhone))
        {
            return merged;
        }

        if (string.IsNullOrWhiteSpace(merged.FirstName) || string.IsNullOrWhiteSpace(merged.Surname))
        {
            var nameParts = (linkedUserName ?? string.Empty)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (nameParts.Length > 0 && string.IsNullOrWhiteSpace(merged.FirstName))
            {
                merged.FirstName = nameParts[0];
            }

            if (nameParts.Length > 1 && string.IsNullOrWhiteSpace(merged.Surname))
            {
                merged.Surname = string.Join(' ', nameParts.Skip(1));
            }
        }

        if (string.IsNullOrWhiteSpace(merged.EmailAddress))
        {
            merged.EmailAddress = (linkedUserEmail ?? string.Empty).Trim();
        }

        if (string.IsNullOrWhiteSpace(merged.PhoneNumber))
        {
            merged.PhoneNumber = (linkedUserPhone ?? string.Empty).Trim();
        }

        return merged;
    }

    private static ParentGuardianDto MergeParentGuardianFromFallbackTable(
        ParentGuardianDto baseParentGuardian,
        ParentGuardianDto fallbackParentGuardian)
    {
        var merged = NormalizeParentGuardian(baseParentGuardian);
        var fallback = NormalizeParentGuardian(fallbackParentGuardian);

        if (!string.IsNullOrWhiteSpace(fallback.FirstName))
        {
            merged.FirstName = fallback.FirstName;
        }

        if (!string.IsNullOrWhiteSpace(fallback.Surname))
        {
            merged.Surname = fallback.Surname;
        }

        if (!string.IsNullOrWhiteSpace(fallback.PhoneNumber))
        {
            merged.PhoneNumber = fallback.PhoneNumber;
        }

        if (!string.IsNullOrWhiteSpace(fallback.EmailAddress))
        {
            merged.EmailAddress = fallback.EmailAddress;
        }

        if (!string.IsNullOrWhiteSpace(fallback.RelationshipToLearner))
        {
            merged.RelationshipToLearner = fallback.RelationshipToLearner;
        }

        if (!AddressIsEmpty(fallback.Address))
        {
            merged.Address = fallback.Address;
        }

        return merged;
    }

    private static async Task<ParentGuardianDto?> TryGetParentGuardianFromFallbackTableAsync(
        SqlConnection connection,
        int learnerId,
        CancellationToken cancellationToken)
    {
        var hasAddressId = await HasColumnAsync(connection, "institution", "LearnerParentGuardian", "AddressId", cancellationToken);
        using var command = new SqlCommand(
            $@"SELECT lpg.ParentFirstName, lpg.ParentSurname, lpg.ParentPhoneNumber, lpg.ParentEmailAddress, lpg.RelationshipToLearner,
                      {(hasAddressId ? "a.AddressId, a.AddressLine1, a.AddressLine2, a.City, a.ProvinceState, a.PostalCode, a.Country" : "CAST(NULL AS INT), CAST(NULL AS NVARCHAR(200)), CAST(NULL AS NVARCHAR(200)), CAST(NULL AS NVARCHAR(100)), CAST(NULL AS NVARCHAR(100)), CAST(NULL AS NVARCHAR(20)), CAST(NULL AS NVARCHAR(100))")}
              FROM institution.LearnerParentGuardian lpg
              {(hasAddressId ? "LEFT JOIN institution.Addresses a ON a.AddressId = lpg.AddressId" : string.Empty)}
              WHERE lpg.LearnerId = @LearnerId;",
            connection);
        command.Parameters.AddWithValue("@LearnerId", learnerId);

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var parentGuardian = NormalizeParentGuardian(new ParentGuardianDto
        {
            FirstName = reader.IsDBNull(0) ? string.Empty : reader.GetString(0),
            Surname = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
            PhoneNumber = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
            EmailAddress = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
            RelationshipToLearner = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
            Address = AddressPersistence.ReadAddress(reader, 5)
        });
        return parentGuardian;
    }

    private static async Task UpsertParentGuardianFallbackAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        int learnerId,
        ParentGuardianDto parentGuardian,
        int? addressId,
        CancellationToken cancellationToken)
    {
        var hasAddressId = await HasColumnAsync(connection, "institution", "LearnerParentGuardian", "AddressId", cancellationToken, transaction);
        if (!hasAddressId && addressId.HasValue)
        {
            throw new InvalidOperationException("LearnerParentGuardian AddressId column is missing. Run the shared addresses migration.");
        }
        var addressAssignment = hasAddressId && addressId.HasValue ? ", AddressId = @AddressId" : string.Empty;
        var addressColumn = hasAddressId ? ", AddressId" : string.Empty;
        var addressValue = hasAddressId ? ", @AddressId" : string.Empty;
        using var command = new SqlCommand(
            $@"IF EXISTS (SELECT 1 FROM institution.LearnerParentGuardian WHERE LearnerId = @LearnerId)
              BEGIN
                  UPDATE institution.LearnerParentGuardian
                  SET ParentFirstName = @ParentFirstName,
                      ParentSurname = @ParentSurname,
                      ParentPhoneNumber = @ParentPhoneNumber,
                      ParentEmailAddress = @ParentEmailAddress,
                      RelationshipToLearner = @RelationshipToLearner,
                      UpdatedAt = SYSUTCDATETIME(){addressAssignment}
                  WHERE LearnerId = @LearnerId;
              END
              ELSE
              BEGIN
                  INSERT INTO institution.LearnerParentGuardian
                      (LearnerId, ParentFirstName, ParentSurname, ParentPhoneNumber, ParentEmailAddress, RelationshipToLearner, UpdatedAt{addressColumn})
                  VALUES
                      (@LearnerId, @ParentFirstName, @ParentSurname, @ParentPhoneNumber, @ParentEmailAddress, @RelationshipToLearner, SYSUTCDATETIME(){addressValue});
              END",
            connection,
            transaction);

        command.Parameters.AddWithValue("@LearnerId", learnerId);
        command.Parameters.AddWithValue("@ParentFirstName", parentGuardian.FirstName);
        command.Parameters.AddWithValue("@ParentSurname", parentGuardian.Surname);
        command.Parameters.AddWithValue("@ParentPhoneNumber", parentGuardian.PhoneNumber);
        command.Parameters.AddWithValue("@ParentEmailAddress", parentGuardian.EmailAddress);
        command.Parameters.AddWithValue("@RelationshipToLearner", parentGuardian.RelationshipToLearner);
        if (hasAddressId)
        {
            command.Parameters.Add("@AddressId", SqlDbType.Int).Value = (object?)addressId ?? DBNull.Value;
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<bool> HasTableAsync(
        SqlConnection connection,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        using var command = new SqlCommand(
            @"SELECT COUNT(1)
              FROM INFORMATION_SCHEMA.TABLES
              WHERE TABLE_SCHEMA = @SchemaName
                AND TABLE_NAME = @TableName;",
            connection);

        command.Parameters.AddWithValue("@SchemaName", schemaName);
        command.Parameters.AddWithValue("@TableName", tableName);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(result ?? 0) > 0;
    }

    private static string BuildCreateLearnerInsertSql(bool hasParentGuardianContact, bool hasParentUserId, bool hasDateOfBirth, bool hasAddressId, bool hasLearnerType)
    {
        var columns = new List<string> { "Id", "TenantId", "FirstName", "Surname", "Grade" };
        var values = new List<string> { "@Id", "@TenantId", "@FirstName", "@Surname", "@Grade" };
        if (hasLearnerType)
        {
            columns.Add("LearnerType");
            values.Add("@LearnerType");
        }
        if (hasDateOfBirth)
        {
            columns.Add("DateOfBirth");
            values.Add("@DateOfBirth");
        }
        if (hasAddressId)
        {
            columns.Add("AddressId");
            values.Add("@AddressId");
        }
        if (hasParentGuardianContact)
        {
            columns.Add("ParentGuardianContact");
            values.Add("@ParentGuardianContact");
        }
        if (hasParentUserId)
        {
            columns.Add("ParentUserId");
            values.Add("@ParentUserId");
        }

        columns.Add("IsArchived");
        values.Add("0");
        return $@"INSERT INTO institution.Learner ({string.Join(", ", columns)})
                  VALUES ({string.Join(", ", values)});";
    }

    private static string BuildUpdateLearnerSql(bool hasParentGuardianContact, bool hasParentUserId, bool hasDateOfBirth, bool hasAddressId, bool hasLearnerType)
    {
        var assignments = new List<string>
        {
            "FirstName = @FirstName",
            "Surname = @Surname",
            "Grade = @Grade"
        };
        if (hasLearnerType)
        {
            assignments.Add("LearnerType = @LearnerType");
        }
        if (hasDateOfBirth)
        {
            assignments.Add("DateOfBirth = @DateOfBirth");
        }
        if (hasAddressId)
        {
            assignments.Add("AddressId = @AddressId");
        }
        if (hasParentGuardianContact)
        {
            assignments.Add("ParentGuardianContact = @ParentGuardianContact");
        }
        if (hasParentUserId)
        {
            assignments.Add("ParentUserId = @ParentUserId");
        }

        return $@"UPDATE institution.Learner
                  SET {string.Join(", ", assignments)}
                  WHERE Id = @LearnerId
                    AND TenantId = @TenantId
                    AND IsArchived = 0;";
    }

    private static string NormalizeLearnerType(string? learnerType)
    {
        if (string.Equals(learnerType, "FullDay", StringComparison.OrdinalIgnoreCase))
        {
            return "FullDay";
        }

        if (string.Equals(learnerType, "HalfDay", StringComparison.OrdinalIgnoreCase))
        {
            return "HalfDay";
        }

        throw new ArgumentException("LearnerType must be FullDay or HalfDay.", nameof(learnerType));
    }

    private static object ParseDateOfBirthOrDbNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? DBNull.Value
            : DateTime.ParseExact(value.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).Date;
    }

    private static bool AddressIsEmpty(AddressDto? address)
    {
        return address is null
            || (string.IsNullOrWhiteSpace(address.AddressLine1)
                && string.IsNullOrWhiteSpace(address.AddressLine2)
                && string.IsNullOrWhiteSpace(address.City)
                && string.IsNullOrWhiteSpace(address.ProvinceState)
                && string.IsNullOrWhiteSpace(address.PostalCode)
                && string.IsNullOrWhiteSpace(address.Country));
    }

    private static async Task UpdateLinkedParentAddressAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int? parentUserId,
        int? addressId,
        bool hasAddressId,
        CancellationToken cancellationToken)
    {
        if (!parentUserId.HasValue || !hasAddressId || !addressId.HasValue)
        {
            return;
        }

        using var command = new SqlCommand(
            "UPDATE [User] SET AddressId = @AddressId WHERE UserId = @UserId;",
            connection,
            transaction);
        command.Parameters.Add("@AddressId", SqlDbType.Int).Value = (object?)addressId ?? DBNull.Value;
        command.Parameters.AddWithValue("@UserId", parentUserId.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int?> TryFindExistingParentUserIdAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        ParentGuardianDto? parentGuardian,
        CancellationToken cancellationToken)
    {
        var parent = NormalizeParentGuardian(parentGuardian);
        if (string.IsNullOrWhiteSpace(parent.EmailAddress) && string.IsNullOrWhiteSpace(parent.PhoneNumber))
        {
            return null;
        }

        var normalizedPhone = NormalizePhoneForLookup(parent.PhoneNumber);
        var commandText = @"SELECT TOP 1 UserId
                            FROM [User]
                            WHERE (@Email <> '' AND LOWER(Email) = LOWER(@Email))
                               OR (@Phone <> '' AND REPLACE(REPLACE(REPLACE(REPLACE(CellPhoneNo, ' ', ''), '-', ''), '(', ''), ')', '') = @Phone)
                            ORDER BY UserId ASC;";

        using var command = new SqlCommand(commandText, connection, transaction);
        command.Parameters.AddWithValue("@Email", parent.EmailAddress);
        command.Parameters.AddWithValue("@Phone", normalizedPhone);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        if (result is null || result == DBNull.Value)
        {
            return null;
        }

        return Convert.ToInt32(result);
    }

    private static string NormalizePhoneForLookup(string phone)
    {
        var digits = new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.StartsWith("07", StringComparison.Ordinal) && digits.Length == 10)
        {
            return $"263{digits[1..]}";
        }

        return digits;
    }

    public async Task<bool> ArchiveLearnerAsync(int learnerId, CancellationToken cancellationToken = default)
    {
                using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
                var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
                if (!tenantId.HasValue)
                {
                        return false;
                }

        using var command = new SqlCommand(
            @"UPDATE institution.Learner
              SET IsArchived = 1
                            WHERE Id = @LearnerId
                                AND TenantId = @TenantId
                                AND IsArchived = 0;",
            connection);
        command.Parameters.AddWithValue("@LearnerId", learnerId);
                command.Parameters.AddWithValue("@TenantId", tenantId.Value);

        var affected = await command.ExecuteNonQueryAsync(cancellationToken);
        return affected > 0;
    }

    public async Task<IReadOnlyCollection<SubjectDto>> GetSubjectsForCurrentTenantAsync(CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<SubjectDto>();
        }

        using var command = new SqlCommand(
            @"SELECT Id, Name, Code, IsActive
              FROM institution.Subject
              WHERE TenantId = @TenantId
                AND IsActive = 1
              ORDER BY Name ASC;",
            connection);
        command.Parameters.AddWithValue("@TenantId", tenantId.Value);

        var subjects = new List<SubjectDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            subjects.Add(new SubjectDto
            {
                Id = reader.GetInt32(0),
                Name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                Code = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                IsActive = !reader.IsDBNull(3) && reader.GetBoolean(3)
            });
        }

        return subjects;
    }

    public async Task<IReadOnlyCollection<GradeDto>> GetGradesAsync(CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        using var command = new SqlCommand(
            @"SELECT Id, Name
              FROM institution.Grade
              WHERE IsActive = 1
              ORDER BY SortOrder ASC, Name ASC;",
            connection);

        var grades = new List<GradeDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            grades.Add(new GradeDto
            {
                Id = reader.GetInt32(0),
                Name = reader.IsDBNull(1) ? string.Empty : reader.GetString(1)
            });
        }

        return grades;
    }

    public async Task<SubjectScoreDto?> UpsertSubjectScoreAsync(int learnerId, SubjectScoreDto subjectScore, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return null;
        }

        var supportsTeacherComments = await HasColumnAsync(connection, "institution", "Mark", "TeacherComments", cancellationToken);
        var hasSubjectIdColumn = await HasColumnAsync(connection, "institution", "Mark", "SubjectId", cancellationToken);
        if (!hasSubjectIdColumn)
        {
            throw new InvalidOperationException("institution.Mark must contain SubjectId.");
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            using var learnerCheckCommand = new SqlCommand(
                @"SELECT COUNT(1)
                  FROM institution.Learner
                  WHERE Id = @LearnerId
                    AND TenantId = @TenantId
                    AND IsArchived = 0;",
                connection,
                transaction);
            learnerCheckCommand.Parameters.AddWithValue("@LearnerId", learnerId);
            learnerCheckCommand.Parameters.AddWithValue("@TenantId", tenantId.Value);

            var learnerExists = Convert.ToInt32(await learnerCheckCommand.ExecuteScalarAsync(cancellationToken)) > 0;
            if (!learnerExists)
            {
                await transaction.RollbackAsync(cancellationToken);
                return null;
            }

            var subject = await GetSubjectForTenantAsync(connection, transaction, tenantId.Value, subjectScore.SubjectId, cancellationToken);
            if (subject is null || !subject.IsActive)
            {
                await transaction.RollbackAsync(cancellationToken);
                return null;
            }

            using var updateCommand = new SqlCommand(
                BuildMarkUpdateCommandText(supportsTeacherComments),
                connection,
                transaction);
            AddMarkCommandParameters(updateCommand, learnerId, tenantId.Value, subject.Id, subjectScore, supportsTeacherComments);

            var affected = await updateCommand.ExecuteNonQueryAsync(cancellationToken);
            if (affected == 0)
            {
                var nextId = await GetNextIdAsync(connection, transaction, "institution.Mark", cancellationToken);
                using var insertCommand = new SqlCommand(
                    BuildMarkInsertCommandText(supportsTeacherComments),
                    connection,
                    transaction);
                insertCommand.Parameters.AddWithValue("@Id", nextId);
                AddMarkCommandParameters(insertCommand, learnerId, tenantId.Value, subject.Id, subjectScore, supportsTeacherComments);

                await insertCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        var possibleMark = subjectScore.PossibleMark > 0 ? subjectScore.PossibleMark : DefaultPossibleMark;
        return new SubjectScoreDto
        {
            SubjectId = subjectScore.SubjectId,
            Subject = await GetSubjectDisplayNameAsync(connection, tenantId.Value, subjectScore.SubjectId, cancellationToken),
            PossibleMark = possibleMark,
            PupilMark = subjectScore.PupilMark,
            Grade = ResolveGrade(subjectScore.PupilMark, possibleMark),
            TeacherComments = subjectScore.TeacherComments?.Trim() ?? string.Empty
        };
    }

    public async Task<IReadOnlyCollection<SubjectScoreDto>> GetSubjectScoresAsync(int learnerId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<SubjectScoreDto>();
        }

        var supportsTeacherComments = await HasColumnAsync(connection, "institution", "Mark", "TeacherComments", cancellationToken);
        var hasSubjectIdColumn = await HasColumnAsync(connection, "institution", "Mark", "SubjectId", cancellationToken);
        if (!hasSubjectIdColumn)
        {
            throw new InvalidOperationException("institution.Mark must contain SubjectId.");
        }

        using var command = new SqlCommand(
            BuildMarkSelectCommandText(supportsTeacherComments),
            connection);
        command.Parameters.AddWithValue("@LearnerId", learnerId);
        command.Parameters.AddWithValue("@TenantId", tenantId.Value);

        var results = new List<SubjectScoreDto>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var scoreValue = reader.IsDBNull(2) ? 0m : Convert.ToDecimal(reader.GetValue(2));
            var pupilMark = Convert.ToInt32(Math.Round(scoreValue, MidpointRounding.AwayFromZero));
            var grade = ResolveGrade(pupilMark, DefaultPossibleMark);

            results.Add(new SubjectScoreDto
            {
                SubjectId = reader.IsDBNull(0) ? 0 : reader.GetInt32(0),
                Subject = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                PossibleMark = DefaultPossibleMark,
                PupilMark = pupilMark,
                Grade = grade,
                TeacherComments = supportsTeacherComments && !reader.IsDBNull(3) ? reader.GetString(3) : string.Empty
            });
        }

        return results;
    }

    public async Task<IReadOnlyCollection<TermAssessmentReportItemDto>> GetLearnerTermAssessmentMarksAsync(int learnerId, string selectedTerm, int? year = null, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<TermAssessmentReportItemDto>();
        }

        var hasWorkTermColumn = await HasColumnAsync(connection, "institution", "Work", "Term", cancellationToken);
        if (!hasWorkTermColumn)
        {
            return Array.Empty<TermAssessmentReportItemDto>();
        }

        var hasWorkTypesTable = await HasTableAsync(connection, "institution", "WorkTypes", cancellationToken);
        var hasWorkTypeIdColumn = await HasColumnAsync(connection, "institution", "Work", "WorkTypeId", cancellationToken);
        var hasLegacyWorkTypeColumn = await HasColumnAsync(connection, "institution", "Work", "WorkType", cancellationToken);

        var workTypeJoin = hasWorkTypesTable && hasWorkTypeIdColumn
            ? "LEFT JOIN institution.WorkTypes AS wt ON wt.Id = w.WorkTypeId"
            : string.Empty;

        var workTypeSelect = hasLegacyWorkTypeColumn
            ? "ISNULL(COALESCE(wt.Name, w.WorkType), '')"
            : "ISNULL(wt.Name, '')";

        var workTypeFilter = hasLegacyWorkTypeColumn
            ? "(ISNULL(wt.Name, w.WorkType) = 'Assessment / Test' OR w.WorkType = 'Assessment / Test')"
            : "ISNULL(wt.Name, '') = 'Assessment / Test'";

        var yearFilter = year.HasValue
            ? "AND YEAR(TRY_CONVERT(date, w.DueDate)) = @Year"
            : string.Empty;

        var results = new List<TermAssessmentReportItemDto>();
        using var command = new SqlCommand(
                        $@"SELECT ISNULL(w.Title, ''),
                                         {workTypeSelect},
                     ISNULL(wlm.MarkObtained, 0),
                     ISNULL(w.TotalMark, ISNULL(w.MaxScore, 0))
              FROM institution.WorkLearnerMark AS wlm
              INNER JOIN institution.Work AS w ON w.Id = wlm.WorkId
                            {workTypeJoin}
              WHERE wlm.LearnerId = @LearnerId
                AND w.SchoolId = @SchoolId
                AND w.IsArchived = 0
                AND w.Term = @SelectedTerm
                                {yearFilter}
                                AND {workTypeFilter}
              ORDER BY w.DueDate ASC, w.Id DESC;",
            connection);
        command.Parameters.AddWithValue("@LearnerId", learnerId);
        command.Parameters.AddWithValue("@SchoolId", tenantId.Value);
        command.Parameters.AddWithValue("@SelectedTerm", selectedTerm.Trim());
                if (year.HasValue)
                {
                        command.Parameters.AddWithValue("@Year", year.Value);
                }

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new TermAssessmentReportItemDto
            {
                Title = reader.IsDBNull(0) ? string.Empty : reader.GetString(0),
                WorkType = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                Mark = reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                TotalMark = reader.IsDBNull(3) ? 0 : reader.GetInt32(3)
            });
        }

        return results;
    }

    public async Task<IReadOnlyCollection<LearnerReportPreviewDto>> GetLearnerReportPreviewsAsync(int learnerId, CancellationToken cancellationToken = default)
    {
        using var connection = await _sqlConnectionService.GetSqlConnectionAsync(cancellationToken);
        var tenantId = await ResolveTenantIdAsync(connection, cancellationToken);
        if (!tenantId.HasValue)
        {
            return Array.Empty<LearnerReportPreviewDto>();
        }

        var hasWorkTermColumn = await HasColumnAsync(connection, "institution", "Work", "Term", cancellationToken);
        if (!hasWorkTermColumn)
        {
            return Array.Empty<LearnerReportPreviewDto>();
        }

        var hasWorkTypesTable = await HasTableAsync(connection, "institution", "WorkTypes", cancellationToken);
        var hasWorkTypeIdColumn = await HasColumnAsync(connection, "institution", "Work", "WorkTypeId", cancellationToken);
        var hasLegacyWorkTypeColumn = await HasColumnAsync(connection, "institution", "Work", "WorkType", cancellationToken);

        var workTypeJoin = hasWorkTypesTable && hasWorkTypeIdColumn
            ? "LEFT JOIN institution.WorkTypes AS wt ON wt.Id = w.WorkTypeId"
            : string.Empty;

        var workTypeFilter = hasLegacyWorkTypeColumn
            ? "(ISNULL(wt.Name, w.WorkType) = 'Assessment / Test' OR w.WorkType = 'Assessment / Test')"
            : "ISNULL(wt.Name, '') = 'Assessment / Test'";

        var previews = new List<LearnerReportPreviewDto>();
                using var command = new SqlCommand(
                        $@"SELECT DISTINCT
                                         w.Term,
                                         COALESCE(YEAR(TRY_CONVERT(date, w.DueDate)), YEAR(GETDATE())) AS ReportYear
                            FROM institution.WorkLearnerMark AS wlm
                            INNER JOIN institution.Work AS w ON w.Id = wlm.WorkId
                            {workTypeJoin}
                            WHERE wlm.LearnerId = @LearnerId
                                AND w.SchoolId = @SchoolId
                                AND w.IsArchived = 0
                                AND ISNULL(LTRIM(RTRIM(w.Term)), '') <> ''
                                AND {workTypeFilter}
                            ORDER BY ReportYear DESC, w.Term ASC;",
                        connection);
        command.Parameters.AddWithValue("@LearnerId", learnerId);
        command.Parameters.AddWithValue("@SchoolId", tenantId.Value);

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            previews.Add(new LearnerReportPreviewDto
            {
                Term = reader.IsDBNull(0) ? string.Empty : reader.GetString(0),
                Year = reader.IsDBNull(1) ? DateTime.UtcNow.Year : reader.GetInt32(1)
            });
        }

        return previews;
    }

    private static void AddMarkCommandParameters(
        SqlCommand command,
        int learnerId,
        int tenantId,
        int subjectId,
        SubjectScoreDto subjectScore,
        bool supportsTeacherComments)
    {
        command.Parameters.AddWithValue("@TenantId", tenantId);
        command.Parameters.AddWithValue("@LearnerId", learnerId);
        command.Parameters.AddWithValue("@SubjectId", subjectId);
        command.Parameters.AddWithValue("@Score", Convert.ToDecimal(subjectScore.PupilMark));

        if (supportsTeacherComments)
        {
            command.Parameters.AddWithValue("@TeacherComments", string.IsNullOrWhiteSpace(subjectScore.TeacherComments)
                ? DBNull.Value
                : subjectScore.TeacherComments.Trim());
        }
    }

    private static string BuildMarkUpdateCommandText(bool supportsTeacherComments)
    {
        var setClauses = new List<string> { "Score = @Score" };
        if (supportsTeacherComments)
        {
            setClauses.Add("TeacherComments = @TeacherComments");
        }

        setClauses.Add("SubjectId = @SubjectId");

        return $@"UPDATE institution.Mark
                  SET {string.Join(",\n                      ", setClauses)}
                  WHERE LearnerId = @LearnerId
                    AND TenantId = @TenantId
                    AND SubjectId = @SubjectId;";
    }

    private static string BuildMarkInsertCommandText(bool supportsTeacherComments)
    {
        var columns = new List<string> { "Id", "TenantId", "LearnerId", "SubjectId" };
        var values = new List<string> { "@Id", "@TenantId", "@LearnerId", "@SubjectId" };

        columns.Add("Score");
        values.Add("@Score");

        if (supportsTeacherComments)
        {
            columns.Add("TeacherComments");
            values.Add("@TeacherComments");
        }

        return $@"INSERT INTO institution.Mark ({string.Join(", ", columns)})
                  VALUES ({string.Join(", ", values)});";
    }

    private static string BuildMarkSelectCommandText(bool supportsTeacherComments)
    {
        var teacherCommentsSelect = supportsTeacherComments
            ? "m.TeacherComments"
            : "CAST(NULL AS NVARCHAR(MAX)) AS TeacherComments";

        return $@"SELECT
                    m.SubjectId AS SubjectId,
                    s.Name AS Subject,
                    m.Score,
                    {teacherCommentsSelect}
                FROM institution.Mark AS m
                INNER JOIN institution.Subject AS s
                    ON s.Id = m.SubjectId
                   AND s.TenantId = m.TenantId
                WHERE m.LearnerId = @LearnerId
                  AND m.TenantId = @TenantId
                ORDER BY s.Name ASC;";
    }

    private async Task<SubjectRecord?> GetSubjectForTenantAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int tenantId,
        int subjectId,
        CancellationToken cancellationToken)
    {
        using var command = new SqlCommand(
            @"SELECT Id, Name, Code, IsActive
              FROM institution.Subject
              WHERE Id = @SubjectId
                AND TenantId = @TenantId;",
            connection,
            transaction);
        command.Parameters.AddWithValue("@SubjectId", subjectId);
        command.Parameters.AddWithValue("@TenantId", tenantId);

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new SubjectRecord(
            reader.GetInt32(0),
            reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
            reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
            !reader.IsDBNull(3) && reader.GetBoolean(3));
    }

    private async Task<string> GetSubjectDisplayNameAsync(SqlConnection connection, int tenantId, int subjectId, CancellationToken cancellationToken)
    {
        using var command = new SqlCommand(
            @"SELECT TOP (1) Name
              FROM institution.Subject
              WHERE Id = @SubjectId
                AND TenantId = @TenantId;",
            connection);
        command.Parameters.AddWithValue("@SubjectId", subjectId);
        command.Parameters.AddWithValue("@TenantId", tenantId);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null || value == DBNull.Value ? string.Empty : Convert.ToString(value) ?? string.Empty;
    }

    private static async Task<string> ResolveClassNameAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        int schoolId,
        int classId,
        CancellationToken cancellationToken)
    {
        using var command = new SqlCommand(
            @"SELECT TOP (1) Name
              FROM institution.Class
              WHERE Id = @ClassId
                AND SchoolId = @SchoolId;",
            connection,
            transaction);
        command.Parameters.AddWithValue("@ClassId", classId);
        command.Parameters.AddWithValue("@SchoolId", schoolId);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null || value == DBNull.Value ? string.Empty : Convert.ToString(value) ?? string.Empty;
    }

    private static async Task<string> ResolveSubjectNameAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        int schoolId,
        int subjectId,
        CancellationToken cancellationToken)
    {
        using var command = new SqlCommand(
            @"SELECT TOP (1) Name
              FROM institution.Subject
              WHERE Id = @SubjectId
                AND TenantId = @SchoolId
                AND IsActive = 1;",
            connection,
            transaction);
        command.Parameters.AddWithValue("@SubjectId", subjectId);
        command.Parameters.AddWithValue("@SchoolId", schoolId);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null || value == DBNull.Value ? string.Empty : Convert.ToString(value) ?? string.Empty;
    }

    private static async Task<string> ResolveWorkTypeNameAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        int workTypeId,
        CancellationToken cancellationToken)
    {
        using var command = new SqlCommand(
            @"SELECT TOP (1) Name
              FROM institution.WorkTypes
              WHERE Id = @WorkTypeId;",
            connection,
            transaction);
        command.Parameters.AddWithValue("@WorkTypeId", workTypeId);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null || value == DBNull.Value ? string.Empty : Convert.ToString(value) ?? string.Empty;
    }

    private static async Task<string> ResolveClassAssignedSubjectNameAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        int classId,
        int schoolId,
        int subjectId,
        CancellationToken cancellationToken)
    {
        using var command = new SqlCommand(
            @"SELECT TOP (1) s.Name
              FROM institution.ClassSubject AS cs
              INNER JOIN institution.Subject AS s ON s.Id = cs.SubjectId
              WHERE cs.ClassId = @ClassId
                AND cs.SubjectId = @SubjectId
                AND s.TenantId = @SchoolId
                AND s.IsActive = 1;",
            connection,
            transaction);
        command.Parameters.AddWithValue("@ClassId", classId);
        command.Parameters.AddWithValue("@SubjectId", subjectId);
        command.Parameters.AddWithValue("@SchoolId", schoolId);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null || value == DBNull.Value ? string.Empty : Convert.ToString(value) ?? string.Empty;
    }

    private static async Task<bool> HasColumnAsync(
        SqlConnection connection,
        string schemaName,
        string tableName,
        string columnName,
        CancellationToken cancellationToken,
        SqlTransaction? transaction = null)
    {
        using var command = new SqlCommand(
            @"SELECT CASE WHEN EXISTS (
                    SELECT 1
                    FROM sys.columns c
                    INNER JOIN sys.tables t ON t.object_id = c.object_id
                    INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
                    WHERE s.name = @SchemaName
                      AND t.name = @TableName
                      AND c.name = @ColumnName)
                THEN 1 ELSE 0 END;",
            connection);

        if (transaction is not null)
        {
            command.Transaction = transaction;
        }

        command.Parameters.AddWithValue("@SchemaName", schemaName);
        command.Parameters.AddWithValue("@TableName", tableName);
        command.Parameters.AddWithValue("@ColumnName", columnName);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is int intValue ? intValue == 1 : Convert.ToInt32(value) == 1;
    }

    private static async Task<bool> HasTableAsync(
        SqlConnection connection,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken,
        SqlTransaction? transaction = null)
    {
        using var command = new SqlCommand(
            @"SELECT CASE WHEN EXISTS (
                    SELECT 1
                    FROM sys.tables t
                    INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
                    WHERE s.name = @SchemaName
                      AND t.name = @TableName)
                THEN 1 ELSE 0 END;",
            connection);

        if (transaction is not null)
        {
            command.Transaction = transaction;
        }

        command.Parameters.AddWithValue("@SchemaName", schemaName);
        command.Parameters.AddWithValue("@TableName", tableName);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is int intValue ? intValue == 1 : Convert.ToInt32(value) == 1;
    }

    private static string ResolveGrade(int pupilMark, int possibleMark)
    {
        if (possibleMark <= 0)
        {
            return string.Empty;
        }

        var percentage = (decimal)pupilMark / possibleMark * 100m;
        if (percentage >= 80m) return "A";
        if (percentage >= 70m) return "B";
        if (percentage >= 60m) return "C";
        if (percentage >= 50m) return "D";
        return "F";
    }

    private static async Task<int> GetNextIdAsync(SqlConnection connection, SqlTransaction transaction, string tableName, CancellationToken cancellationToken)
    {
        using var command = new SqlCommand($"SELECT ISNULL(MAX(Id), 0) + 1 FROM {tableName} WITH (UPDLOCK, HOLDLOCK);", connection, transaction);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(value);
    }

    private static async Task<int?> GetDefaultTenantIdAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        using var command = new SqlCommand("SELECT TOP (1) Id FROM institution.Tenant ORDER BY Id ASC;", connection);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        if (value is null || value == DBNull.Value)
        {
            return null;
        }

        return Convert.ToInt32(value);
    }

    private async Task<int?> ResolveTenantIdAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        var request = _httpContextAccessor.HttpContext?.Request;
        if (request is not null)
        {
            if (request.Headers.TryGetValue("X-Tenant-Id", out var headerValues)
                && int.TryParse(headerValues.FirstOrDefault(), out var headerTenantId))
            {
                return headerTenantId;
            }

            if (request.Query.TryGetValue("tenantId", out var queryValues)
                && int.TryParse(queryValues.FirstOrDefault(), out var queryTenantId))
            {
                return queryTenantId;
            }
        }

        return await GetDefaultTenantIdAsync(connection, cancellationToken);
    }

    private sealed record SubjectRecord(int Id, string Name, string Code, bool IsActive);
}