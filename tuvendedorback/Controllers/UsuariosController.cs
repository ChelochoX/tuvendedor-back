using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using tuvendedorback.Common;
using tuvendedorback.DTOs;
using tuvendedorback.Request;
using tuvendedorback.Services.Interfaces;
using tuvendedorback.Wrappers;

namespace tuvendedorback.Controllers;

[ApiController]
[Route("api/[controller]")]
public class UsuariosController : ControllerBase
{
    private readonly IPerfilUsuarioService _perfilService;
    private readonly UserContext _userContext;

    public UsuariosController(IPerfilUsuarioService perfilService, UserContext userContext)
    {
        _perfilService = perfilService;
        _userContext = userContext;
    }

    /// <summary>
    /// Devuelve la foto y los datos del usuario autenticado. Si es vendedor, incluye los de su negocio.
    /// </summary>
    [HttpGet("mi-perfil")]
    [SwaggerOperation(Summary = "Obtiene el perfil del usuario autenticado")]
    public async Task<IActionResult> ObtenerMiPerfil()
    {
        var perfil = await _perfilService.ObtenerMiPerfil(IdUsuarioAutenticado());

        return Ok(new Response<MiPerfilUsuarioDto>
        {
            Success = true,
            Data = perfil,
            StatusCode = 200,
            Message = "Perfil obtenido correctamente."
        });
    }

    /// <summary>
    /// Actualiza la foto y los datos del usuario autenticado. El correo y el usuario de ingreso no se modifican,
    /// y la vitrina Premium se sigue editando en PerfilesVendedores.
    /// </summary>
    [HttpPut("mi-perfil")]
    [Consumes("multipart/form-data")]
    [SwaggerOperation(Summary = "Actualiza el perfil del usuario autenticado")]
    public async Task<IActionResult> ActualizarMiPerfil([FromForm] ActualizarMiPerfilRequest request)
    {
        var perfil = await _perfilService.ActualizarMiPerfil(IdUsuarioAutenticado(), request);

        return Ok(new Response<MiPerfilUsuarioDto>
        {
            Success = true,
            Data = perfil,
            StatusCode = 200,
            Message = "Perfil actualizado correctamente."
        });
    }

    private int IdUsuarioAutenticado() =>
        _userContext.IdUsuario is int id and > 0 ? id : throw new UnauthorizedAccessException();
}
