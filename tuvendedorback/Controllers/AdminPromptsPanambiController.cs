using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using tuvendedorback.Common;
using tuvendedorback.Repositories;
using tuvendedorback.Repositories.Interfaces;
using System.Text.RegularExpressions;
using tuvendedorback.Services;

namespace tuvendedorback.Controllers;

/// <summary>Edición de instrucciones comerciales; solo administradores autenticados.</summary>
[ApiController, Authorize]
[Route("api/admin/prompts-panambi")]
public sealed class AdminPromptsPanambiController : ControllerBase
{
    // Estas plantillas del flujo de solicitud se exponen sin alterar el esquema SQL.
    // La publicación se guarda en PanambiPromptsEditor y aplica en el siguiente mensaje.
    private sealed record ExtraPrompt(string Codigo, string Titulo, string Descripcion, string Categoria, string Contenido);
    private static readonly ExtraPrompt[] Extras =
    {
        new(FlujoInmobiliario.Codigo, "Flujo comercial inmobiliario", "Configurá mensajes, opciones y destinos desde el editor visual.", "INMOBILIARIA", ""),
        new("SOLICITUD_DOMICILIO_PEDIR", "Solicitar domicilio del titular",
            "Pregunta ciudad, barrio y calle/referencia en un solo mensaje. No mencionar controles internos.",
            "SOLICITUD", "Gracias. Pasame tu domicilio: ciudad, barrio y calle o referencia, en un solo mensaje."),
        new("SOLICITUD_DOMICILIO_RECIBIDO", "Domicilio recibido y siguiente paso",
            "Confirma el domicilio recibido y pide la información laboral sin exigir datos completos.",
            "SOLICITUD", "Gracias. Ahora seguimos con tus datos laborales. ¿Dónde trabajás actualmente?")
    };

    private readonly PanambiPromptsEditorRepository _prompts;
    private readonly UserContext _user;
    private readonly IComercialDashboardRepository _permisos;
    public AdminPromptsPanambiController(PanambiPromptsEditorRepository prompts,
        UserContext user, IComercialDashboardRepository permisos)
    { _prompts = prompts; _user = user; _permisos = permisos; }

    private async Task<bool> EsAdmin() => _user.IdUsuario is int id && id > 0 && await _permisos.EsAdministrador(id);
    private static bool CodigoValido(string codigo) =>
        !string.IsNullOrWhiteSpace(codigo) && Regex.IsMatch(codigo, @"^[A-Z0-9_]{3,80}$");

    private static bool MenuMarketplaceValido(string codigo, string contenido)
    {
        if (codigo is not ("MARKETPLACE_INMUEBLE_MENU" or "MARKETPLACE_PRODUCTO_MENU")) return true;
        var campos = new[] { "DETALLES", "FOTOS", "UBICACION", "PRECIO", codigo == "MARKETPLACE_INMUEBLE_MENU" ? "VISITA" : "ASESOR" };
        return campos.All(campo => Regex.Matches(contenido, Regex.Escape("{" + campo + "}")).Count == 1);
    }

    public sealed class PublicarRequest
    {
        public string Contenido { get; set; } = "";
        public int? VersionEsperada { get; set; }
    }
    public sealed class RestaurarRequest
    {
        public int Version { get; set; }
        public int? VersionEsperada { get; set; }
    }
    [HttpGet]
    public async Task<IActionResult> Listar()
    {
        if (!await EsAdmin()) return Forbid();
        var publicados = await _prompts.ListarPublicados();
        var legados = await _prompts.ListarLegados();
        var catalogo = await _prompts.ListarCatalogo();
        var codigos = Extras.Select(x => x.Codigo).Concat(catalogo.Select(x => x.Codigo))
            .Concat(legados.Where(x => !x.Codigo.Contains("AUTORIZACION", StringComparison.OrdinalIgnoreCase)).Select(x => x.Codigo))
            .Concat(publicados.Where(x => !x.Codigo.Contains("AUTORIZACION", StringComparison.OrdinalIgnoreCase)).Select(x => x.Codigo))
            .Distinct().OrderBy(x => x).ToArray();
        var lista = codigos.Select(codigo =>
        {
            var publicado = publicados.FirstOrDefault(x => x.Codigo == codigo);
            var legado = legados.FirstOrDefault(x => x.Codigo == codigo);
            var meta = catalogo.FirstOrDefault(x => x.Codigo == codigo);
            var extra = Extras.FirstOrDefault(x => x.Codigo == codigo);
            var contenido = publicado?.Contenido ?? legado?.Contenido ?? extra?.Contenido ?? string.Empty;
            return new
            {
                codigo,
                titulo = extra?.Titulo ?? meta?.Titulo ?? codigo,
                descripcion = extra?.Descripcion ?? meta?.Descripcion ?? "Plantilla comercial por marca (heredada)",
                categoria = extra?.Categoria ?? meta?.Categoria ?? "OTROS",
                contenido,
                version = publicado?.Version ?? 0,
                origen = publicado is not null ? "EDITOR" : legado is not null ? "LEGADO" : "PREDETERMINADO"
            };
        });
        return Ok(new { success = true, data = lista });
    }

