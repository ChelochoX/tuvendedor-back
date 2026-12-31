using SixLabors.ImageSharp;
using tuvendedorback.Common;
using tuvendedorback.DTOs;
using tuvendedorback.Exceptions;
using tuvendedorback.Repositories.Interfaces;
using tuvendedorback.Request;
using tuvendedorback.Services.Interfaces;

namespace tuvendedorback.Services;

public class PerfilUsuarioService : IPerfilUsuarioService
{
    private const int LadoFoto = 600;
    private const int LadoMaximoOriginal = 8000;

    private readonly IPerfilUsuarioRepository _repository;
    private readonly IImageStorageService _imageStorage;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<PerfilUsuarioService> _logger;

    public PerfilUsuarioService(
        IPerfilUsuarioRepository repository,
        IImageStorageService imageStorage,
        IServiceProvider serviceProvider,
        ILogger<PerfilUsuarioService> logger)
    {
        _repository = repository;
        _imageStorage = imageStorage;
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task<MiPerfilUsuarioDto> ObtenerMiPerfil(int idUsuario)
    {
        return await _repository.ObtenerMiPerfil(idUsuario)
            ?? throw new NoDataFoundException("No se encontró tu perfil.");
    }

    public async Task<MiPerfilUsuarioDto> ActualizarMiPerfil(int idUsuario, ActualizarMiPerfilRequest request)
    {
        await ValidationHelper.ValidarAsync(request, _serviceProvider);

        var actual = await ObtenerMiPerfil(idUsuario);

        if (actual.EsVendedor)
            ValidarDatosVendedor(actual, request);

        // null = la foto no cambia; "" = se quita.
        string? nuevaFoto = request.QuitarFoto ? "" : null;

        if (request.Foto != null)
        {
            await ValidarFoto(request.Foto);

            var subida = await _imageStorage.SubirImagenOptimizada(
                request.Foto,
                CarpetaFoto(idUsuario),
                LadoFoto,
                LadoFoto);

            nuevaFoto = subida.MainUrl;
        }

        try
        {
            await _repository.ActualizarMiPerfil(idUsuario, request, nuevaFoto);
        }
        catch
        {
            // Si la base no guardó, la foto recién subida queda sin dueño.
            if (request.Foto != null)
                await EliminarFoto(idUsuario, nuevaFoto);
            throw;
        }

        if (nuevaFoto != null)
            await EliminarFoto(idUsuario, actual.FotoPerfil);

        return await ObtenerMiPerfil(idUsuario);
    }

    /// <summary>
    /// Las publicaciones muestran estos datos: se pueden cambiar, pero no dejar en blanco.
    /// </summary>
    private static void ValidarDatosVendedor(MiPerfilUsuarioDto actual, ActualizarMiPerfilRequest request)
    {
        static bool SeBorra(string? antes, string? ahora) =>
            !string.IsNullOrWhiteSpace(antes) && string.IsNullOrWhiteSpace(ahora);

        if (SeBorra(actual.Telefono, request.Telefono))
            throw new ReglasdeNegocioException("El teléfono no puede quedar vacío: es el contacto de tus publicaciones.");

        if (SeBorra(actual.NombreNegocio, request.NombreNegocio))
            throw new ReglasdeNegocioException("El nombre del negocio no puede quedar vacío.");

        if (SeBorra(actual.Ruc, request.Ruc))
            throw new ReglasdeNegocioException("El RUC no puede quedar vacío.");

        if (SeBorra(actual.Rubro, request.Rubro))
            throw new ReglasdeNegocioException("El rubro no puede quedar vacío.");
    }

    private static async Task ValidarFoto(IFormFile foto)
    {
        try
        {
            await using var stream = foto.OpenReadStream();
            var info = await Image.IdentifyAsync(stream);

            if (info.Width <= LadoMaximoOriginal && info.Height <= LadoMaximoOriginal)
                return;
        }
        catch (ImageFormatException)
        {
            throw new ReglasdeNegocioException("No pudimos leer la foto. Probá con otra imagen.");
        }

        throw new ReglasdeNegocioException("La foto es demasiado grande. Probá con otra imagen.");
    }

    private static string CarpetaFoto(int idUsuario) => $"usuarios/{idUsuario}/perfil";

    /// <summary>
    /// Borra solo fotos subidas por este mismo usuario; nunca la de Google ni otro archivo.
    /// Si falla, el perfil ya quedó guardado: se registra y se sigue.
    /// </summary>
    private async Task EliminarFoto(int idUsuario, string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !url.Contains($"/{CarpetaFoto(idUsuario)}/", StringComparison.Ordinal))
            return;

        try
        {
            await _imageStorage.EliminarArchivo(url);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No se pudo borrar una foto de perfil sin uso del usuario {IdUsuario}", idUsuario);
        }
    }
}
