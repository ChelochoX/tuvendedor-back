using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using tuvendedorback.Common;
using tuvendedorback.Data;
using tuvendedorback.DTOs;
using tuvendedorback.Exceptions;
using tuvendedorback.Models;
using tuvendedorback.Repositories.Interfaces;
using tuvendedorback.Request;

namespace tuvendedorback.Repositories;

public class PublicacionRepository : IPublicacionRepository
{
    private readonly DbConnections _conexion;
    private readonly ILogger<PublicacionRepository> _logger;
    private readonly UserContext _userContext;

    public PublicacionRepository(DbConnections conexion, ILogger<PublicacionRepository> logger, UserContext userContext)
    {
        _conexion = conexion;
        _logger = logger;
        _userContext = userContext;
    }

    public async Task<int> InsertarPublicacion(CrearPublicacionRequest request, int idUsuario, List<ImagenDto> imagenes)
    {
        using var conn = _conexion.CreateSqlConnection();
        conn.Open();
        using var tran = conn.BeginTransaction();

        try
        {
            var esMoto = EsCategoriaMoto(request.Categoria);

            if (esMoto)
            {
                await ValidarModeloMotoSeleccionadoAsync(
                    conn,
                    tran,
                    request.IdModeloProducto);
            }

            const string insertPub = @"
                INSERT INTO Publicaciones 
                (
                    Titulo, 
                    Descripcion, 
                    Precio,
                    Moneda,
                    Categoria,
                    CanalPublicacion,
                    IdUsuario, 
                    MostrarBotonesCompra, 
                    PermiteDelivery,
                    Fecha,
                    Ubicacion,
                    Latitud,
                    Longitud,
                    GoogleMapsUrl
                )
                VALUES 
                (
                    @Titulo, 
                    @Descripcion, 
                    @Precio,
                    @Moneda,
                    @Categoria,
                    @CanalPublicacion,
                    @IdUsuario, 
                    @MostrarBotonesCompra, 
                    @PermiteDelivery,
                    GETDATE(), 
                    @Ubicacion,
                    @Latitud,
                    @Longitud,
                    @GoogleMapsUrl
                );

                SELECT CAST(SCOPE_IDENTITY() AS INT);";

            var publicacionId = await conn.ExecuteScalarAsync<int>(
                insertPub,
                new
                {
                    request.Titulo,
                    request.Descripcion,
                    request.Precio,

                    Moneda = string.IsNullOrWhiteSpace(request.Moneda)
                        ? "PYG"
                        : request.Moneda.Trim().ToUpper(),

                    request.Categoria,

                    CanalPublicacion =
                        request.CanalPublicacion,

                    IdUsuario =
                        idUsuario,

                    request.MostrarBotonesCompra,
                    request.PermiteDelivery,

                    Ubicacion =
                        request.Ubicacion?.Trim(),

                    request.Latitud,
                    request.Longitud,

                    GoogleMapsUrl =
                        request.GoogleMapsUrl?.Trim()
                },
                tran
            );

            await SincronizarModeloPrincipalPublicacionAsync(
                conn,
                tran,
                publicacionId,
                esMoto ? request.IdModeloProducto : null);

            foreach (var img in imagenes)
            {
                await conn.ExecuteAsync(
                    @"INSERT INTO ImagenesPublicacion 
                  (
                      IdPublicacion, 
                      Url, 
                      ThumbUrl
                  ) 
                  VALUES 
                  (
                      @Id, 
                      @Url, 
                      @ThumbUrl
                  );",
                    new
                    {
                        Id = publicacionId,
                        Url = img.MainUrl,
                        ThumbUrl = img.ThumbUrl
                    },
                    tran
                );
            }

            if (request.MostrarBotonesCompra && request.PlanCredito != null)
            {
                foreach (var plan in request.PlanCredito)
                {
                    await conn.ExecuteAsync(
                        @"INSERT INTO PlanesCredito 
                      (
                          IdPublicacion, 
                          Cuotas, 
                          ValorCuota
                      )
                      VALUES 
                      (
                          @IdPublicacion, 
                          @Cuotas, 
                          @ValorCuota
                      );",
                        new
                        {
                            IdPublicacion = publicacionId,
                            Cuotas = plan.Cuotas,
                            ValorCuota = plan.ValorCuota
                        },
                        tran
                    );
                }
            }

            tran.Commit();

            _logger.LogInformation(
                "Publicación creada correctamente. IdPublicacion={IdPublicacion}, IdUsuario={IdUsuario}, Categoria={Categoria}, Ubicacion={Ubicacion}, Latitud={Latitud}, Longitud={Longitud}",
                publicacionId,
                idUsuario,
                request.Categoria,
                request.Ubicacion,
                request.Latitud,
                request.Longitud
            );

            return publicacionId;
        }
        catch (ReglasdeNegocioException)
        {
            tran.Rollback();
            throw;
        }
        catch (Exception ex)
        {
            tran.Rollback();

            _logger.LogError(
                ex,
                "Error al insertar la publicación. IdUsuario={IdUsuario}, Titulo={Titulo}, Categoria={Categoria}, Ubicacion={Ubicacion}",
                idUsuario,
                request.Titulo,
                request.Categoria,
                request.Ubicacion
            );

            throw new RepositoryException("Error al insertar la publicación", ex);
        }
    }

    public async Task<List<Publicacion>> ObtenerPublicaciones(
    string? categoria,
    string? nombre,
    int? idUsuario,
    string? visitorId)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
            SELECT 
                p.Id,
                p.Titulo              AS Titulo,
                p.Descripcion         AS Descripcion,
                p.Precio              AS Precio,
                p.Moneda              AS Moneda,
                p.Categoria           AS Categoria,
                modelo.IdModeloProducto AS IdModeloProducto,
                modelo.CodigoReferencia AS CodigoReferenciaModelo,
                modelo.NombreModelo     AS NombreModelo,
                modelo.Marca             AS MarcaModelo,
                p.CanalPublicacion    AS CanalPublicacion,
                p.Ubicacion           AS Ubicacion,
                p.Latitud             AS Latitud,
                p.Longitud            AS Longitud,
                p.GoogleMapsUrl       AS GoogleMapsUrl,
                p.MostrarBotonesCompra,
                p.PermiteDelivery AS PermiteDelivery,
                p.Estado              AS Estado,
                v.NombreNegocio       AS VendedorNombre,
                u.Telefono            AS VendedorTelefono,

                CASE WHEN d.Id IS NOT NULL THEN 1 ELSE 0 END AS EsDestacada,
                d.FechaFin            AS FechaFinDestacado,

                CASE WHEN t.Id IS NOT NULL THEN 1 ELSE 0 END AS EsTemporada,
                t.FechaFin            AS FechaFinTemporada,
                t.BadgeTexto          AS BadgeTexto,
                t.BadgeColor          AS BadgeColor,

                (
                    SELECT COUNT(1)
                    FROM PublicacionFavoritos pf
                    WHERE pf.IdPublicacion = p.Id
                      AND pf.Activo = 1
                ) AS CantidadFavoritos,

                (
                    SELECT COUNT(1)
                    FROM PublicacionEventos pe
                    WHERE pe.IdPublicacion = p.Id
                      AND pe.TipoEvento = 'VIEW_DETAIL'
                ) AS CantidadVistas,

                (
                    SELECT COUNT(1)
                    FROM PublicacionEventos pe
                    WHERE pe.IdPublicacion = p.Id
                      AND pe.TipoEvento = 'CLICK_WHATSAPP'
                ) AS CantidadClicksWhatsapp,

