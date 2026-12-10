using System.Data;
using tuvendedorback.Repositories;

namespace tuvendedorback.Services;

public sealed class SeguimientoInmobiliarioService
{
    private readonly SeguimientoInmobiliarioRepository _repo;
    private readonly PanambiPromptsEditorRepository _prompts;
    private readonly SeguimientoInmobiliarioSender _sender;
    private readonly ILogger<SeguimientoInmobiliarioService> _logger;
    public SeguimientoInmobiliarioService(SeguimientoInmobiliarioRepository repo, PanambiPromptsEditorRepository prompts,
        SeguimientoInmobiliarioSender sender, ILogger<SeguimientoInmobiliarioService> logger)
    { _repo = repo; _prompts = prompts; _sender = sender; _logger = logger; }

    private async Task<(int Version, FlujoInmobiliario? Flujo)> FlujoPublicado()
    {
        var publicado = await _prompts.ObtenerVersionPublicada(FlujoInmobiliario.Codigo);
        return publicado != null && FlujoInmobiliario.TryParse(publicado.Contenido, out var flujo, out _)
            ? (publicado.Version, flujo) : (0, null);
    }
    public async Task<object> Estado()
    {
        using var conn = _repo.Abrir();
        var esquema = await _repo.EsquemaDisponible(conn);
        var ahora = await _repo.Ahora(conn);
        var (versionFlujo, flujo) = await FlujoPublicado();
        var fila = esquema ? await _repo.Configuracion(conn) : null;
        var config = fila?.Leer() ?? new ConfiguracionSeguimientoInmobiliario { VersionFlujo = versionFlujo };
        var error = ReglasSeguimientoInmobiliario.Validar(config, flujo, versionFlujo);
        return new {
            esquemaDisponible = esquema, ahoraServidor = ahora, version = fila?.Version ?? 0,
            versionFlujo, config, mensaje = !esquema ? "Falta la migración de estructura inmobiliaria." :
                flujo == null ? "Publicá primero el flujo inmobiliario en Prompts de Panambí." : error,
            etapas = (flujo?.Nodos ?? new List<FlujoInmobiliario.Nodo>()).Where(ReglasSeguimientoInmobiliario.EtapaPermitida)
                .Select(n => new { n.Id, n.Titulo, n.Accion, opciones = n.Opciones.Select(o => o.Texto) }).ToArray(),
            historial = esquema ? await _repo.Historial(conn) : (IReadOnlyList<EnvioSeguimientoInmobiliario>)Array.Empty<EnvioSeguimientoInmobiliario>()
        };
    }
    public async Task Guardar(ConfiguracionSeguimientoInmobiliario config, int versionEsperada, int idUsuario, bool confirmarEnvios, bool soloApagar = false)
    {
        using var conn = _repo.Abrir();
        if (!await _repo.EsquemaDisponible(conn)) throw new InvalidOperationException("Falta la migración de estructura inmobiliaria.");
        using var tx = conn.BeginTransaction(IsolationLevel.Serializable);
        if (!await _repo.Bloquear(conn, tx, 3000)) throw new InvalidOperationException("Hay un envío en curso. Volvé a intentar en unos segundos.");
        var anterior = await _repo.Configuracion(conn, tx);
        if ((anterior?.Version ?? 0) != versionEsperada) throw new InvalidOperationException("Otro administrador cambió la configuración. Actualizá la pantalla.");
        var previa = anterior?.Leer();
        if (soloApagar)
        {
            config = previa ?? new ConfiguracionSeguimientoInmobiliario();
            config.Activo = false;
            config.DesdeReal = null;
            await _repo.Guardar(conn, tx, config, idUsuario);
            tx.Commit();
            return;
        }
        if (config == null) throw new ArgumentException("Falta la configuración.");
        var (versionFlujo, flujo) = await FlujoPublicado();
        var ahora = await _repo.Ahora(conn, tx);
        if (config.Activo && (config.Modo is "PRUEBA" or "REAL") && !confirmarEnvios)
            throw new ArgumentException("Confirmá expresamente la habilitación de envíos WhatsApp.");
        if (config.Activo && config.Modo == "REAL" && config.IncluirHistoricos && !config.FechaDesde.HasValue)
            throw new ArgumentException("Seleccioná desde qué fecha incluir conversaciones anteriores.");
        if (config.Activo && !config.FechaDesde.HasValue) config.FechaDesde = ahora;
        // Sin autorización histórica se conserva el piso de activación del servidor.
        if (config.Activo && config.Modo == "REAL")
        {
            var inicioReal = previa is { Activo: true, Modo: "REAL", DesdeReal: not null } ? previa.DesdeReal.Value : ahora;
            config.DesdeReal = inicioReal;
            if (!config.IncluirHistoricos && (!config.FechaDesde.HasValue || config.FechaDesde.Value < inicioReal)) config.FechaDesde = inicioReal;
        }
        else config.DesdeReal = null;
        var error = ReglasSeguimientoInmobiliario.Validar(config, flujo, versionFlujo);
        if (error != null) throw new ArgumentException(error);
        await _repo.Guardar(conn, tx, config, idUsuario);
        tx.Commit();
    }

