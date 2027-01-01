/*
  Perfil de usuario: PASO 1, VERIFICAR.
  Solo lee, no cambia nada. Muestra cómo está cada columna que usa la pantalla
  y qué haría el paso 2.
*/
SET NOCOUNT ON;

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

SELECT
    n.Tabla,
    n.Columna,
    t.name AS Tipo,
    CASE WHEN c.max_length = -1 THEN 'MAX'
         ELSE CAST(CASE WHEN t.name IN (N'nvarchar', N'nchar') THEN c.max_length / 2 ELSE c.max_length END AS VARCHAR(10))
    END AS LargoActual,
    n.Largo AS LargoNecesario,
    CASE
        WHEN c.column_id IS NULL THEN 'FALTA: avisar antes de seguir'
        WHEN t.name NOT IN (N'varchar', N'nvarchar') THEN 'TIPO DISTINTO: avisar antes de seguir'
        WHEN c.max_length = -1 THEN 'OK'
        WHEN c.max_length / CASE WHEN t.name = N'nvarchar' THEN 2 ELSE 1 END >= n.Largo THEN 'OK'
        ELSE 'Se agranda en el paso 2'
    END AS Resultado
FROM @Necesario n
LEFT JOIN sys.columns c
    ON c.object_id = OBJECT_ID(N'dbo.' + n.Tabla) AND c.name = n.Columna
LEFT JOIN sys.types t
    ON t.user_type_id = c.user_type_id
ORDER BY n.Tabla, n.Columna;

-- Debe salir vacío: un usuario con dos registros de vendedor.
SELECT IdUsuario, COUNT(*) AS Registros
FROM dbo.Vendedores
GROUP BY IdUsuario
HAVING COUNT(*) > 1;