    [HttpGet("{codigo}/historial")]
    public async Task<IActionResult> Historial(string codigo)
    {
        if (!await EsAdmin()) return Forbid();
        codigo = codigo.Trim().ToUpperInvariant();
        if (!CodigoValido(codigo)) return BadRequest(new { message = "Código inválido" });
        return Ok(new { success = true, data = await _prompts.Historial(codigo) });
    }

    [HttpPut("{codigo}")]
    public async Task<IActionResult> Publicar(string codigo, [FromBody] PublicarRequest request)
    {
        if (!await EsAdmin()) return Forbid();
        codigo = codigo.Trim().ToUpperInvariant();
        if (codigo.Contains("AUTORIZACION", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Los textos legales de autorización no se editan desde este panel." });
        if (!CodigoValido(codigo) || string.IsNullOrWhiteSpace(request.Contenido) || request.Contenido.Length > 30000)
            return BadRequest(new { message = "Código inválido o contenido vacío/demasiado largo (máximo 30.000 caracteres)." });
        if (codigo == FlujoInmobiliario.Codigo && !FlujoInmobiliario.TryParse(request.Contenido, out _, out var errorFlujo))
            return BadRequest(new { message = errorFlujo });
        // Variables de contexto necesarias para mantener un enrutamiento determinista.
        if (codigo == "CONVERSACION_ROUTER_BASE" &&
            (!request.Contenido.Contains("{MARCAS_PERMITIDAS}") ||
             !request.Contenido.Contains("{MARCADOR_MOTO_NO_RECONOCIDA}")))
            return BadRequest(new { message = "Debés conservar {MARCAS_PERMITIDAS} y {MARCADOR_MOTO_NO_RECONOCIDA}." });
        if (!MenuMarketplaceValido(codigo, request.Contenido))
            return BadRequest(new { message = "Conservá cada variable del menú exactamente una vez: DETALLES, FOTOS, UBICACION, PRECIO y VISITA o ASESOR." });
        if (codigo == "MARKETPLACE_SALUDO" && !request.Contenido.Contains("{opciones}"))
            return BadRequest(new { message = "Debés conservar la variable {opciones}." });
        if ((codigo == "ENLACE_SIN_ACCESO" || codigo == "ENLACE_ACLARACION") &&
            (Regex.IsMatch(request.Contenido, @"https?://(?:www\.)?(?:facebook|instagram|tiktok)\.com", RegexOptions.IgnoreCase) ||
             request.Contenido.Length > 1500))
            return BadRequest(new { message = "La respuesta de enlace no debe redirigir a redes sociales ni superar 1500 caracteres." });
        try
        {
            var resultado = await _prompts.Publicar(codigo, request.Contenido.Trim(), _user.IdUsuario!.Value, request.VersionEsperada);
            return Ok(new { success = true, data = resultado, message = "Prompt publicado. Aplica a nuevos mensajes sin redeploy." });
        }
        catch (InvalidOperationException ex) { return Conflict(new { message = ex.Message }); }
    }

    [HttpPost("{codigo}/restaurar")]
    public async Task<IActionResult> Restaurar(string codigo, [FromBody] RestaurarRequest request)
    {
        if (!await EsAdmin()) return Forbid();
        codigo = codigo.Trim().ToUpperInvariant();
        if (codigo.Contains("AUTORIZACION", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Los textos legales de autorización no se editan desde este panel." });
        if (!CodigoValido(codigo) || request.Version < 1) return BadRequest(new { message = "Versión inválida" });
        var previa = await _prompts.ObtenerVersion(codigo, request.Version);
        if (previa is null) return NotFound(new { message = "Versión no encontrada" });
        if (codigo == FlujoInmobiliario.Codigo && !FlujoInmobiliario.TryParse(previa.Contenido, out _, out var errorFlujo))
            return BadRequest(new { message = errorFlujo });
        if (!MenuMarketplaceValido(codigo, previa.Contenido))
            return BadRequest(new { message = "La versión no conserva las variables obligatorias del menú." });
        try
        {
            var publicada = await _prompts.Publicar(codigo, previa.Contenido, _user.IdUsuario!.Value, request.VersionEsperada);
            return Ok(new { success = true, data = publicada, message = "Versión restaurada como una publicación nueva." });
        }
        catch (InvalidOperationException ex) { return Conflict(new { message = ex.Message }); }
    }

}
