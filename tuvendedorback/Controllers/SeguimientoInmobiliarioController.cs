using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using tuvendedorback.Common;
using tuvendedorback.Repositories.Interfaces;
using tuvendedorback.Services;

namespace tuvendedorback.Controllers;

[Authorize, ApiController]
[Route("api/clientes/seguimiento-inmobiliario")]
public sealed class SeguimientoInmobiliarioController : ControllerBase
{
    private readonly SeguimientoInmobiliarioService _service;
    private readonly UserContext _user;
    private readonly IComercialDashboardRepository _permisos;
    public SeguimientoInmobiliarioController(SeguimientoInmobiliarioService service, UserContext user, IComercialDashboardRepository permisos)
    { _service = service; _user = user; _permisos = permisos; }
    private async Task<bool> EsAdmin() => _user.IdUsuario is int id && id > 0 && await _permisos.EsAdministrador(id);
    public sealed class GuardarRequest
    {
        public ConfiguracionSeguimientoInmobiliario Config { get; set; } = new();
        public int VersionEsperada { get; set; }
        public bool ConfirmarEnvios { get; set; }
    }
    public sealed class ApagarRequest { public int VersionEsperada { get; set; } }
    [HttpGet]
    public async Task<IActionResult> Obtener()
    {
        if (!await EsAdmin()) return Forbid();
        return Ok(new { success = true, data = await _service.Estado() });
    }
    [HttpPut]
    public async Task<IActionResult> Guardar([FromBody] GuardarRequest request)
    {
        if (!await EsAdmin()) return Forbid();
        try
        {
            await _service.Guardar(request.Config, request.VersionEsperada, _user.IdUsuario!.Value, request.ConfirmarEnvios);
            return Ok(new { success = true, message = "Configuración inmobiliaria guardada correctamente.", data = await _service.Estado() });
        }
        catch (ArgumentException ex) { return BadRequest(new { success = false, message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { success = false, message = ex.Message }); }
    }
    [HttpPost("apagar")]
    public async Task<IActionResult> Apagar([FromBody] ApagarRequest request)
    {
        if (!await EsAdmin()) return Forbid();
        try
        {
            await _service.Guardar(new(), request.VersionEsperada, _user.IdUsuario!.Value, false, true);
            return Ok(new { success = true, message = "Automatizador inmobiliario desactivado.", data = await _service.Estado() });
        }
        catch (InvalidOperationException ex) { return Conflict(new { success = false, message = ex.Message }); }
    }
    [HttpPost("simular")]
    public async Task<IActionResult> Simular()
    {
        if (!await EsAdmin()) return Forbid();
        try { return Ok(new { success = true, message = "Simulación completada. No se envió ningún mensaje.", data = await _service.Simular() }); }
        catch (ArgumentException ex) { return BadRequest(new { success = false, message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { success = false, message = ex.Message }); }
    }
}