                CASE 
                    WHEN EXISTS
                    (
                        SELECT 1
                        FROM PublicacionFavoritos pf
                        WHERE pf.IdPublicacion = p.Id
                          AND pf.Activo = 1
                          AND (
                                (@IdUsuario IS NOT NULL AND pf.IdUsuario = @IdUsuario)
                                OR
                                (@IdUsuario IS NULL AND @VisitorId IS NOT NULL AND pf.VisitorId = @VisitorId)
                              )
                    )
                    THEN 1
                    ELSE 0
                END AS EsFavorito

            FROM Publicaciones p
            LEFT JOIN Vendedores v ON v.IdUsuario = p.IdUsuario
            LEFT JOIN Usuarios u   ON u.Id = p.IdUsuario
            LEFT JOIN PublicacionesDestacadas d
                ON d.IdPublicacion = p.Id
                AND d.Estado = 'Activo'
                AND GETDATE() BETWEEN d.FechaInicio AND d.FechaFin
            OUTER APPLY (
                SELECT TOP (1) ptemp.Id, CASE WHEN ptemp.IdTemporada IS NULL THEN ptemp.FechaFin ELSE (
                    SELECT DATEADD(YEAR, YEAR(GETDATE()) - YEAR(temporada.FechaFin) +
                        CASE WHEN (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) > (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND (MONTH(GETDATE()) * 100 + DAY(GETDATE())) >= (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) THEN 1 ELSE 0 END, temporada.FechaFin)
                    FROM dbo.Temporadas temporada WHERE temporada.Id = ptemp.IdTemporada
                ) END AS FechaFin, ptemp.BadgeTexto, ptemp.BadgeColor
                FROM dbo.PublicacionesTemporada ptemp
                WHERE ptemp.IdPublicacion = p.Id AND ptemp.Estado = 'Activo'
                  AND ((ptemp.IdTemporada IS NULL AND GETDATE() BETWEEN ptemp.FechaInicio AND ptemp.FechaFin)
                  OR (ptemp.IdTemporada IS NOT NULL AND EXISTS (
                      SELECT 1 FROM dbo.Temporadas temporada
                      WHERE temporada.Id = ptemp.IdTemporada AND temporada.Estado = 'Activo'
                        AND (((MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) <= (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND (MONTH(GETDATE()) * 100 + DAY(GETDATE())) BETWEEN (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) AND (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin))) OR ((MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) > (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND ((MONTH(GETDATE()) * 100 + DAY(GETDATE())) >= (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) OR (MONTH(GETDATE()) * 100 + DAY(GETDATE())) <= (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)))))
                  )))
                ORDER BY FechaFin DESC, ptemp.Id DESC
            ) t

            OUTER APPLY
            (
                SELECT TOP (1)
                    pmp.IdModeloProducto,
                    mp.CodigoReferencia,
                    mp.NombreModelo,
                    m.Nombre AS Marca
                FROM dbo.PublicacionModeloProducto pmp
                INNER JOIN dbo.ModelosProducto mp
                    ON mp.Id = pmp.IdModeloProducto
                INNER JOIN dbo.Marcas m
                    ON m.Id = mp.IdMarca
                WHERE pmp.IdPublicacion = p.Id
                  AND pmp.Estado = 'Activo'
                  AND pmp.EsPrincipal = 1
                ORDER BY pmp.Id DESC
            ) modelo

            WHERE p.Estado = 'Activo'
               AND p.CanalPublicacion = 'MARKETPLACE'
              AND (@Categoria IS NULL OR p.Categoria = @Categoria)
              AND (
                    @Nombre IS NULL
                    OR p.Titulo LIKE '%' + @Nombre + '%'
                    OR p.Descripcion LIKE '%' + @Nombre + '%'
                    OR p.Ubicacion LIKE '%' + @Nombre + '%'
                    OR p.Categoria LIKE '%' + @Nombre + '%'
                  )
            ORDER BY
                CASE WHEN t.Id IS NOT NULL THEN 0 ELSE 1 END,
                CASE WHEN d.Id IS NOT NULL THEN 0 ELSE 1 END,
                p.Fecha DESC;";

            var publicaciones = (await conn.QueryAsync<Publicacion>(
                new CommandDefinition(
                    sql,
                    new
                    {
                        Categoria = categoria,
                        Nombre = nombre,
                        IdUsuario = idUsuario,
                        VisitorId = string.IsNullOrWhiteSpace(visitorId)
                            ? null
                            : visitorId.Trim()
                    },
                    commandTimeout: 30
                )
            )).ToList();

            if (!publicaciones.Any())
                return new List<Publicacion>();

            var ids = publicaciones.Select(x => x.Id).Distinct().ToArray();

            var imagenes = (await conn.QueryAsync<(int IdPublicacion, string Url)>(
                new CommandDefinition(
                    @"SELECT IdPublicacion, Url
                  FROM ImagenesPublicacion
                  WHERE IdPublicacion IN @Ids",
                    new { Ids = ids },
                    commandTimeout: 30
                )
            )).ToList();

            var planes = (await conn.QueryAsync<PlanCredito>(
                new CommandDefinition(
                    @"SELECT 
                    pc.Id,
                    pc.IdPublicacion AS PublicacionId,
                    pc.Cuotas,
                    pc.ValorCuota
                  FROM PlanesCredito pc
                  WHERE pc.IdPublicacion IN @Ids",
                    new { Ids = ids },
                    commandTimeout: 30
                )
            )).ToList();

            var imagenesPorPublicacion = imagenes
                .GroupBy(x => x.IdPublicacion)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Url).ToList());

            var planesPorPublicacion = planes
                .GroupBy(x => x.PublicacionId)
                .ToDictionary(g => g.Key, g => g.ToList());

            foreach (var pub in publicaciones)
            {
                pub.Imagenes = imagenesPorPublicacion.TryGetValue(pub.Id, out var imgs)
                    ? imgs
                    : new List<string>();

                pub.PlanCredito = planesPorPublicacion.TryGetValue(pub.Id, out var pcs)
                    ? pcs
                    : new List<PlanCredito>();
            }

            return publicaciones;
        }
        catch (SqlException ex) when (ex.Number == -2)
        {
            _logger.LogError(ex, "Timeout al obtener publicaciones del marketplace.");
            return new List<Publicacion>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al obtener publicaciones");
            throw new RepositoryException("Error al obtener publicaciones", ex);
        }
    }

    // =========================================================
    // BUSQUEDA CONTROLADA PARA PANAMBI - MARKETPLACE
    //
    // IMPORTANTE:
    // - Solo publicaciones activas del canal MARKETPLACE.
    // - No mezcla VITRINA.
    // - Este método no devuelve motos; las motos siguen usando
    //   el flujo especializado de MotoConversacionService.
    // - Los términos llegan parametrizados. No se concatena
    //   texto del usuario directamente al SQL.
    // =========================================================

    public async Task<IReadOnlyList<ProductoSharePreviewDto>>
        BuscarPublicacionesMarketplaceParaIA(
            IReadOnlyCollection<string> terminos,
            int limite = 5,
            string? rubroSolicitado = null,
            string? zonaSolicitada = null)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            var tokens =
                (terminos ?? Array.Empty<string>())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x.Trim())
                    .Where(x => x.Length >= 2)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(8)
                    .ToList();

            if (tokens.Count == 0)
            {
                return Array.Empty<ProductoSharePreviewDto>();
            }

            limite = Math.Clamp(limite, 1, 8);

            var parametros = new DynamicParameters();
            parametros.Add("Limite", limite);

            var predicados = new List<string>();
            var puntajes = new List<string>();

            for (var i = 0; i < tokens.Count; i++)
            {
                var nombreParametro = $"T{i}";
                parametros.Add(nombreParametro, $"%{tokens[i]}%");

                var coincidencia = $@"
                (
                    ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE @{nombreParametro}
                    OR ISNULL(p.Descripcion, '') COLLATE Latin1_General_CI_AI LIKE @{nombreParametro}
                    OR ISNULL(p.Ubicacion, '') COLLATE Latin1_General_CI_AI LIKE @{nombreParametro}
                    OR ISNULL(p.Categoria, '') COLLATE Latin1_General_CI_AI LIKE @{nombreParametro}
                )";

                predicados.Add(coincidencia);

                puntajes.Add($@"
                CASE WHEN ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE @{nombreParametro} THEN 4 ELSE 0 END
                + CASE WHEN ISNULL(p.Categoria, '') COLLATE Latin1_General_CI_AI LIKE @{nombreParametro} THEN 3 ELSE 0 END
                + CASE WHEN ISNULL(p.Ubicacion, '') COLLATE Latin1_General_CI_AI LIKE @{nombreParametro} THEN 2 ELSE 0 END
                + CASE WHEN ISNULL(p.Descripcion, '') COLLATE Latin1_General_CI_AI LIKE @{nombreParametro} THEN 1 ELSE 0 END");
            }

            var filtroTexto = string.Join(" OR ", predicados);
            var puntaje = string.Join(" + ", puntajes);

            // El OR de palabras sirve para puntuar, pero NO define el rubro.
            // Categoría y título verificables evitan devolver un anuncio
            // genérico que solo diga "Areguá" en la descripción.
            var rubro = (rubroSolicitado ?? "").ToUpperInvariant();
            var filtroRubro = rubro switch
            {
                "TERRENO" => @" AND (
                    ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%terreno%'
                    OR ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%lote%'
                    OR ISNULL(p.Categoria, '') COLLATE Latin1_General_CI_AI LIKE '%terreno%'
                    OR ISNULL(p.Categoria, '') COLLATE Latin1_General_CI_AI LIKE '%lote%')",
                "CASA" => @" AND (
                    ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%casa%'
                    OR ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%duplex%'
                    OR ISNULL(p.Categoria, '') COLLATE Latin1_General_CI_AI LIKE '%casa%')",
                "DEPARTAMENTO" => @" AND (
                    ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%departamento%'
                    OR ISNULL(p.Categoria, '') COLLATE Latin1_General_CI_AI LIKE '%departamento%')",
                "INMUEBLE" => @" AND (
                    ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%terreno%'
                    OR ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%lote%'
                    OR ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%casa%'
                    OR ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%departamento%'
                    OR ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE '%duplex%')",
                _ => ""
            };
            var zona = string.IsNullOrWhiteSpace(zonaSolicitada) ? null : zonaSolicitada.Trim();
            // La ubicación solicitada es OBLIGATORIA, no basta compartir rubro.
            var filtroZona = zona is null ? "" : @" AND (
                ISNULL(p.Ubicacion, '') COLLATE Latin1_General_CI_AI LIKE @Zona
                OR ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI LIKE @Zona)";
            if (zona is not null) parametros.Add("Zona", "%" + zona + "%");

            var sql = $@"
