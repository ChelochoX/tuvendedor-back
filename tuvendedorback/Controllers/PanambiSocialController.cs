
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using tuvendedorback.DTOs;
using tuvendedorback.Services;
using tuvendedorback.Services.Interfaces;
using tuvendedorback.Wrappers;

namespace tuvendedorback.Controllers;

/// <summary>
/// Controlador interno para la identificación de motocicletas
/// y la preparación de borradores de publicaciones de Panambi.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/internal/panambi-social")]
public sealed class PanambiSocialController : ControllerBase
{
    private readonly PanambiSocialBorradorService _borradores;
    private readonly IConfiguration _configuration;
    private readonly IOllamaService _ollamaService;
    private readonly IModeloProductoService _modeloProductoService;
    private readonly IMotoOfertaService _motoOfertaService;

    public PanambiSocialController(
        PanambiSocialBorradorService borradores,
        IConfiguration configuration,
        IOllamaService ollamaService,
        IModeloProductoService modeloProductoService,
        IMotoOfertaService motoOfertaService)
    {
        _borradores = borradores;
        _configuration = configuration;
        _ollamaService = ollamaService;
        _modeloProductoService = modeloProductoService;
        _motoOfertaService = motoOfertaService;
    }

    /// <summary>
    /// Prepara los borradores de publicaciones de motocicletas.
    /// No realiza publicaciones en redes sociales.
    /// </summary>
    [HttpPost("borradores")]
    public async Task<IActionResult> Borradores(
        [FromBody] PanambiSocialBorradorRequest request)
    {
        if (!ClaveInternaValida())
        {
            return Unauthorized(new
            {
                success = false,
                message = "No autorizado"
            });
        }

        if (!NumeroAutorizado(request.NumeroWhatsapp))
        {
            return StatusCode(403, new
            {
                success = false,
                message = "Número no autorizado para publicaciones"
            });
        }

        if (!string.Equals(
                request.Comando?.Trim(),
                "#PUBLICARMOTOS",
                StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new
            {
                success = false,
                message = "Comando no reconocido"
            });
        }

        if (!ModelosValidos(request.Modelos))
        {
            return BadRequest(new
            {
                success = false,
                message = "Cantidad de modelos/fotos inválida"
            });
        }

        var resultado = await _borradores.PrepararAsync(request);

        return Ok(new Response<PanambiSocialResultado>
        {
            Success = true,
            StatusCode = 200,
            Message = "Borradores preparados, ninguna red social fue modificada.",
            Data = resultado
        });
    }

