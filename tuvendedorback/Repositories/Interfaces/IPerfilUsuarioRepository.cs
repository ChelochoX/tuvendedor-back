using tuvendedorback.DTOs;
using tuvendedorback.Request;

namespace tuvendedorback.Repositories.Interfaces;

public interface IPerfilUsuarioRepository
{
    Task<MiPerfilUsuarioDto?> ObtenerMiPerfil(int idUsuario);

    // fotoPerfil: nueva URL, cadena vacía para quitarla, o null para no tocarla.
    Task ActualizarMiPerfil(int idUsuario, ActualizarMiPerfilRequest request, string? fotoPerfil);
}