SELECT TOP (@Limite)
    p.Id,
    p.Titulo,
    p.Descripcion,
    p.Precio,
    p.Moneda,
    p.Categoria,
    p.Ubicacion,
    p.CanalPublicacion,
    img.Url AS ImagenUrl,
    v.Slug AS SlugVendedor,
    v.NombreNegocio AS NombreVendedor
FROM dbo.Publicaciones p
LEFT JOIN dbo.Vendedores v
    ON v.IdUsuario = p.IdUsuario
OUTER APPLY
(
    SELECT TOP (1)
        i.Url
    FROM dbo.ImagenesPublicacion i
    WHERE i.IdPublicacion = p.Id
    ORDER BY i.Id ASC
) img
WHERE p.Estado = 'Activo'
  AND p.CanalPublicacion = 'MARKETPLACE'
  -- Los avisos de autopromoción de la plataforma NO son inventario de venta.
  -- No usar un Id fijo: se excluyen por su naturaleza promocional.
  AND ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI NOT LIKE '%publica tu negocio%'
  AND ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI NOT LIKE '%marketplace y vitrina propia%'
  AND ISNULL(p.Titulo, '') COLLATE Latin1_General_CI_AI NOT LIKE '%promociona tu negocio%'
  -- Los autos comparten la categoría Vehículos/Motos y sí se buscan acá.
  AND
  (
      UPPER(ISNULL(p.Categoria, '')) NOT LIKE '%MOTO%'
      OR EXISTS
      (
          SELECT 1
          FROM dbo.PublicacionModeloProducto pmp
          INNER JOIN dbo.ModelosProducto mp
              ON mp.Id = pmp.IdModeloProducto
          WHERE pmp.IdPublicacion = p.Id
            AND pmp.Estado = 'Activo'
            AND mp.Estado = 'Activo'
            AND UPPER(LTRIM(RTRIM(ISNULL(mp.Rubro, '')))) = 'AUTO'
      )
  )
  AND NOT EXISTS
  (
      SELECT 1
      FROM dbo.PublicacionModeloProducto pmp
      INNER JOIN dbo.ModelosProducto mp
          ON mp.Id = pmp.IdModeloProducto
      WHERE pmp.IdPublicacion = p.Id
        AND pmp.Estado = 'Activo'
        AND mp.Estado = 'Activo'
        AND UPPER(LTRIM(RTRIM(ISNULL(mp.Rubro, '')))) = 'MOTO'
  )
  {filtroRubro}
  {filtroZona}
  AND ({filtroTexto})
ORDER BY
    ({puntaje}) DESC,
    p.Fecha DESC,
    p.Id DESC;";

            var data =
                await conn.QueryAsync<ProductoSharePreviewDto>(
                    new CommandDefinition(
                        sql,
                        parametros,
                        commandTimeout: 30));

            return data.ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error buscando publicaciones Marketplace para Panambí.");

            throw new RepositoryException(
                "Error buscando publicaciones del Marketplace para Panambí.",
                ex);
        }
    }


    public async Task<ProductoSharePreviewDto?>
        ObtenerPublicacionMarketplaceParaIA(
            int idPublicacion)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
SELECT TOP (1)
    p.Id,
    p.Titulo,
    p.Descripcion,
    p.Precio,
    p.Moneda,
    p.Categoria,
    p.Ubicacion,
    p.CanalPublicacion,
    img.Url AS ImagenUrl,
    v.Slug AS SlugVendedor,
    v.NombreNegocio AS NombreVendedor
FROM dbo.Publicaciones p
LEFT JOIN dbo.Vendedores v
    ON v.IdUsuario = p.IdUsuario
OUTER APPLY
(
    SELECT TOP (1)
        i.Url
    FROM dbo.ImagenesPublicacion i
    WHERE i.IdPublicacion = p.Id
    ORDER BY i.Id ASC
) img
WHERE p.Id = @IdPublicacion
  AND p.Estado = 'Activo'
  AND p.CanalPublicacion = 'MARKETPLACE';";

            return await conn
                .QueryFirstOrDefaultAsync<ProductoSharePreviewDto>(
                    sql,
                    new
                    {
                        IdPublicacion = idPublicacion
                    });
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error obteniendo publicación Marketplace para Panambí. IdPublicacion={IdPublicacion}",
                idPublicacion);

            throw new RepositoryException(
                "Error obteniendo publicación del Marketplace para Panambí.",
                ex);
        }
    }


    public async Task<IReadOnlyList<string>>
        ObtenerCategoriasMarketplaceActivasParaIA()
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
SELECT DISTINCT
    LTRIM(RTRIM(p.Categoria)) AS Categoria
FROM dbo.Publicaciones p
WHERE p.Estado = 'Activo'
  AND p.CanalPublicacion = 'MARKETPLACE'
  AND NULLIF(LTRIM(RTRIM(p.Categoria)), '') IS NOT NULL
