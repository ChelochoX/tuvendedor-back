/*
  Perfil de usuario: PASO 2, APLICAR.
  Agranda solo las columnas de texto que hoy son más cortas de lo necesario.
  No crea ni borra columnas y no toca ningún dato. Si todo alcanza, no hace nada.
  Se puede correr más de una vez. Hacer una copia de seguridad antes.
  Vuelta atrás: 03_volver_atras.sql
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @Necesario TABLE (Tabla SYSNAME, Columna SYSNAME, Largo INT);
    INSERT INTO @Necesario (Tabla, Columna, Largo) VALUES
    (N'Usuarios',   N'NombreUsuario', 100),
    (N'Usuarios',   N'FotoPerfil',    500),
    (N'Usuarios',   N'Telefono',       20),
    (N'Usuarios',   N'Ciudad',        100),
    (N'Usuarios',   N'Direccion',     200),
    (N'Vendedores', N'NombreNegocio', 150),
    (N'Vendedores', N'Ruc',            20),
    (N'Vendedores', N'Rubro',         100);

    IF EXISTS (
        SELECT 1
        FROM @Necesario n
        LEFT JOIN sys.columns c
            ON c.object_id = OBJECT_ID(N'dbo.' + n.Tabla) AND c.name = n.Columna
        LEFT JOIN sys.types t ON t.user_type_id = c.user_type_id
        WHERE c.column_id IS NULL OR t.name NOT IN (N'varchar', N'nvarchar')
    )
        THROW 50001, N'Falta una columna o tiene otro tipo. Correr 01_verificar.sql y avisar.', 1;

    DECLARE @Cambios TABLE (
        Id INT IDENTITY PRIMARY KEY,
        Tabla SYSNAME, Columna SYSNAME, Tipo SYSNAME,
        LargoAnterior INT, LargoNuevo INT, Collation SYSNAME, EsNull BIT);

    INSERT INTO @Cambios (Tabla, Columna, Tipo, LargoAnterior, LargoNuevo, Collation, EsNull)
    SELECT n.Tabla, n.Columna, t.name, x.Largo, n.Largo, c.collation_name, c.is_nullable
    FROM @Necesario n
    INNER JOIN sys.columns c
        ON c.object_id = OBJECT_ID(N'dbo.' + n.Tabla) AND c.name = n.Columna
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    CROSS APPLY (SELECT c.max_length / CASE WHEN t.name = N'nvarchar' THEN 2 ELSE 1 END AS Largo) x
    WHERE c.max_length <> -1 AND x.Largo < n.Largo;

    IF NOT EXISTS (SELECT 1 FROM @Cambios)
        PRINT 'No hace falta ningún cambio: la base ya está lista.';
    ELSE
    BEGIN
        -- Acá quedan anotados los largos de antes, para poder volver atrás.
        IF OBJECT_ID(N'dbo.PerfilUsuario_LargosAnteriores') IS NULL
            EXEC (N'CREATE TABLE dbo.PerfilUsuario_LargosAnteriores (
                Tabla SYSNAME NOT NULL, Columna SYSNAME NOT NULL, Tipo SYSNAME NOT NULL,
                Largo INT NOT NULL, Collation SYSNAME NOT NULL, EsNull BIT NOT NULL,
                Fecha DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
                PRIMARY KEY (Tabla, Columna));');

        DECLARE @Id INT = 1, @Fin INT, @Sql NVARCHAR(MAX), @Aviso NVARCHAR(400),
                @Tabla SYSNAME, @Columna SYSNAME, @Tipo SYSNAME, @Antes INT, @Nuevo INT, @Coll SYSNAME, @EsNull BIT;
        SELECT @Fin = MAX(Id) FROM @Cambios;

        WHILE @Id <= @Fin
        BEGIN
            SELECT @Tabla = Tabla, @Columna = Columna, @Tipo = Tipo, @Antes = LargoAnterior,
                   @Nuevo = LargoNuevo, @Coll = Collation, @EsNull = EsNull
            FROM @Cambios WHERE Id = @Id;

            EXEC sp_executesql N'
                IF NOT EXISTS (SELECT 1 FROM dbo.PerfilUsuario_LargosAnteriores WHERE Tabla = @T AND Columna = @C)
                    INSERT INTO dbo.PerfilUsuario_LargosAnteriores (Tabla, Columna, Tipo, Largo, Collation, EsNull)
                    VALUES (@T, @C, @Tipo, @L, @Coll, @N);',
                N'@T SYSNAME, @C SYSNAME, @Tipo SYSNAME, @L INT, @Coll SYSNAME, @N BIT',
                @Tabla, @Columna, @Tipo, @Antes, @Coll, @EsNull;

            SET @Sql = CONCAT(N'ALTER TABLE dbo.', QUOTENAME(@Tabla), N' ALTER COLUMN ', QUOTENAME(@Columna),
                N' ', @Tipo, N'(', @Nuevo, N') COLLATE ', @Coll, IIF(@EsNull = 1, N' NULL', N' NOT NULL'), N';');
            EXEC sp_executesql @Sql;

            SET @Aviso = CONCAT(@Tabla, N'.', @Columna, N': de ', @Antes, N' a ', @Nuevo);
            PRINT @Aviso;
            SET @Id += 1;
        END;
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