    private async Task<List<PlanSeguimientoInmobiliario>> Planes(IDbConnection conn, ConfiguracionSeguimientoInmobiliario config,
        FlujoInmobiliario flujo, int version, int? idConversacion = null, long? idReserva = null)
    {
        var candidatos = await _repo.Candidatos(conn, config, version, idConversacion.HasValue ? 1 : 500, idConversacion, idReserva);
        return candidatos.Select(c => ReglasSeguimientoInmobiliario.Planificar(config, flujo, c)).OfType<PlanSeguimientoInmobiliario>()
            .OrderBy(p => p.ProgramadoPara).ThenBy(p => p.Candidato.IdConversacion).ToList();
    }
    public async Task<object> Simular()
    {
        using var conn = _repo.Abrir();
        if (!await _repo.EsquemaDisponible(conn)) throw new InvalidOperationException("Falta la migración de estructura inmobiliaria.");
        var fila = await _repo.Configuracion(conn) ?? throw new InvalidOperationException("Guardá primero la configuración.");
        var config = fila.Leer();
        var (versionFlujo, flujo) = await FlujoPublicado();
        var error = ReglasSeguimientoInmobiliario.Validar(config, flujo, versionFlujo);
        if (error != null) throw new ArgumentException(error);
        if (flujo == null || config.VersionFlujo != versionFlujo || !config.FechaDesde.HasValue || config.Etapas.Count == 0 || !config.Reglas.Any(r => r.Activo))
            throw new ArgumentException("Guardá fecha de elegibilidad, etapas y reglas activas del flujo vigente.");
        var ahora = await _repo.Ahora(conn);
        var ultimo = await _repo.UltimoIntento(conn);
        var horario = ReglasSeguimientoInmobiliario.EnHorario(config, DateTime.UtcNow);
        var separado = !ultimo.HasValue || ultimo.Value.AddMinutes(config.SeparacionMinutos) <= ahora;
        var planes = await Planes(conn, config, flujo, fila.Version);
        return new { version = fila.Version, ahoraServidor = ahora, enHorario = horario, respetaSeparacion = separado,
            candidatos = planes.Select(p => new {
                p.Candidato.IdConversacion, p.Candidato.IdPublicacion, p.Candidato.Telefono, p.Candidato.Cliente, p.Candidato.Propiedad,
                p.Etapa, p.Orden, p.Mensaje, p.ProgramadoPara,
                estado = p.ProgramadoPara > ahora ? "PROGRAMADO" : !horario ? "FUERA_DE_HORARIO" : !separado ? "ESPERANDO_SEPARACION" : "LISTO"
            }).ToArray() };
    }

