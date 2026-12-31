IF COL_LENGTH(N'institution.Class', N'AcademicYear') IS NULL
BEGIN
    ALTER TABLE institution.Class
        ADD AcademicYear int NULL;
END;
GO

UPDATE institution.Class
SET AcademicYear = DATEPART(year, SYSUTCDATETIME())
WHERE AcademicYear IS NULL;
GO

IF EXISTS
(
    SELECT 1
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'institution.Class')
      AND name = N'AcademicYear'
      AND is_nullable = 1
)
BEGIN
    ALTER TABLE institution.Class
        ALTER COLUMN AcademicYear int NOT NULL;
END;
GO

DECLARE @AcademicYearDefaultConstraint sysname;

SELECT @AcademicYearDefaultConstraint = dc.name
FROM sys.default_constraints AS dc
INNER JOIN sys.columns AS c
    ON c.object_id = dc.parent_object_id
   AND c.column_id = dc.parent_column_id
WHERE dc.parent_object_id = OBJECT_ID(N'institution.Class')
  AND c.name = N'AcademicYear';

IF @AcademicYearDefaultConstraint IS NOT NULL
BEGIN
    DECLARE @DropDefaultConstraintSql nvarchar(500) =
        N'ALTER TABLE institution.Class DROP CONSTRAINT '
        + QUOTENAME(@AcademicYearDefaultConstraint)
        + N';';
    EXEC sys.sp_executesql @DropDefaultConstraintSql;
END;
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'institution.Class')
      AND name = N'CK_Class_AcademicYear'
)
BEGIN
    ALTER TABLE institution.Class WITH CHECK
        ADD CONSTRAINT CK_Class_AcademicYear
            CHECK (AcademicYear BETWEEN 1900 AND 9999);
END;
GO