    /// <summary>
    /// Identifica una motocicleta a partir de una imagen
    /// y comprueba si existe un modelo activo en el catálogo.
    /// </summary>
    [HttpPost("identificar-foto")]
    [RequestSizeLimit(12_000_000)]
    public async Task<IActionResult> IdentificarFoto(
        [FromBody] PanambiSocialFotoRequest request,
        CancellationToken cancellationToken)
    {
        if (!ClaveInternaValida())
        {
            return Unauthorized(new
            {
                success = false,
                message = "No autorizado"
            });
        }

        if (!NumeroAutorizado(request.NumeroWhatsapp))
        {
            return StatusCode(403, new
            {
                success = false,
                message = "Número no autorizado"
            });
        }

        if (!ImagenValida(request))
        {
            return BadRequest(new
            {
                success = false,
                message = "Imagen inválida o demasiado grande"
            });
        }

        var reloj = System.Diagnostics.Stopwatch.StartNew();
        var confirmacionManual = !string.IsNullOrWhiteSpace(request.ModeloConfirmado);
        AnalisisImagenMotoDto? analisis;
        if (confirmacionManual)
        {
            // No asignar por semejanza: la selección debe ser única y exacta.
            var nombreConfirmado = Normalizar(request.ModeloConfirmado);
            var elegibles = (await _modeloProductoService.ObtenerModelos(null, true))
                .Where(m => Normalizar(m.Rubro).Contains("MOTO", StringComparison.Ordinal) ||
                            Normalizar(m.Rubro).Contains("TRICICLO", StringComparison.Ordinal))
                .Where(m => Normalizar(m.NombreModelo) == nombreConfirmado ||
                            Normalizar($"{m.Marca} {m.NombreModelo}") == nombreConfirmado)
                .GroupBy(m => m.Id).Select(g => g.First()).ToList();
            if (elegibles.Count != 1)
            {
                return Ok(new { success = true, data = new {
                    encontrada = false, posibleModelo = request.ModeloConfirmado,
                    motivo = elegibles.Count == 0
                        ? "Modelo no encontrado en catálogo activo"
                        : "Modelo ambiguo: especificá marca y versión exacta"
                }});
            }
            analisis = new AnalisisImagenMotoDto {
                EsMoto = true, TipoContenido = "MOTO", Confianza = 1.0,
                Marca = elegibles[0].Marca, Modelo = elegibles[0].NombreModelo,
                TextoVisible = "Selección manual: revisar imagen y montos antes de publicar"
            };
        }
        else
        {
            analisis = await _ollamaService.AnalizarImagenMoto(
                request.MediaBase64, request.MediaMimeType,
                "#PANAMBI_SOCIAL_PUBLICIDAD", cancellationToken);
        }

        if (analisis is null ||
            !analisis.EsMoto ||
            !string.Equals(
                analisis.TipoContenido,
                "MOTO",
                StringComparison.OrdinalIgnoreCase))
        {
            return Ok(new
            {
                success = true,
                data = new
                {
                    encontrada = false,
                    motivo = "No se pudo reconocer con seguridad una motocicleta"
                }
            });
        }

        var nombreDetectado = $"{analisis.Marca} {analisis.Modelo}".Trim();

        var modelos = await _modeloProductoService.ObtenerModelos(
            null,
            true);

        // Los motocarros TRANSPORTER pueden estar catalogados como TRICICLO,
        // no necesariamente como MOTO.
        var modelosActivos = modelos
            .Where(modelo =>
            {
                var rubro = Normalizar(modelo.Rubro);
                return rubro.Contains("MOTO", StringComparison.Ordinal) ||
                       rubro.Contains("TRICICLO", StringComparison.Ordinal);
            })
            .ToList();

        var nombreNormalizado = Normalizar(nombreDetectado);
        var modeloNormalizado = Normalizar(analisis.Modelo);

        // Prioridad a modelo completo + marca exacta. Un nombre de catálogo
        // puede incluir ya la marca (ej. "KENTON BLITZ 110 DLX").
        var coincidencias = modelosActivos
            .Where(modelo => CoincideModelo(
                modelo.Marca,
                modelo.NombreModelo,
                analisis.Marca,
                nombreNormalizado,
                modeloNormalizado))
            .GroupBy(modelo => modelo.Id)
            .Select(grupo => grupo.First())
            .ToList();

        // Segunda pasada controlada: el proveedor incluye el sufijo HD
        // y el flyer puede mostrar solo TRANSPORTER 150.
        // No se altera la marca ni el numero de cilindrada.
        var coincidenciaSinSufijoHd = false;
        if (coincidencias.Count == 0)
        {
            coincidencias = modelosActivos
                .Where(modelo => CoincideModeloSinSufijoHd(
                    modelo.Marca,
                    modelo.NombreModelo,
                    analisis.Marca,
                    modeloNormalizado))
                .GroupBy(modelo => modelo.Id)
                .Select(grupo => grupo.First())
                .ToList();
            coincidenciaSinSufijoHd = coincidencias.Count == 1;
        }

        // Relectura de la parte inferior solo si es necesaria; una única inferencia
        // adicional, con límite de tiempo para no saturar el VPS pequeño.
        if (!confirmacionManual && (coincidencias.Count == 0 || analisis.Confianza < 0.78) &&
            reloj.Elapsed < TimeSpan.FromSeconds(145))
        {
            try
            {
                using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                limite.CancelAfter(TimeSpan.FromSeconds(75));
                var lectura = await _ollamaService.AnalizarImagenMoto(
                    request.MediaBase64, request.MediaMimeType,
                    "#PANAMBI_SOCIAL_RELECTURA", limite.Token);
                if (lectura is { EsMoto: true, Confianza: >= 0.78 } &&
                    string.Equals(lectura.TipoContenido, "MOTO", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(lectura.Modelo))
                {
                    var texto = $"{lectura.Marca} {lectura.Modelo}".Trim();
                    var modelo = Normalizar(lectura.Modelo);
                    var opciones = modelosActivos.Where(m => CoincideModelo(
                        m.Marca, m.NombreModelo, lectura.Marca, Normalizar(texto), modelo))
                        .GroupBy(m => m.Id).Select(g => g.First()).ToList();
                    var sinHd = false;
                    if (opciones.Count == 0)
                    {
                        opciones = modelosActivos.Where(m => CoincideModeloSinSufijoHd(
                            m.Marca, m.NombreModelo, lectura.Marca, modelo))
                            .GroupBy(m => m.Id).Select(g => g.First()).ToList();
                        sinHd = opciones.Count == 1;
                    }
                    if (opciones.Count == 1)
                    {
                        coincidencias = opciones;
                        coincidenciaSinSufijoHd = sinHd;
                        analisis = lectura;
                        nombreDetectado = texto;
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Relectura opcional: no bloquear los demás flyers.
            }
        }

        // La confianza que informa Ollama no se considera prueba de identidad.
        // Solo habilitar borrador si hay un único modelo activo y confianza suficiente.
        if (!confirmacionManual && analisis.Confianza < 0.78)
        {
            return Ok(new { success = true, data = new {
                encontrada = false, posibleModelo = nombreDetectado,
                motivo = "Reconocimiento insuficiente; corregir mediante #MODELO"
            }});
        }

        if (coincidencias.Count != 1)
        {
            return Ok(new
            {
                success = true,
                data = new
                {
                    encontrada = false,
                    posibleModelo = nombreDetectado,
                    marcaDetectada = analisis.Marca,
                    modeloDetectado = analisis.Modelo,
                    textoVisible = analisis.TextoVisible,
                    confianza = analisis.Confianza,
                    cantidadCoincidencias = coincidencias.Count,
                    motivo = coincidencias.Count == 0
                        ? "Modelo no registrado en catálogo de motos activas"
                        : "Más de un modelo coincidente; requiere revisión"
                }
            });
        }

        var modeloEncontrado = coincidencias.Single();

        // Usamos la misma oferta comercial que WhatsApp/IA: precios normales
        // activos, crédito vigente y promociones filtradas por fecha en SQL.
        // No inferir cuotas de la foto ni publicar valores no confirmados.
        MotoOfertaDto? oferta = null;
        string? advertenciaComercial = null;
        try
        {
            oferta = await _motoOfertaService.ObtenerOfertaPorModelo(modeloEncontrado.Id);
        }
        catch (Exception)
        {
            advertenciaComercial = "No se pudo verificar la oferta comercial del modelo";
        }

        var planes = oferta?.Credito?.Planes?
            .Where(plan => plan.CantidadCuotas > 0 && plan.ImporteCuota > 0)
            .ToList() ?? new List<MotoPlanOfertaDto>();

        // Borrador separado de la ficha interna; nunca autoriza publicación.
        // Teléfono comercial configurable; nunca se construye el enlace con el ID del modelo.
        var telefonoPublico = _configuration["PanambiSocial:WhatsAppPublico"] ?? "595982121269";
        var webPublica = _configuration["PanambiSocial:UrlPublica"] ?? "https://www.tuvendedor.com.py";
        var borradorComercial = PanambiSocialCopyService.Generar(
            modeloEncontrado.Id, oferta, telefonoPublico, webPublica, request.PlantillaIndice);

        return Ok(new
        {
            success = true,
            data = new
            {
                encontrada = true,
                idModelo = modeloEncontrado.Id,
                marca = modeloEncontrado.Marca,
                modelo = modeloEncontrado.NombreModelo,
                confianza = analisis.Confianza,
                tipoCoincidencia = confirmacionManual ? "CONFIRMACION_MANUAL" :
                    coincidenciaSinSufijoHd ? "NOMBRE_SIN_SUFIJO_HD" : "EXACTA",
                reconocimiento = new
                {
                    marcaDetectada = analisis.Marca,
                    modeloDetectado = analisis.Modelo,
                    textoVisible = analisis.TextoVisible
                },
                datosComerciales = oferta is null ? null : new
                {
                    precioPublico = oferta.Contado.PrecioLista,
                    precioPublicoFormateado = oferta.Contado.PrecioListaFormateado,
                    precioContadoFinal = oferta.Contado.PrecioFinal,
                    precioContadoFinalFormateado = oferta.Contado.PrecioFinalFormateado,
                    codigoReferencia = oferta.Modelo.CodigoReferencia,
                    cilindrada = oferta.Modelo.Cilindrada,
                    financiacion = new
                    {
                        tienePromocionVigente = oferta.Credito.TienePromo,
                        tipo = oferta.Credito.Tipo,
                        fechaDesde = oferta.Credito.FechaDesde,
                        fechaHasta = oferta.Credito.FechaHasta,
                        planes = planes.Select(plan => new
                        {
                            codigoPlan = plan.CodigoPlan,
                            cantidadCuotas = plan.CantidadCuotas,
                            importeCuota = plan.ImporteCuota,
                            importeCuotaFormateado = plan.ImporteCuotaFormateado,
                            entregaInicial = plan.EntregaInicial,
                            entregaInicialFormateada = plan.EntregaInicialFormateada
                        }).ToList()
                    }
                },
                validacionComercial = new
                {
                    datosVerificados = oferta is not null,
                    cuotaDeImagenVerificada = false,
                    estado = oferta is null ? "OFERTA_NO_VERIFICADA" : "PENDIENTE_COMPARAR_IMAGEN",
                    advertencia = advertenciaComercial ??
                        "La cuota impresa en la imagen aún no se compara con el catálogo. No publicar sin revisión."
                },
                borradorComercial,
                puedePublicar = false
            }
        });
    }

    #region Validaciones

    private bool ClaveInternaValida()
    {
        var claveEsperada = _configuration["IA:InternalKey"];

        var claveRecibida = Request.Headers[
            "X-TuVendedor-Internal-Key"].FirstOrDefault();

        if (string.IsNullOrWhiteSpace(claveEsperada) ||
            string.IsNullOrWhiteSpace(claveRecibida))
        {
            return false;
        }

        var hashEsperado = SHA256.HashData(
            Encoding.UTF8.GetBytes(claveEsperada));

        var hashRecibido = SHA256.HashData(
            Encoding.UTF8.GetBytes(claveRecibida));

        return CryptographicOperations.FixedTimeEquals(
            hashEsperado,
            hashRecibido);
    }

    private bool NumeroAutorizado(string? numero)
    {
        var numerosPermitidos = (
            _configuration["PanambiSocial:AllowedPhones"] ?? string.Empty)
            .Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries)
            .Select(SoloNumeros)
            .Where(numeroPermitido => numeroPermitido.Length >= 9)
            .ToHashSet();

        return numerosPermitidos.Count > 0 &&
               numerosPermitidos.Contains(SoloNumeros(numero));
    }

    private static bool ModelosValidos(
        List<PanambiSocialModeloEntrada>? modelos)
    {
        if (modelos is null ||
            modelos.Count < 1 ||
            modelos.Count > 20)
        {
            return false;
        }

        return modelos.All(modelo =>
            !string.IsNullOrWhiteSpace(modelo.NombreModelo) &&
            modelo.NombreModelo.Length <= 120 &&
            modelo.ReferenciasFotos is not null &&
            modelo.ReferenciasFotos.Count <= 10);
    }


    private static bool ImagenValida(
        PanambiSocialFotoRequest request)
    {
        var tiposPermitidos = new[]
        {
            "image/jpeg",
            "image/png",
            "image/webp"
        };

        return tiposPermitidos.Contains(request.MediaMimeType) &&
               !string.IsNullOrWhiteSpace(request.MediaBase64) &&
               request.MediaBase64.Length <= 10_000_000;
    }

    #endregion

    #region Utilidades

    private static bool CoincideModelo(
        string? marcaCatalogo,
        string? nombreCatalogo,
        string? marcaDetectada,
        string nombreNormalizado,
        string modeloNormalizado)
    {
        var marca = Normalizar(marcaCatalogo);
        var nombre = Normalizar(nombreCatalogo);
        var marcaImagen = Normalizar(marcaDetectada);

        if (string.IsNullOrEmpty(nombre) || string.IsNullOrEmpty(modeloNormalizado))
            return false;

        // Si Ollama leyó la marca, nunca cruzar con otra marca.
        if (!string.IsNullOrEmpty(marcaImagen) && marca != marcaImagen)
            return false;

        // Coincidencia estricta por nombre de modelo, tanto si el catálogo
        // guarda solo "BLITZ 110 DLX" como si guarda "KENTON BLITZ 110 DLX".
        return nombre == modeloNormalizado ||
               (!string.IsNullOrEmpty(marca) && nombre == marca + modeloNormalizado) ||
               Normalizar($"{marcaCatalogo} {nombreCatalogo}") == nombreNormalizado;
    }

    private static bool CoincideModeloSinSufijoHd(
        string? marcaCatalogo,
        string? nombreCatalogo,
        string? marcaDetectada,
        string modeloNormalizado)
    {
        var marca = Normalizar(marcaCatalogo);
        var marcaImagen = Normalizar(marcaDetectada);
        var nombre = Normalizar(nombreCatalogo);

        if (string.IsNullOrEmpty(marcaImagen) || marcaImagen != marca ||
            string.IsNullOrEmpty(modeloNormalizado))
            return false;

        // Soporta que el nombre del catalogo incluya la marca al principio.
        if (nombre.StartsWith(marca, StringComparison.Ordinal))
            nombre = nombre[marca.Length..];

        // Solo se permite una diferencia conocida: sufijo HD en catalogo.
        // Por ejemplo TRANSPORTER150HD -> TRANSPORTER150.
        // No iguala TRANSPORTER150 con TRANSPORTER160/180/210.
        if (!nombre.EndsWith("HD", StringComparison.Ordinal))
            return false;

        var nombreSinHd = nombre[..^2];
        return nombreSinHd == modeloNormalizado;
    }

    private static string Normalizar(string? texto)
    {
        var textoNormalizado = (texto ?? string.Empty)
            .Normalize(NormalizationForm.FormD);

        var caracteres = textoNormalizado
            .Where(caracter =>
                CharUnicodeInfo.GetUnicodeCategory(caracter) !=
                UnicodeCategory.NonSpacingMark)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToUpperInvariant)
            .ToArray();

        return new string(caracteres);
    }

    private static string SoloNumeros(string? valor)
    {
        var numeros = (valor ?? string.Empty)
            .Where(char.IsDigit)
            .ToArray();

        return new string(numeros);
    }

    #endregion
}
