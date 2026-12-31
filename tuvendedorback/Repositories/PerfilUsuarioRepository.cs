using Dapper;
using tuvendedorback.Data;
using tuvendedorback.DTOs;
using tuvendedorback.Exceptions;
using tuvendedorback.Repositories.Interfaces;
using tuvendedorback.Request;

namespace tuvendedorback.Repositories;

public class PerfilUsuarioRepository : IPerfilUsuarioRepository
{
    private readonly DbConnections _conexion;
    private readonly ILogger<PerfilUsuarioRepository> _logger;

    public PerfilUsuarioRepository(DbConnections conexion, ILogger<PerfilUsuarioRepository> logger)
    {
        _conexion = conexion;
        _logger = logger;
    }

    public async Task<MiPerfilUsuarioDto?> ObtenerMiPerfil(int idUsuario)
    {
        const string sql = @"
            SELECT TOP 1
                u.Id            AS IdUsuario,
                u.NombreUsuario AS NombreUsuario,
                u.UsuarioLogin  AS UsuarioLogin,
                u.Email         AS Email,
                u.FotoPerfil    AS FotoPerfil,
                u.Telefono      AS Telefono,
                u.Ciudad        AS Ciudad,
                u.Direccion     AS Direccion,
                CAST(CASE WHEN v.IdUsuario IS NULL THEN 0 ELSE 1 END AS BIT) AS EsVendedor,
                v.NombreNegocio AS NombreNegocio,
                v.Ruc           AS Ruc,
                v.Rubro         AS Rubro
            FROM dbo.Usuarios u
            LEFT JOIN dbo.Vendedores v ON v.IdUsuario = u.Id
            WHERE u.Id = @IdUsuario AND u.Estado = 'Activo';";

        try
        {
            using var conn = _conexion.CreateSqlConnection();
            return await conn.QueryFirstOrDefaultAsync<MiPerfilUsuarioDto>(sql, new { IdUsuario = idUsuario });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al obtener el perfil del usuario {IdUsuario}", idUsuario);
            throw new RepositoryException("No se pudo obtener tu perfil.", ex);
        }
    }

    public async Task ActualizarMiPerfil(int idUsuario, ActualizarMiPerfilRequest request, string? fotoPerfil)
    {
        // Los datos opcionales vacíos se guardan como '', igual que en el registro.
        const string sqlUsuario = @"
            UPDATE dbo.Usuarios
            SET NombreUsuario = @NombreUsuario,
                Telefono      = @Telefono,
                Ciudad        = @Ciudad,
                Direccion     = @Direccion,
                FotoPerfil    = COALESCE(@FotoPerfil, FotoPerfil)
            WHERE Id = @IdUsuario AND Estado = 'Activo';";

        // Un dato del negocio que llega vacío conserva el valor actual.
        const string sqlVendedor = @"
            UPDATE dbo.Vendedores
            SET NombreNegocio = COALESCE(NULLIF(@NombreNegocio, ''), NombreNegocio),
                Ruc           = COALESCE(NULLIF(@Ruc, ''), Ruc),
                Rubro         = COALESCE(NULLIF(@Rubro, ''), Rubro)
            WHERE IdUsuario = @IdUsuario;";

        try
        {
            using var conn = _conexion.CreateSqlConnection();
            conn.Open();
            using var tran = conn.BeginTransaction();

            await conn.ExecuteAsync(sqlUsuario, new
            {
                IdUsuario = idUsuario,
                NombreUsuario = Limpiar(request.NombreUsuario),
                Telefono = Limpiar(request.Telefono),
                Ciudad = Limpiar(request.Ciudad),
                Direccion = Limpiar(request.Direccion),
                FotoPerfil = fotoPerfil
            }, tran);

            await conn.ExecuteAsync(sqlVendedor, new
            {
                IdUsuario = idUsuario,
                NombreNegocio = Limpiar(request.NombreNegocio),
                Ruc = Limpiar(request.Ruc),
                Rubro = Limpiar(request.Rubro)
            }, tran);

            tran.Commit();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al actualizar el perfil del usuario {IdUsuario}", idUsuario);
            throw new RepositoryException("No se pudo guardar tu perfil.", ex);
        }
    }

    private static string Limpiar(string? valor) => valor?.Trim() ?? "";
}
