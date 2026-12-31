IF COL_LENGTH(N'institution.Class', N'AcademicYear') IS NULL
BEGIN
    ALTER TABLE institution.Class
        ADD AcademicYear int NULL;

    UPDATE institution.Class
    SET AcademicYear = DATEPART(year, SYSUTCDATETIME())
    WHERE AcademicYear IS NULL;

    ALTER TABLE institution.Class
        ALTER COLUMN AcademicYear int NOT NULL;

    ALTER TABLE institution.Class
        ADD CONSTRAINT DF_Class_AcademicYear
            DEFAULT (DATEPART(year, SYSUTCDATETIME())) FOR AcademicYear;
END;
GO
