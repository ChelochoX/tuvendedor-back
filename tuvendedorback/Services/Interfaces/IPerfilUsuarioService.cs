using tuvendedorback.DTOs;
using tuvendedorback.Request;

namespace tuvendedorback.Services.Interfaces;

public interface IPerfilUsuarioService
{
    Task<MiPerfilUsuarioDto> ObtenerMiPerfil(int idUsuario);
    Task<MiPerfilUsuarioDto> ActualizarMiPerfil(int idUsuario, ActualizarMiPerfilRequest request);
}