ORDER BY Categoria;";

            var data =
                await conn.QueryAsync<string>(sql);

            return data
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error obteniendo categorías Marketplace para Panambí.");

            throw new RepositoryException(
                "Error obteniendo categorías del Marketplace para Panambí.",
                ex);
        }
    }


    public async Task<bool> EsAdministrador(int? idUsuario)
    {
        using var conn = _conexion.CreateSqlConnection();
        try
        {
            var sql = @"
            SELECT COUNT(1)
            FROM UsuarioRoles ur
            INNER JOIN Roles r ON ur.IdRol = r.Id
            WHERE ur.IdUsuario = @IdUsuario AND r.NombreRol = 'Administrador'";

            var result = await conn.ExecuteScalarAsync<int>(sql, new { IdUsuario = idUsuario });
            return result > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al verificar el rol de usuario");
            throw new RepositoryException("Error al verificar el rol de usuario", ex);
        }
    }

    public async Task<bool> PuedeCrearPublicaciones(int idUsuario)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
            SELECT COUNT(1)
            FROM UsuarioRoles ur
            INNER JOIN Roles r ON ur.IdRol = r.Id
            WHERE ur.IdUsuario = @IdUsuario
              AND r.NombreRol IN ('Vendedor', 'Administrador');";

            var cantidad = await conn.ExecuteScalarAsync<int>(
                sql,
                new { IdUsuario = idUsuario }
            );

            return cantidad > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error al validar si el usuario {IdUsuario} puede crear publicaciones",
                idUsuario
            );

            throw new RepositoryException(
                "Error al validar si el usuario puede crear publicaciones",
                ex
            );
        }
    }

    public async Task<IEnumerable<ImagenDto>> ObtenerImagenesPorPublicacion(int idPublicacion, int idUsuario)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
            SELECT i.Url AS MainUrl, i.ThumbUrl
            FROM ImagenesPublicacion i
            INNER JOIN Publicaciones p ON p.Id = i.IdPublicacion
            WHERE p.Id = @idPublicacion AND p.IdUsuario = @idUsuario;";

            var imagenes = await conn.QueryAsync<ImagenDto>(sql, new { idPublicacion, idUsuario });

            _logger.LogInformation("Se obtuvieron {Cantidad} imágenes para la publicación {IdPublicacion} del usuario {IdUsuario}",
                imagenes.Count(), idPublicacion, idUsuario);

            return imagenes;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "❌ Error al obtener las imágenes de la publicación {IdPublicacion} del usuario {IdUsuario}",
                idPublicacion, idUsuario);

            throw new RepositoryException("Error al obtener las imágenes de la publicación", ex);
        }
    }

    public async Task<int> EliminarPublicacion(int idPublicacion, int idUsuario)
    {
        using var conn = _conexion.CreateSqlConnection();
        conn.Open();
        using var tran = conn.BeginTransaction();

        try
        {
            _logger.LogInformation(
                "Iniciando eliminación de la publicación {IdPublicacion} del usuario {IdUsuario}",
                idPublicacion,
                idUsuario);

            const string sqlValidar = @"
            SELECT COUNT(1)
            FROM Publicaciones
            WHERE Id = @idPublicacion
              AND IdUsuario = @idUsuario;";

            var existeYPertenece = await conn.ExecuteScalarAsync<int>(
                sqlValidar,
                new { idPublicacion, idUsuario },
                tran);

            if (existeYPertenece == 0)
            {
                tran.Rollback();

                _logger.LogWarning(
                    "No se encontró la publicación {IdPublicacion} del usuario {IdUsuario} para eliminar.",
                    idPublicacion,
                    idUsuario);

                return 0;
            }

            // Solicitudes de visita asociadas a la publicación
            await conn.ExecuteAsync(
                @"DELETE FROM SolicitudesVisitaPublicacion 
              WHERE IdPublicacion = @id;",
                new { id = idPublicacion },
                tran);

            // Nuevas interacciones: favoritos de la publicación
            await conn.ExecuteAsync(
                @"DELETE FROM PublicacionFavoritos 
              WHERE IdPublicacion = @id;",
                new { id = idPublicacion },
                tran);

            // Nuevas interacciones: vistas, clicks de WhatsApp, etc.
            await conn.ExecuteAsync(
                @"DELETE FROM PublicacionEventos 
              WHERE IdPublicacion = @id;",
                new { id = idPublicacion },
                tran);

            // Destacados de la publicación
            await conn.ExecuteAsync(
                @"DELETE FROM PublicacionesDestacadas 
              WHERE IdPublicacion = @id;",
                new { id = idPublicacion },
                tran);

            // Temporadas de la publicación
            await conn.ExecuteAsync(
                @"DELETE FROM PublicacionesTemporada 
              WHERE IdPublicacion = @id;",
                new { id = idPublicacion },
                tran);

            // Relación exacta publicación -> modelo de producto
            await conn.ExecuteAsync(
                @"DELETE FROM PublicacionModeloProducto
              WHERE IdPublicacion = @id;",
                new { id = idPublicacion },
                tran);

            // Planes de crédito asociados
            await conn.ExecuteAsync(
                @"DELETE FROM PlanesCredito 
              WHERE IdPublicacion = @id;",
                new { id = idPublicacion },
                tran);

            // Imágenes asociadas
            await conn.ExecuteAsync(
                @"DELETE FROM ImagenesPublicacion 
              WHERE IdPublicacion = @id;",
                new { id = idPublicacion },
                tran);

            // Publicación principal
            var filas = await conn.ExecuteAsync(
                @"DELETE FROM Publicaciones
              WHERE Id = @id
                AND IdUsuario = @idUsuario;",
                new
                {
                    id = idPublicacion,
                    idUsuario
                },
                tran);

            if (filas == 0)
            {
                tran.Rollback();

                _logger.LogWarning(
                    "No se pudo eliminar la publicación {IdPublicacion} del usuario {IdUsuario}.",
                    idPublicacion,
                    idUsuario);

                return 0;
            }

            tran.Commit();

            _logger.LogInformation(
                "Publicación {IdPublicacion} eliminada correctamente para el usuario {IdUsuario}.",
                idPublicacion,
                idUsuario);

            return filas;
        }
        catch (Exception ex)
        {
            tran.Rollback();

            _logger.LogError(
                ex,
                "Error al eliminar la publicación {IdPublicacion} del usuario {IdUsuario}",
                idPublicacion,
                idUsuario);

            throw new RepositoryException("Error al eliminar la publicación", ex);
        }
    }


    public async Task<List<Publicacion>> ObtenerMisPublicaciones(int idUsuario)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
        SELECT 
            p.Id                    AS Id,
            p.Titulo                AS Titulo,
            p.Descripcion           AS Descripcion,
            p.Precio                AS Precio,
            p.Moneda                AS Moneda,
            p.Categoria             AS Categoria,
            modelo.IdModeloProducto AS IdModeloProducto,
            modelo.CodigoReferencia AS CodigoReferenciaModelo,
            modelo.NombreModelo     AS NombreModelo,
            modelo.Marca             AS MarcaModelo,
            p.CanalPublicacion      AS CanalPublicacion,
            p.Ubicacion             AS Ubicacion,
            p.Latitud               AS Latitud,
            p.Longitud              AS Longitud,
            p.GoogleMapsUrl         AS GoogleMapsUrl,
            p.Estado                AS Estado,
            p.MostrarBotonesCompra  AS MostrarBotonesCompra,
            p.PermiteDelivery       AS PermiteDelivery,

            v.NombreNegocio         AS VendedorNombre,
            NULL                    AS VendedorAvatar,
            NULL                    AS VendedorTelefono,

            CASE 
                WHEN d.Id IS NOT NULL THEN 1 
                ELSE 0 
            END AS EsDestacada,

            d.FechaFin AS FechaFinDestacado,

            CASE 
                WHEN pt.Id IS NOT NULL THEN 1 
                ELSE 0 
            END AS EsTemporada,

            pt.FechaFin   AS FechaFinTemporada,
            pt.BadgeTexto AS BadgeTexto,
            pt.BadgeColor AS BadgeColor,

            (
                SELECT COUNT(1)
                FROM PublicacionFavoritos pf
                WHERE pf.IdPublicacion = p.Id
                  AND pf.Activo = 1
            ) AS CantidadFavoritos,

            (
                SELECT COUNT(1)
                FROM PublicacionEventos pe
                WHERE pe.IdPublicacion = p.Id
                  AND pe.TipoEvento = 'VIEW_DETAIL'
            ) AS CantidadVistas,

            (
                SELECT COUNT(1)
                FROM PublicacionEventos pe
                WHERE pe.IdPublicacion = p.Id
                  AND pe.TipoEvento = 'CLICK_WHATSAPP'
            ) AS CantidadClicksWhatsapp,

            0 AS EsFavorito

        FROM Publicaciones p

        LEFT JOIN Vendedores v
            ON v.IdUsuario = p.IdUsuario

        OUTER APPLY
        (
            SELECT TOP 1
                pd.Id,
                pd.FechaFin
            FROM dbo.PublicacionesDestacadas pd
            WHERE pd.IdPublicacion = p.Id
              AND pd.Estado = 'Activo'
              AND GETDATE() BETWEEN pd.FechaInicio AND pd.FechaFin
            ORDER BY
                pd.FechaFin DESC,
                pd.Id DESC
        ) d

        OUTER APPLY
        (
            SELECT TOP 1
                ptemp.Id,
                CASE WHEN ptemp.IdTemporada IS NULL THEN ptemp.FechaFin ELSE (
                    SELECT DATEADD(YEAR, YEAR(GETDATE()) - YEAR(temporada.FechaFin) +
                        CASE WHEN (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) > (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND (MONTH(GETDATE()) * 100 + DAY(GETDATE())) >= (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) THEN 1 ELSE 0 END, temporada.FechaFin)
                    FROM dbo.Temporadas temporada WHERE temporada.Id = ptemp.IdTemporada
                ) END AS FechaFin,
                ptemp.BadgeTexto,
                ptemp.BadgeColor
            FROM dbo.PublicacionesTemporada ptemp
            WHERE ptemp.IdPublicacion = p.Id
              AND ptemp.Estado = 'Activo'
              AND ((ptemp.IdTemporada IS NULL AND GETDATE() BETWEEN ptemp.FechaInicio AND ptemp.FechaFin)
                  OR (ptemp.IdTemporada IS NOT NULL AND EXISTS (
                      SELECT 1 FROM dbo.Temporadas temporada
                      WHERE temporada.Id = ptemp.IdTemporada AND temporada.Estado = 'Activo'
                        AND (((MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) <= (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND (MONTH(GETDATE()) * 100 + DAY(GETDATE())) BETWEEN (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) AND (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin))) OR ((MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) > (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND ((MONTH(GETDATE()) * 100 + DAY(GETDATE())) >= (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) OR (MONTH(GETDATE()) * 100 + DAY(GETDATE())) <= (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)))))
                  )))
            ORDER BY
                FechaFin DESC,
                ptemp.Id DESC
        ) pt

        OUTER APPLY
        (
            SELECT TOP (1)
                pmp.IdModeloProducto,
                mp.CodigoReferencia,
                mp.NombreModelo,
                m.Nombre AS Marca
            FROM dbo.PublicacionModeloProducto pmp
            INNER JOIN dbo.ModelosProducto mp
                ON mp.Id = pmp.IdModeloProducto
            INNER JOIN dbo.Marcas m
                ON m.Id = mp.IdMarca
            WHERE pmp.IdPublicacion = p.Id
              AND pmp.Estado = 'Activo'
              AND pmp.EsPrincipal = 1
            ORDER BY pmp.Id DESC
        ) modelo

        WHERE p.IdUsuario = @IdUsuario

        ORDER BY
            CASE 
                WHEN d.Id IS NOT NULL THEN 0
                ELSE 1
            END,
            p.Fecha DESC;
        ";

            var publicaciones = (
                await conn.QueryAsync<Publicacion>(
                    sql,
                    new
                    {
                        IdUsuario = idUsuario
                    }
                )
            ).ToList();

            foreach (var publicacion in publicaciones)
            {
                publicacion.Imagenes = (
                    await conn.QueryAsync<string>(
                        @"
                    SELECT Url
                    FROM ImagenesPublicacion
                    WHERE IdPublicacion = @Id
                    ORDER BY Id ASC;",
                        new
                        {
                            Id = publicacion.Id
                        }
                    )
                ).ToList();

                publicacion.PlanCredito = (
                    await conn.QueryAsync<PlanCredito>(
                        @"
                    SELECT
                        Id,
                        IdPublicacion,
                        Cuotas,
                        ValorCuota
                    FROM PlanesCredito
                    WHERE IdPublicacion = @Id
                    ORDER BY Id ASC;",
                        new
                        {
                            Id = publicacion.Id
                        }
                    )
                ).ToList();
            }

            return publicaciones;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error al obtener publicaciones del usuario {IdUsuario}",
                idUsuario
            );

            throw new RepositoryException(
                "Error al obtener tus publicaciones",
                ex
            );
        }
    }

    public async Task<List<CategoriaDto>> ObtenerCategoriasActivas()
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            var sql = @"
                SELECT Id, Nombre, Descripcion
                FROM Categorias
                WHERE Estado = 'Activo'
                ORDER BY Nombre ASC";

            var categorias = await conn.QueryAsync<CategoriaDto>(sql);

            return categorias.ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al obtener categorías");
            throw new RepositoryException("Error_Obtener_Categorias", "Error al obtener la lista de categorías.", ex);
        }
    }

    public async Task<bool> EsPublicacionDeUsuario(int idPublicacion, int idUsuario)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
            SELECT COUNT(1)
            FROM Publicaciones
            WHERE Id = @idPublicacion AND IdUsuario = @idUsuario";

            var count = await conn.ExecuteScalarAsync<int>(sql, new { idPublicacion, idUsuario });

            return count > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al validar publicación {IdPublicacion} del usuario {IdUsuario}", idPublicacion, idUsuario);
            throw new RepositoryException("Error al validar la publicación del usuario.", ex);
        }
    }

    public async Task CrearOActualizarDestacado(int idPublicacion, DateTime fechaInicio, DateTime fechaFin)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string updateSql = @"
            UPDATE dbo.PublicacionesDestacadas
            SET FechaInicio = @FechaInicio,
                FechaFin = @FechaFin,
                Estado = 'Activo'
            WHERE IdPublicacion = @IdPublicacion
              AND Estado = 'Activo'
              AND FechaFin >= GETDATE();";

            var filas = await conn.ExecuteAsync(updateSql, new
            {
                IdPublicacion = idPublicacion,
                FechaInicio = fechaInicio,
                FechaFin = fechaFin
            });

            if (filas == 0)
            {
                const string insertSql = @"
                INSERT INTO dbo.PublicacionesDestacadas
                (
                    IdPublicacion,
                    FechaInicio,
                    FechaFin,
                    Estado
                )
                VALUES
                (
                    @IdPublicacion,
                    @FechaInicio,
                    @FechaFin,
                    'Activo'
                );";

                await conn.ExecuteAsync(insertSql, new
                {
                    IdPublicacion = idPublicacion,
                    FechaInicio = fechaInicio,
                    FechaFin = fechaFin
                });
            }

            _logger.LogInformation(
                "Publicación {IdPublicacion} destacada desde {Inicio} hasta {Fin}",
                idPublicacion,
                fechaInicio,
                fechaFin);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error al crear/actualizar destacado para la publicación {IdPublicacion}",
                idPublicacion);

            throw new RepositoryException("Error al destacar la publicación.", ex);
        }
    }

    public async Task<bool> EstaPublicacionDestacada(int idPublicacion)
    {
        using var conn = _conexion.CreateSqlConnection();

        const string sql = @"
        SELECT COUNT(1)
        FROM PublicacionesDestacadas
        WHERE IdPublicacion = @IdPublicacion
          AND Estado = 'Activo'
          AND GETDATE() BETWEEN FechaInicio AND FechaFin;";

        var count = await conn.ExecuteScalarAsync<int>(sql, new { IdPublicacion = idPublicacion });

        return count > 0;
    }

    public async Task ActivarTemporada(ActivarTemporadaRequest request)
    {
        await using var conn = (SqlConnection)_conexion.CreateSqlConnection();
        await conn.OpenAsync();

        await using var tran = await conn.BeginTransactionAsync();
        try
        {
            // 1) Temporada válida y activa
            var temporada = await conn.QueryFirstOrDefaultAsync<TemporadaDto>(@"
            SELECT Id, Nombre, BadgeTexto, BadgeColor, FechaInicio, FechaFin
            FROM Temporadas
            WHERE Id = @IdTemporada AND Estado = 'Activo'",
                new { request.IdTemporada }, tran);

            if (temporada == null)
                throw new RepositoryException("La temporada no existe o no está activa.");

            // 2) ¿Ya existe una temporada activa para esta publicación?
            var existeActiva = await conn.ExecuteScalarAsync<int>(@"
            SELECT CASE WHEN EXISTS(
                SELECT 1 FROM PublicacionesTemporada pt
                WHERE pt.IdPublicacion = @IdPublicacion
                AND pt.Estado = 'Activo'
                AND (pt.IdTemporada = @IdTemporada OR ((pt.IdTemporada IS NULL AND GETDATE() BETWEEN pt.FechaInicio AND pt.FechaFin)
                  OR (pt.IdTemporada IS NOT NULL AND EXISTS (
                      SELECT 1 FROM dbo.Temporadas temporada
                      WHERE temporada.Id = pt.IdTemporada AND temporada.Estado = 'Activo'
                        AND (((MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) <= (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND (MONTH(GETDATE()) * 100 + DAY(GETDATE())) BETWEEN (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) AND (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin))) OR ((MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) > (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND ((MONTH(GETDATE()) * 100 + DAY(GETDATE())) >= (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) OR (MONTH(GETDATE()) * 100 + DAY(GETDATE())) <= (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)))))
                  ))))
            ) THEN 1 ELSE 0 END",
                new { request.IdPublicacion, request.IdTemporada }, tran) == 1;

            if (existeActiva)
                throw new RepositoryException("La publicación ya tiene una temporada activa. Esperá a que termine para activar otra.");

            // 3) Insertar nueva temporada activa
            const string insertSql = @"
            INSERT INTO PublicacionesTemporada
            (IdPublicacion, IdTemporada, FechaInicio, FechaFin, BadgeTexto, BadgeColor, Estado)
            VALUES (@IdPublicacion, @IdTemporada, @FechaInicio, @FechaFin, @BadgeTexto, @BadgeColor, 'Activo');";

            await conn.ExecuteAsync(insertSql, new
            {
                request.IdPublicacion,
                request.IdTemporada,
                FechaInicio = temporada.FechaInicio,
                FechaFin = temporada.FechaFin,
                temporada.BadgeTexto,
                temporada.BadgeColor
            }, tran);

            await tran.CommitAsync();
            _logger.LogInformation("Publicación {IdPublicacion} activada en temporada {IdTemporada}.",
                request.IdPublicacion, request.IdTemporada);
        }
        catch (Exception ex)
        {
            await tran.RollbackAsync();
            _logger.LogError(ex, "Error al activar temporada para publicación {IdPublicacion}", request.IdPublicacion);
            throw new RepositoryException("Error al activar temporada", ex);
        }
    }

    public async Task QuitarDestacado(int idPublicacion)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
        UPDATE dbo.PublicacionesDestacadas
        SET Estado = 'Inactivo'
        WHERE IdPublicacion = @IdPublicacion
          AND Estado = 'Activo';";

            var filasActualizadas = await conn.ExecuteAsync(
                sql,
                new
                {
                    IdPublicacion = idPublicacion
                }
            );

            if (filasActualizadas == 0)
            {
                throw new RepositoryException(
                    "No se encontró ningún destacado activo para quitar."
                );
            }

            _logger.LogInformation(
                "Se quitaron {Cantidad} registros destacados de la publicación {IdPublicacion}",
                filasActualizadas,
                idPublicacion
            );
        }
        catch (RepositoryException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error al quitar el destacado de la publicación {IdPublicacion}",
                idPublicacion
            );

            throw new RepositoryException(
                "Error al quitar el destacado.",
                ex
            );
        }
    }

    public async Task DesactivarTemporada(int idPublicacion)
    {
        using var conn = _conexion.CreateSqlConnection();
        try
        {
            var sql = @"
            UPDATE PublicacionesTemporada
            SET Estado = 'Inactivo'
            WHERE IdPublicacion = @IdPublicacion
              AND Estado = 'Activo';";

            await conn.ExecuteAsync(sql, new { IdPublicacion = idPublicacion });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al desactivar temporada para la publicación {IdPublicacion}", idPublicacion);
            throw new RepositoryException("Error al desactivar temporada", ex);
        }
    }

    public async Task<bool> UsuarioTienePermiso(int idUsuario, string nombrePermiso)
    {
        using var conn = _conexion.CreateSqlConnection();
        try
        {
            var sql = @"
            SELECT COUNT(*)
            FROM UsuarioPermisos up
            INNER JOIN Permisos p ON p.Id = up.IdPermiso
            WHERE up.IdUsuario = @IdUsuario
              AND p.Nombre = @NombrePermiso";

            var cantidad = await conn.ExecuteScalarAsync<int>(sql, new
            {
                IdUsuario = idUsuario,
                NombrePermiso = nombrePermiso
            });

            return cantidad > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Error validando permiso {Permiso} para usuario {UsuarioId}",
                nombrePermiso, idUsuario);

            throw new RepositoryException("Error al validar permisos del usuario", ex);
        }
    }

    public async Task<bool> EstaPublicacionEnTemporada(int idPublicacion)
    {
        using var conn = _conexion.CreateSqlConnection();
        try
        {
            var sql = @"
            SELECT COUNT(*)
            FROM PublicacionesTemporada pt
            WHERE pt.IdPublicacion = @IdPublicacion
              AND pt.Estado = 'Activo'
              AND ((pt.IdTemporada IS NULL AND GETDATE() BETWEEN pt.FechaInicio AND pt.FechaFin)
                  OR (pt.IdTemporada IS NOT NULL AND EXISTS (
                      SELECT 1 FROM dbo.Temporadas temporada
                      WHERE temporada.Id = pt.IdTemporada AND temporada.Estado = 'Activo'
                        AND (((MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) <= (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND (MONTH(GETDATE()) * 100 + DAY(GETDATE())) BETWEEN (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) AND (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin))) OR ((MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) > (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)) AND ((MONTH(GETDATE()) * 100 + DAY(GETDATE())) >= (MONTH(temporada.FechaInicio) * 100 + DAY(temporada.FechaInicio)) OR (MONTH(GETDATE()) * 100 + DAY(GETDATE())) <= (MONTH(temporada.FechaFin) * 100 + DAY(temporada.FechaFin)))))
                  )))";

            var cantidad = await conn.ExecuteScalarAsync<int>(sql, new { IdPublicacion = idPublicacion });

            return cantidad > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error consultando temporada de publicación {Id}", idPublicacion);
            throw new RepositoryException("Error verificando temporada", ex);
        }
    }

    public async Task<List<TemporadaDto>> ObtenerTemporadasActivas()
    {
        using var conn = _conexion.CreateSqlConnection();

        var sql = @"SELECT Id, Nombre, BadgeTexto, BadgeColor, FechaInicio, FechaFin
                FROM Temporadas
                WHERE Estado = 'Activo'
                ORDER BY FechaInicio DESC";

        return (await conn.QueryAsync<TemporadaDto>(sql)).ToList();
    }

    public async Task<int> CrearSugerencia(int? idUsuario, string comentario)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
            INSERT INTO Sugerencias (UsuarioId, Comentario, Fecha)
            VALUES (@UsuarioId, @Comentario, GETDATE());
            SELECT SCOPE_IDENTITY();";

            var id = await conn.ExecuteScalarAsync<int>(sql, new
            {
                UsuarioId = idUsuario,
                Comentario = comentario
            });

            _logger.LogInformation("Sugerencia creada con Id {Id} por usuario {Usuario}", id, idUsuario);

            return id;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al guardar sugerencia del usuario {Usuario}", idUsuario);
            throw new RepositoryException("Error al guardar sugerencia", ex);
        }
    }

    public async Task<bool> PublicacionEstaVendida(int idPublicacion)
    {
        using var conn = _conexion.CreateSqlConnection();

        var sql = @"SELECT CASE WHEN Estado = 'Vendido' THEN 1 ELSE 0 END 
                FROM Publicaciones 
                WHERE Id = @Id";

        return await conn.ExecuteScalarAsync<bool>(sql, new { Id = idPublicacion });
    }

    public async Task MarcarComoVendido(int idPublicacion)
    {
        using var conn = _conexion.CreateSqlConnection();

        try
        {
            var sql = @"
            UPDATE Publicaciones
            SET Estado = 'Vendido'
            WHERE Id = @IdPublicacion";

            var filas = await conn.ExecuteAsync(sql, new { IdPublicacion = idPublicacion });

            if (filas == 0)
                throw new RepositoryException("No se pudo marcar la publicación como vendida.");

            _logger.LogInformation("Publicación {IdPublicacion} marcada como VENDIDA", idPublicacion);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error marcando publicación {IdPublicacion} como vendida", idPublicacion);
            throw new RepositoryException("Error al marcar como vendida", ex);
        }
    }

    public async Task<int> ActualizarPublicacion(
      int idPublicacion,
      int idUsuario,
      ActualizarPublicacionRequest request,
      List<ImagenDto> nuevasImagenes,
      List<string>? imagenesConservar)
    {
        using var conn = _conexion.CreateSqlConnection();
        conn.Open();
        using var tran = conn.BeginTransaction();

        try
        {
            var esMoto = EsCategoriaMoto(request.Categoria);

            if (esMoto)
            {
                await ValidarModeloMotoSeleccionadoAsync(
                    conn,
                    tran,
                    request.IdModeloProducto);
            }

            _logger.LogInformation(
                "Iniciando actualización de la publicación {IdPublicacion} del usuario {IdUsuario}",
                idPublicacion,
                idUsuario);

            const string sqlValidar = @"
            SELECT COUNT(1)
            FROM Publicaciones
            WHERE Id = @idPublicacion
              AND IdUsuario = @idUsuario;";

            var existeYPertenece = await conn.ExecuteScalarAsync<int>(
                sqlValidar,
                new { idPublicacion, idUsuario },
                tran);

            if (existeYPertenece == 0)
            {
                tran.Rollback();

                _logger.LogWarning(
                    "No se encontró la publicación {IdPublicacion} del usuario {IdUsuario} para actualizar.",
                    idPublicacion,
                    idUsuario);

                return 0;
            }

            const string sqlUpdate = @"
                UPDATE Publicaciones
                SET
                    Titulo = @Titulo,
                    Descripcion = @Descripcion,
                    Precio = @Precio,
                    Moneda = @Moneda,
                    Categoria = @Categoria,
                    CanalPublicacion = COALESCE(@CanalPublicacion, CanalPublicacion),
                    Ubicacion = @Ubicacion,
                    Latitud = @Latitud,
                    Longitud = @Longitud,
                    GoogleMapsUrl = @GoogleMapsUrl,
                    MostrarBotonesCompra = @MostrarBotonesCompra,
                    PermiteDelivery = @PermiteDelivery
                WHERE Id = @IdPublicacion
                  AND IdUsuario = @IdUsuario;";

            var filas = await conn.ExecuteAsync(
                 sqlUpdate,
                 new
                 {
                     IdPublicacion = idPublicacion,
                     IdUsuario = idUsuario,
                     request.Titulo,
                     request.Descripcion,
                     request.Precio,
                     Moneda = string.IsNullOrWhiteSpace(request.Moneda)
                         ? "PYG"
                         : request.Moneda.Trim().ToUpper(),
                     request.Categoria,
                     CanalPublicacion =
                        string.IsNullOrWhiteSpace(
                            request.CanalPublicacion)
                            ? null
                            : request.CanalPublicacion,
                     Ubicacion = request.Ubicacion?.Trim(),
                     request.Latitud,
                     request.Longitud,
                     GoogleMapsUrl = request.GoogleMapsUrl?.Trim(),
                     request.MostrarBotonesCompra,
                     request.PermiteDelivery
                 },
                 tran);

            await SincronizarModeloPrincipalPublicacionAsync(
                conn,
                tran,
                idPublicacion,
                esMoto ? request.IdModeloProducto : null);

            await conn.ExecuteAsync(
                "DELETE FROM PlanesCredito WHERE IdPublicacion = @IdPublicacion;",
                new { IdPublicacion = idPublicacion },
                tran);

            if (request.MostrarBotonesCompra && request.PlanCredito != null && request.PlanCredito.Any())
            {
                foreach (var plan in request.PlanCredito)
                {
                    await conn.ExecuteAsync(
                        @"INSERT INTO PlanesCredito
                      (
                          IdPublicacion,
                          Cuotas,
                          ValorCuota
                      )
                      VALUES
                      (
                          @IdPublicacion,
                          @Cuotas,
                          @ValorCuota
                      );",
                        new
                        {
                            IdPublicacion = idPublicacion,
                            Cuotas = plan.Cuotas,
                            ValorCuota = plan.ValorCuota
                        },
                        tran);
                }
            }

            /*
              Si imagenesConservar viene null:
              - No tocamos las imágenes actuales.
              - Solo agregamos nuevas imágenes si vinieron archivos.

              Si imagenesConservar viene con datos:
              - Conservamos solo esas URLs.
              - Borramos las demás.

              Si imagenesConservar viene lista vacía:
              - Borramos todas las imágenes actuales.
            */
            if (imagenesConservar != null)
            {
                if (imagenesConservar.Any())
                {
                    await conn.ExecuteAsync(
                        @"DELETE FROM ImagenesPublicacion
                      WHERE IdPublicacion = @IdPublicacion
                        AND Url NOT IN @ImagenesConservar;",
                        new
                        {
                            IdPublicacion = idPublicacion,
                            ImagenesConservar = imagenesConservar
                        },
                        tran);
                }
                else
                {
                    await conn.ExecuteAsync(
                        @"DELETE FROM ImagenesPublicacion
                      WHERE IdPublicacion = @IdPublicacion;",
                        new { IdPublicacion = idPublicacion },
                        tran);
                }
            }

            if (nuevasImagenes != null && nuevasImagenes.Any())
            {
                foreach (var img in nuevasImagenes)
                {
                    await conn.ExecuteAsync(
                        @"INSERT INTO ImagenesPublicacion
                      (
                          IdPublicacion,
                          Url,
                          ThumbUrl
                      )
                      VALUES
                      (
                          @IdPublicacion,
                          @Url,
                          @ThumbUrl
                      );",
                        new
                        {
                            IdPublicacion = idPublicacion,
                            Url = img.MainUrl,
                            ThumbUrl = img.ThumbUrl
                        },
                        tran);
                }
            }

            tran.Commit();

            _logger.LogInformation(
                "Publicación {IdPublicacion} actualizada correctamente para el usuario {IdUsuario}",
                idPublicacion,
                idUsuario);

            return filas;
        }
        catch (ReglasdeNegocioException)
        {
            tran.Rollback();
            throw;
        }
        catch (Exception ex)
        {
            tran.Rollback();

            _logger.LogError(
                ex,
                "Error al actualizar la publicación {IdPublicacion} del usuario {IdUsuario}",
                idPublicacion,
                idUsuario);

            throw new RepositoryException("Error al actualizar la publicación", ex);
        }
    }

    public async Task<ProductoSharePreviewDto?>
    ObtenerProductoSharePreview(
        int idPublicacion)
    {
        using var conn =
            _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
            SELECT TOP 1
                p.Id,
                p.Titulo,
                p.Descripcion,
                p.Precio,
                p.Moneda,
                p.Categoria,
                p.Ubicacion,
                p.CanalPublicacion,

                img.Url
                    AS ImagenUrl,

                v.Slug
                    AS SlugVendedor,

                v.NombreNegocio
                    AS NombreVendedor

            FROM dbo.Publicaciones p

            LEFT JOIN dbo.Vendedores v
                ON v.IdUsuario =
                    p.IdUsuario

            LEFT JOIN dbo.Usuarios u
                ON u.Id =
                    p.IdUsuario

            OUTER APPLY
            (
                SELECT TOP 1
                    i.Url

                FROM dbo.ImagenesPublicacion i

                WHERE i.IdPublicacion =
                    p.Id

                ORDER BY i.Id ASC
            ) img

            WHERE p.Id =
                @IdPublicacion

              AND p.Estado =
                'Activo'

              AND
              (
                    p.CanalPublicacion =
                        'MARKETPLACE'

                    OR

                    (
                        p.CanalPublicacion =
                            'VITRINA'

                        AND v.EsPremium = 1

                        AND v.EsPerfilPublico = 1

                        AND NULLIF(
                            LTRIM(
                                RTRIM(v.Slug)
                            ),
                            ''
                        ) IS NOT NULL

                        AND u.Estado =
                            'Activo'
                    )
              );";

            return await conn
                .QueryFirstOrDefaultAsync<
                    ProductoSharePreviewDto
                >(
                    sql,
                    new
                    {
                        IdPublicacion =
                            idPublicacion
                    });
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error al obtener preview Open Graph para publicación {IdPublicacion}",
                idPublicacion);

            throw new RepositoryException(
                "Error al obtener preview de publicación",
                ex);
        }
    }

    public async Task<bool> PuedePublicarEnVitrina(
    int idUsuario)
    {
        using var conn =
            _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
            SELECT COUNT(1)
            FROM dbo.Vendedores
            WHERE IdUsuario = @IdUsuario
              AND EsPremium = 1;";

            var cantidad =
                await conn.ExecuteScalarAsync<int>(
                    sql,
                    new
                    {
                        IdUsuario =
                            idUsuario
                    });

            return cantidad > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error al validar acceso a vitrina del usuario {IdUsuario}",
                idUsuario);

            throw new RepositoryException(
                "Error al validar acceso a la vitrina.",
                ex);
        }
    }

    public async Task<string?>
        ObtenerCanalPublicacionDeUsuario(
            int idPublicacion,
            int idUsuario)
    {
        using var conn =
            _conexion.CreateSqlConnection();

        try
        {
            const string sql = @"
            SELECT CanalPublicacion
            FROM dbo.Publicaciones
            WHERE Id = @IdPublicacion
              AND IdUsuario = @IdUsuario;";

            return await conn
                .QueryFirstOrDefaultAsync<string?>(
                    sql,
                    new
                    {
                        IdPublicacion =
                            idPublicacion,

                        IdUsuario =
                            idUsuario
                    });
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error al obtener canal de publicación {IdPublicacion}",
                idPublicacion);

            throw new RepositoryException(
                "Error al obtener el canal de la publicación.",
                ex);
        }
    }



    // =========================================================
    // IDENTIFICACION EXACTA DE MODELO PARA PUBLICACIONES DE MOTOS
    // =========================================================

    private static bool EsCategoriaMoto(string? categoria)
    {
        if (string.IsNullOrWhiteSpace(categoria))
            return false;

        var normalizado = categoria
            .Normalize(System.Text.NormalizationForm.FormD);

        var limpio = new string(
            normalizado
                .Where(c =>
                    System.Globalization.CharUnicodeInfo
                        .GetUnicodeCategory(c)
                    !=
                    System.Globalization.UnicodeCategory.NonSpacingMark)
                .ToArray())
            .ToUpperInvariant();

        return limpio.Contains("MOTO");
    }

    private static async Task ValidarModeloMotoSeleccionadoAsync(
        IDbConnection conn,
        IDbTransaction tran,
        int? idModeloProducto)
    {
        if (!idModeloProducto.HasValue || idModeloProducto.Value <= 0)
        {
            throw new ReglasdeNegocioException(
                "Para publicar un vehículo debe seleccionar el modelo exacto.");
        }

        const string sql = @"
SELECT COUNT(1)
FROM dbo.ModelosProducto mp
INNER JOIN dbo.Marcas m
    ON m.Id = mp.IdMarca
WHERE mp.Id = @IdModeloProducto
  AND mp.Estado = 'Activo'
  AND m.Estado = 'Activo'
  AND UPPER(LTRIM(RTRIM(mp.Rubro))) IN ('MOTO', 'AUTO');";

        var existe = await conn.ExecuteScalarAsync<int>(
            sql,
            new
            {
                IdModeloProducto = idModeloProducto.Value
            },
            tran);

        if (existe == 0)
        {
            throw new ReglasdeNegocioException(
                "El modelo seleccionado no existe, está inactivo o no pertenece al rubro MOTO o AUTO.");
        }
    }

    private static async Task SincronizarModeloPrincipalPublicacionAsync(
        IDbConnection conn,
        IDbTransaction tran,
        int idPublicacion,
        int? idModeloProducto)
    {
        // Nunca inferimos por título, descripción ni imagen.
        // Si no hay IdModeloProducto (publicación no moto), dejamos sin vínculo activo.
        await conn.ExecuteAsync(
            @"
UPDATE dbo.PublicacionModeloProducto
SET
    EsPrincipal = 0,
    Estado = 'Inactivo'
WHERE IdPublicacion = @IdPublicacion
  AND Estado = 'Activo';",
            new
            {
                IdPublicacion = idPublicacion
            },
            tran);

        if (!idModeloProducto.HasValue)
            return;

        var idVinculoExistente =
            await conn.QueryFirstOrDefaultAsync<int?>(
                @"
SELECT TOP (1) Id
FROM dbo.PublicacionModeloProducto
WHERE IdPublicacion = @IdPublicacion
  AND IdModeloProducto = @IdModeloProducto
ORDER BY Id DESC;",
                new
                {
                    IdPublicacion = idPublicacion,
                    IdModeloProducto = idModeloProducto.Value
                },
                tran);

        if (idVinculoExistente.HasValue)
        {
            await conn.ExecuteAsync(
                @"
UPDATE dbo.PublicacionModeloProducto
SET
    EsPrincipal = 1,
    Estado = 'Activo'
WHERE Id = @Id;",
                new
                {
                    Id = idVinculoExistente.Value
                },
                tran);

            return;
        }

        await conn.ExecuteAsync(
            @"
INSERT INTO dbo.PublicacionModeloProducto
(
    IdPublicacion,
    IdModeloProducto,
    EsPrincipal,
    Estado
)
VALUES
(
    @IdPublicacion,
    @IdModeloProducto,
    1,
    'Activo'
);",
            new
            {
                IdPublicacion = idPublicacion,
                IdModeloProducto = idModeloProducto.Value
            },
            tran);
    }

}
