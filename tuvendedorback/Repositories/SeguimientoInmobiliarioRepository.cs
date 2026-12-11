using Dapper;
using System.Data;
using System.Text.Json;
using tuvendedorback.Data;
using tuvendedorback.Services;

namespace tuvendedorback.Repositories;

// Lee el CRM y el contexto existente sin modificar sus registros. Escribe solamente
// las dos tablas del nuevo módulo inmobiliario.
public sealed class SeguimientoInmobiliarioRepository
{
    private const string Recurso = "PANAMBI_SEGUIMIENTO_INMOBILIARIO_V1";
    private readonly DbConnections _db;
    public SeguimientoInmobiliarioRepository(DbConnections db) => _db = db;
    public IDbConnection Abrir()
    {
        var conn = _db.CreateSqlConnection();
        try { conn.Open(); return conn; } catch { conn.Dispose(); throw; }
    }
    public sealed class ConfiguracionGuardada
    {
        public int Version { get; set; }
        public string Contenido { get; set; } = "";
        public DateTime FechaUtc { get; set; }
        public int IdUsuario { get; set; }
        public ConfiguracionSeguimientoInmobiliario Leer() => JsonSerializer.Deserialize<ConfiguracionSeguimientoInmobiliario>(Contenido) ?? throw new InvalidOperationException("Configuración inmobiliaria ilegible.");
    }
    public async Task<bool> EsquemaDisponible(IDbConnection conn) => await conn.ExecuteScalarAsync<int>(@"
SELECT CASE WHEN OBJECT_ID(N'dbo.SeguimientoInmobiliarioConfiguraciones', N'U') IS NOT NULL
 AND OBJECT_ID(N'dbo.SeguimientoInmobiliarioEnvios', N'U') IS NOT NULL THEN 1 ELSE 0 END;") == 1;
    public Task<DateTime> Ahora(IDbConnection conn, IDbTransaction? tx = null) => conn.ExecuteScalarAsync<DateTime>("SELECT GETDATE();", transaction: tx);
    public Task<ConfiguracionGuardada?> Configuracion(IDbConnection conn, IDbTransaction? tx = null) => conn.QueryFirstOrDefaultAsync<ConfiguracionGuardada>(@"
SELECT TOP (1) Version, Contenido, FechaUtc, IdUsuario
FROM dbo.SeguimientoInmobiliarioConfiguraciones ORDER BY Version DESC;", transaction: tx);
    public async Task<bool> Bloquear(IDbConnection conn, IDbTransaction? tx = null, int espera = 0)
    {
        var resultado = await conn.ExecuteScalarAsync<int>(@"
DECLARE @r int;
EXEC @r = sys.sp_getapplock @Resource=@recurso, @LockMode='Exclusive', @LockOwner=@propietario, @LockTimeout=@espera;
SELECT @r;", new { recurso = Recurso, propietario = tx == null ? "Session" : "Transaction", espera }, tx);
        return resultado >= 0;
    }
    public Task Liberar(IDbConnection conn) => conn.ExecuteAsync("EXEC sys.sp_releaseapplock @Resource=@recurso, @LockOwner='Session';", new { recurso = Recurso });
    public Task<int> Guardar(IDbConnection conn, IDbTransaction tx, ConfiguracionSeguimientoInmobiliario config, int idUsuario) => conn.ExecuteScalarAsync<int>(@"
INSERT dbo.SeguimientoInmobiliarioConfiguraciones (Contenido, IdUsuario)
OUTPUT INSERTED.Version VALUES (@contenido, @idUsuario);", new { contenido = JsonSerializer.Serialize(config), idUsuario }, tx);

    public async Task<IReadOnlyList<EnvioSeguimientoInmobiliario>> Historial(IDbConnection conn) => (await conn.QueryAsync<EnvioSeguimientoInmobiliario>(@"
SELECT TOP (200) Id, IdConversacion, IdPublicacion, Telefono, Propiedad, Etapa, Orden,
 Mensaje, Estado, Modo, FechaProgramada, FechaIntento, FechaEnvio, Error
FROM dbo.SeguimientoInmobiliarioEnvios ORDER BY Id DESC;")).ToList();
    public Task<DateTime?> UltimoIntento(IDbConnection conn) => conn.ExecuteScalarAsync<DateTime?>("SELECT MAX(FechaIntento) FROM dbo.SeguimientoInmobiliarioEnvios;");

    public async Task<IReadOnlyList<CandidatoSeguimientoInmobiliario>> Candidatos(IDbConnection conn, ConfiguracionSeguimientoInmobiliario c,
        int version, int limite, int? idConversacion = null, long? idReserva = null)
    {
        if (c.Etapas.Count == 0 || !c.FechaDesde.HasValue) return Array.Empty<CandidatoSeguimientoInmobiliario>();
        var activos = c.Reglas.Count(r => r.Activo);
        if (activos == 0) return Array.Empty<CandidatoSeguimientoInmobiliario>();
        const string sql = @"
SELECT TOP (@Limite)
 i.Id AS IdInteresado, c.Id AS IdConversacion, p.Id AS IdPublicacion,
 cliente.Id AS IdMensajeCliente, ultimo.Id AS IdMensajeIA, tel.Telefono,
 c.IdentificadorExterno AS Identificador, ultimo.Mensaje AS UltimoTextoIA, previo.Mensaje AS UltimoTextoEnviado,
 ISNULL(i.Nombre,'') AS Cliente, p.Titulo AS Propiedad, p.Ubicacion,
 ctx.PasoActual, cliente.Mensaje AS MensajeCliente, cliente.Fecha AS FechaCliente,
 ultimo.Fecha AS FechaIA, anteriores.Enviados, anteriores.UltimoEnvio
FROM dbo.Interesados i
JOIN dbo.Conversaciones c ON c.Id = i.IdConversacion
CROSS APPLY (SELECT REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(ISNULL(i.Telefono,''),' ',''),'-',''),'+',''),'(',''),')','') AS Telefono) tel
CROSS APPLY (
 SELECT TOP (1) x.IdPublicacion, x.IdModeloProductoActual, x.PasoActual
 FROM dbo.ContextoConversacion x WHERE x.IdConversacion=c.Id ORDER BY x.Id DESC
) ctx
JOIN dbo.Publicaciones p ON p.Id=ctx.IdPublicacion AND p.Id=i.IdPublicacion
CROSS APPLY (
 SELECT TOP (1) m.Id, m.Fecha, m.Mensaje FROM dbo.MensajesConversacion m
 WHERE m.IdConversacion=c.Id AND UPPER(m.Emisor)='CLIENTE' ORDER BY m.Fecha DESC, m.Id DESC
) cliente
CROSS APPLY (
 SELECT TOP (1) m.Id, m.Fecha, m.Emisor, m.Mensaje FROM dbo.MensajesConversacion m
 WHERE m.IdConversacion=c.Id ORDER BY m.Fecha DESC, m.Id DESC
) ultimo
OUTER APPLY (
 SELECT COUNT(*) AS Enviados, MAX(e.FechaEnvio) AS UltimoEnvio
 FROM dbo.SeguimientoInmobiliarioEnvios e WHERE e.Telefono=tel.Telefono AND e.IdPublicacion=p.Id
  AND e.IdMensajeCliente=cliente.Id AND e.IdMensajeIA=ultimo.Id AND e.VersionConfig=@Version AND e.Estado='ENVIADO'
) anteriores
OUTER APPLY (
 SELECT TOP (1) e.Mensaje FROM dbo.SeguimientoInmobiliarioEnvios e
 WHERE e.Telefono=tel.Telefono AND e.IdPublicacion=p.Id AND e.IdMensajeCliente=cliente.Id
 AND e.IdMensajeIA=ultimo.Id AND e.VersionConfig=@Version AND e.Estado='ENVIADO'
 ORDER BY e.Orden DESC
) previo
WHERE (@IdConversacion IS NULL OR c.Id=@IdConversacion)
 AND UPPER(c.Canal)='WHATSAPP' AND UPPER(c.Modo)='IA' AND UPPER(c.Estado)='ACTIVA'
 AND NULLIF(c.IdentificadorExterno,'') IS NOT NULL AND ISNULL(c.IdentificadorExterno,'') NOT LIKE 'WA:%' AND ISNULL(i.IdentificadorExterno,'') NOT LIKE 'WA:%'
 AND UPPER(i.Origen)='WHATSAPP' AND UPPER(ISNULL(i.Estado,'Activo'))='ACTIVO'
 AND i.IdModeloProducto IS NULL AND ctx.IdModeloProductoActual IS NULL
 AND UPPER(ISNULL(i.EstadoConsulta,'')) IN ('CONSULTANDO','COTIZADO','SIN_RESPUESTA')
 AND ISNULL(i.NoContactarWhatsapp,0)=0
 AND (ISNULL(i.MotivoSeguimiento,'') IN (N'',N'Seguimiento comercial de consulta por WhatsApp.',N'Consulta inmobiliaria guiada.')
      OR (@MenuAnterior=1 AND ctx.PasoActual='MARKETPLACE_MENU' AND UPPER(LTRIM(RTRIM(ISNULL(p.Categoria,''))))='INMUEBLES'
          AND i.MotivoSeguimiento=N'Cliente consultó una publicación no-moto del Marketplace.'))
 AND LEN(tel.Telefono)=12 AND tel.Telefono LIKE '5959%' AND tel.Telefono NOT LIKE '%[^0-9]%'
 AND (@SoloPrueba=0 OR tel.Telefono IN @Numeros)
 AND UPPER(p.Estado)='ACTIVO' AND UPPER(p.CanalPublicacion)='MARKETPLACE'
 AND UPPER(ISNULL(p.Categoria,'')) NOT LIKE '%MOTO%'
 AND NOT EXISTS (SELECT 1 FROM dbo.PublicacionModeloProducto pm JOIN dbo.ModelosProducto mp ON mp.Id=pm.IdModeloProducto
    WHERE pm.IdPublicacion=p.Id AND UPPER(pm.Estado)='ACTIVO' AND UPPER(ISNULL(mp.Rubro,''))='MOTO')
 AND (ctx.PasoActual IN @Pasos OR (@MenuAnterior=1 AND ctx.PasoActual='MARKETPLACE_MENU'
     AND UPPER(LTRIM(RTRIM(ISNULL(p.Categoria,''))))='INMUEBLES'))
 AND cliente.Fecha>=@FechaDesde AND ultimo.Id>cliente.Id AND UPPER(ultimo.Emisor)='IA'
 AND anteriores.Enviados<@Activos
 -- Una baja global o una consulta nueva por el mismo número prevalecen siempre.
 AND NOT EXISTS (SELECT 1 FROM dbo.Interesados baja
    WHERE ISNULL(baja.NoContactarWhatsapp,0)=1
    AND REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(ISNULL(baja.Telefono,''),' ',''),'-',''),'+',''),'(',''),')','')=tel.Telefono)
 AND i.Id=(SELECT TOP (1) i2.Id FROM dbo.Interesados i2
    WHERE REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(ISNULL(i2.Telefono,''),' ',''),'-',''),'+',''),'(',''),')','')=tel.Telefono
    ORDER BY ISNULL(i2.FechaUltimaInteraccion,i2.FechaRegistro) DESC, i2.Id DESC)
 -- Si ya hubo una respuesta, un cambio de configuración o un intento incierto,
 -- no reiniciar automáticamente la secuencia para esa propiedad.
 AND NOT EXISTS (SELECT 1 FROM dbo.SeguimientoInmobiliarioEnvios e
    WHERE e.Telefono=tel.Telefono AND e.IdPublicacion=p.Id AND (@IdReserva IS NULL OR e.Id<>@IdReserva)
    AND (e.IdMensajeCliente<>cliente.Id OR e.IdMensajeIA<>ultimo.Id OR e.VersionConfig<>@Version OR e.Estado<>'ENVIADO')
    -- Solo en prueba: una consulta nueva posterior a una cancelación confirmada
    -- puede iniciar otra prueba. Nunca se repite el mismo mensaje ni una entrega incierta.
    AND NOT (@SoloPrueba=1 AND e.Modo='PRUEBA' AND e.Estado='CANCELADO'
        AND e.IdMensajeCliente<cliente.Id AND e.FechaIntento<cliente.Fecha))
 ORDER BY COALESCE(anteriores.UltimoEnvio,ultimo.Fecha), c.Id;";
        var datos = await conn.QueryAsync<CandidatoSeguimientoInmobiliario>(sql, new {
            Limite = limite, IdConversacion = idConversacion, IdReserva = idReserva, Version = version,
            FechaDesde = c.FechaDesde.Value, Activos = activos,
            Pasos = c.Etapas.Select(e => $"{FlujoInmobiliario.Prefijo}{c.VersionFlujo}:{e}").ToArray(),
            MenuAnterior = ReglasSeguimientoInmobiliario.AdmiteMenuAnterior(c) ? 1 : 0,
            SoloPrueba = c.Modo == "PRUEBA" ? 1 : 0, Numeros = ReglasSeguimientoInmobiliario.Numeros(c)
        });
        return datos.ToList();
    }
    public Task<long> Reservar(IDbConnection conn, PlanSeguimientoInmobiliario plan, ConfiguracionSeguimientoInmobiliario config, int version)
    {
        var c = plan.Candidato;
        return conn.ExecuteScalarAsync<long>(@"
INSERT dbo.SeguimientoInmobiliarioEnvios
 (IdInteresado, IdConversacion, IdPublicacion, IdMensajeCliente, IdMensajeIA, Telefono, Propiedad,
 VersionConfig, VersionFlujo, Etapa, Orden, Mensaje, Estado, Modo, FechaProgramada)
OUTPUT INSERTED.Id
VALUES (@IdInteresado, @IdConversacion, @IdPublicacion, @IdMensajeCliente, @IdMensajeIA, @Telefono, @Propiedad,
 @VersionConfig, @VersionFlujo, @Etapa, @Orden, @Mensaje, 'PROCESANDO', @Modo, @FechaProgramada);", new {
            c.IdInteresado, c.IdConversacion, c.IdPublicacion, c.IdMensajeCliente, c.IdMensajeIA, c.Telefono,
            Propiedad = c.Propiedad.Length > 300 ? c.Propiedad[..300] : c.Propiedad,
            VersionConfig = version, config.VersionFlujo, plan.Etapa, plan.Orden, plan.Mensaje, config.Modo, FechaProgramada = plan.ProgramadoPara
        });
    }
    public Task Resolver(IDbConnection conn, long id, string estado, string? mensajeId, string? error) => conn.ExecuteAsync(@"
UPDATE dbo.SeguimientoInmobiliarioEnvios SET Estado=@estado, MessageId=@mensajeId, Error=@error,
 FechaEnvio=CASE WHEN @estado='ENVIADO' THEN GETDATE() ELSE NULL END
WHERE Id=@id AND Estado='PROCESANDO';", new { id, estado, mensajeId = Limitar(mensajeId,400), error = Limitar(error,1200) });
    // Un proceso interrumpido NO se reintenta: la entrega al proveedor pudo ocurrir.
    public Task RecuperarInciertos(IDbConnection conn) => conn.ExecuteAsync(@"
UPDATE dbo.SeguimientoInmobiliarioEnvios SET Estado='INCIERTO', Error=N'Proceso interrumpido; revisar el chat antes de contactar nuevamente.'
WHERE Estado='PROCESANDO';");
    private static string? Limitar(string? s,int max) => s == null || s.Length <= max ? s : s[..max];
}