    public async Task Procesar(CancellationToken ct)
    {
        using var conn = _repo.Abrir();
        if (!await _repo.EsquemaDisponible(conn) || !await _repo.Bloquear(conn)) return;
        try
        {
            // Este bloqueo pertenece exclusivamente a inmobiliaria. No bloquea el motor de motos.
            await _repo.RecuperarInciertos(conn);
            var fila = await _repo.Configuracion(conn);
            if (fila == null) return;
            var config = fila.Leer();
            if (!config.Activo || config.Modo is not ("PRUEBA" or "REAL")) return;
            var (versionFlujo, flujo) = await FlujoPublicado();
            if (flujo == null || ReglasSeguimientoInmobiliario.Validar(config, flujo, versionFlujo) != null ||
                !ReglasSeguimientoInmobiliario.EnHorario(config, DateTime.UtcNow)) return;
            var ahora = await _repo.Ahora(conn);
            var ultimo = await _repo.UltimoIntento(conn);
            if (ultimo.HasValue && ultimo.Value.AddMinutes(config.SeparacionMinutos) > ahora) return;
            var plan = (await Planes(conn, config, flujo, fila.Version)).FirstOrDefault(p => p.ProgramadoPara <= ahora);
            if (plan == null) return;
            ct.ThrowIfCancellationRequested();
            var id = await _repo.Reservar(conn, plan, config, fila.Version);
            // Revalidar inmediatamente antes del envío. No cambiamos la etapa ni los números
            // de la conversación; el menú se toma de su versión publicada exacta.
            var vigente = (await Planes(conn, config, flujo, fila.Version, plan.Candidato.IdConversacion, id)).FirstOrDefault();
            var (versionVigente, _) = await FlujoPublicado();
            if (vigente == null || vigente.Candidato.IdMensajeCliente != plan.Candidato.IdMensajeCliente ||
                vigente.Candidato.IdMensajeIA != plan.Candidato.IdMensajeIA || vigente.Candidato.IdPublicacion != plan.Candidato.IdPublicacion ||
                vigente.Candidato.Telefono != plan.Candidato.Telefono || vigente.Candidato.Identificador != plan.Candidato.Identificador || vigente.Candidato.UltimoTextoEnviado != plan.Candidato.UltimoTextoEnviado || vigente.Candidato.UltimoTextoIA != plan.Candidato.UltimoTextoIA || vigente.Etapa != plan.Etapa || vigente.Orden != plan.Orden ||
                vigente.Mensaje != plan.Mensaje || vigente.ProgramadoPara > await _repo.Ahora(conn) || versionVigente != versionFlujo ||
                !ReglasSeguimientoInmobiliario.EnHorario(config, DateTime.UtcNow) || ct.IsCancellationRequested)
            {
                await _repo.Resolver(conn, id, "CANCELADO", null, "La conversación o configuración cambió antes del envío.");
                return;
            }
            try
            {
                var resultado = await _sender.Enviar(id, plan.Candidato, plan.Mensaje, ct);
                // Ante respuesta ambigua, no reenviar automáticamente. El historial conserva el intento.
                await _repo.Resolver(conn, id, resultado.Enviado ? "ENVIADO" : resultado.Cancelado ? "CANCELADO" : "INCIERTO", resultado.MessageId, resultado.Error);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Seguimiento inmobiliario {Id} sin confirmación", id);
                await _repo.Resolver(conn, id, "INCIERTO", null, "El envío no pudo confirmarse. Revisar antes de reintentar.");
            }
        }
        finally { await _repo.Liberar(conn); }
    }
}

public sealed class SeguimientoInmobiliarioBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SeguimientoInmobiliarioBackgroundService> _logger;
    public SeguimientoInmobiliarioBackgroundService(IServiceScopeFactory scopeFactory, ILogger<SeguimientoInmobiliarioBackgroundService> logger)
    { _scopeFactory = scopeFactory; _logger = logger; }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SeguimientoInmobiliarioService>().Procesar(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "Error en el ciclo independiente de seguimiento inmobiliario."); }
            try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
