/*
  Perfil de usuario: VOLVER ATRÁS.
  Deja las columnas con el largo que tenían antes del paso 2.
  Si ya se guardó algún texto que no entraría, se frena sin cambiar nada.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.PerfilUsuario_LargosAnteriores') IS NULL
BEGIN
    PRINT 'No hay nada que deshacer.';
    RETURN;
END;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @Tabla SYSNAME, @Columna SYSNAME, @Tipo SYSNAME, @Largo INT, @Coll SYSNAME, @EsNull BIT,
            @Sql NVARCHAR(MAX), @Largos INT, @Aviso NVARCHAR(400);

    DECLARE pendientes CURSOR LOCAL STATIC FOR
        SELECT Tabla, Columna, Tipo, Largo, Collation, EsNull FROM dbo.PerfilUsuario_LargosAnteriores;
    OPEN pendientes;
    FETCH NEXT FROM pendientes INTO @Tabla, @Columna, @Tipo, @Largo, @Coll, @EsNull;

    WHILE @@FETCH_STATUS = 0
    BEGIN
        -- DATALENGTH cuenta también los espacios del final.
        SET @Sql = CONCAT(N'SELECT @N = COUNT(*) FROM dbo.', QUOTENAME(@Tabla), N' WITH (TABLOCKX) WHERE DATALENGTH(',
            QUOTENAME(@Columna), N') > ', @Largo * IIF(@Tipo = N'nvarchar', 2, 1), N';');
        EXEC sp_executesql @Sql, N'@N INT OUTPUT', @N = @Largos OUTPUT;

        IF @Largos > 0
        BEGIN
            SET @Aviso = CONCAT(@Tabla, N'.', @Columna, N' tiene ', @Largos, N' dato(s) que no entran en ', @Largo, N' caracteres. No se cambió nada.');
            THROW 50002, @Aviso, 1;
        END;

        SET @Sql = CONCAT(N'ALTER TABLE dbo.', QUOTENAME(@Tabla), N' ALTER COLUMN ', QUOTENAME(@Columna),
            N' ', @Tipo, N'(', @Largo, N') COLLATE ', @Coll, IIF(@EsNull = 1, N' NULL', N' NOT NULL'), N';');
        EXEC sp_executesql @Sql;

        SET @Aviso = CONCAT(@Tabla, N'.', @Columna, N': vuelve a ', @Largo);
        PRINT @Aviso;
        FETCH NEXT FROM pendientes INTO @Tabla, @Columna, @Tipo, @Largo, @Coll, @EsNull;
    END;

    DROP TABLE dbo.PerfilUsuario_LargosAnteriores;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
