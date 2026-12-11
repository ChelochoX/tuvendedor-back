using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace tuvendedorback.Services;

// Configuración comercial separada. No contiene textos de atención predeterminados.
public sealed class ConfiguracionSeguimientoInmobiliario
{
    public bool Activo { get; set; }
    public string Modo { get; set; } = "SIMULACION";
    public DateTime? FechaDesde { get; set; }
    public DateTime? DesdeReal { get; set; }
    public bool IncluirHistoricos { get; set; }
    public bool IncluirMenuAnterior { get; set; }
    public string HoraInicio { get; set; } = "09:00";
    public string HoraFin { get; set; } = "19:00";
    public int SeparacionMinutos { get; set; } = 5;
    public string NumerosPrueba { get; set; } = "";
    public int VersionFlujo { get; set; }
    public List<string> Etapas { get; set; } = new();
    public string FrasesExcluir { get; set; } = "";
    public List<ReglaSeguimientoInmobiliario> Reglas { get; set; } = new();
}

public sealed class ReglaSeguimientoInmobiliario
{
    public bool Activo { get; set; } = true;
    public int DemoraValor { get; set; } = 1;
    public string DemoraUnidad { get; set; } = "DIA";
    public string Mensaje { get; set; } = "";
    public bool IncluirOpciones { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore]
    public int Minutos => DemoraUnidad switch { "MINUTO" => DemoraValor, "HORA" => DemoraValor * 60, "DIA" => DemoraValor * 1440, _ => 0 };
}

public static class ReglasSeguimientoInmobiliario
{
    public const string MenuAnterior = "MARKETPLACE_MENU";
    public static bool AdmiteMenuAnterior(ConfiguracionSeguimientoInmobiliario c) =>
        c.IncluirMenuAnterior && (c.Modo is "SIMULACION" or "PRUEBA" || (c.Modo == "REAL" && c.IncluirHistoricos));
    public static readonly string[] Variables = { "propiedad", "ubicacion", "url", "cliente" };
    public static bool EtapaPermitida(FlujoInmobiliario.Nodo n) =>
        (n.Accion is "MENU" or "PRECIO" or "MEDIDAS" or "UBICACION" or "FOTOS") && n.Opciones.Count > 0;
    public static string[] Lineas(string? s) => (s ?? "").Split(new[] { '\r', '\n', ',' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    public static string[] Numeros(ConfiguracionSeguimientoInmobiliario c) => Lineas(c.NumerosPrueba).Distinct().ToArray();
    public static bool HoraValida(string? s, out TimeSpan hora) => TimeSpan.TryParseExact(s, @"hh\:mm", CultureInfo.InvariantCulture, out hora);
    public static string? Validar(ConfiguracionSeguimientoInmobiliario? c, FlujoInmobiliario? flujo, int versionFlujo)
    {
        if (c == null) return "Falta la configuración.";
        if (c.Modo is not ("SIMULACION" or "PRUEBA" or "REAL")) return "Modo de envío inválido.";
        if (!HoraValida(c.HoraInicio, out var desde) || !HoraValida(c.HoraFin, out var hasta) || desde >= hasta)
            return "Seleccioná un horario de inicio anterior al de fin.";
        if (c.SeparacionMinutos is < 1 or > 1440) return "La separación debe estar entre 1 y 1440 minutos.";
        if (c.Etapas == null || c.Reglas == null || c.NumerosPrueba == null || c.FrasesExcluir == null || c.FrasesExcluir.Length > 4000 || c.NumerosPrueba.Length > 1000)
            return "Revisá las etapas, reglas y exclusiones.";
        if (c.Reglas.Count > 10 || c.Reglas.Any(r => r == null)) return "Se admiten hasta 10 pasos.";
        if (c.Etapas.Count > 40 || c.Etapas.Any(string.IsNullOrWhiteSpace) || c.Etapas.Distinct().Count() != c.Etapas.Count)
            return "Las etapas deben ser válidas y no repetirse.";
        // Es posible apagar la automatización incluso si se publicó otro flujo.
        if (c.Activo || c.Etapas.Count > 0)
        {
            if (flujo == null || c.VersionFlujo != versionFlujo) return "El flujo inmobiliario publicado cambió. Actualizá y seleccioná las etapas nuevamente.";
            if (c.Etapas.Any(id => !flujo.Nodos.Any(n => n.Id == id && EtapaPermitida(n)))) return "Una etapa seleccionada ya no admite seguimiento.";
        }
        if (c.Activo && (c.Etapas.Count == 0 || !c.Reglas.Any(r => r.Activo) || !c.FechaDesde.HasValue))
            return "Seleccioná las etapas, la fecha de elegibilidad y al menos un paso activo.";
        if (c.Modo == "PRUEBA" && c.Activo && (Numeros(c).Length == 0 || Numeros(c).Length > 20 || Numeros(c).Any(n => !Regex.IsMatch(n, @"^5959\d{8}$"))))
            return "Ingresá hasta 20 celulares de prueba autorizados, en formato 5959XXXXXXXX.";
        if (c.Modo == "REAL" && c.Activo && (!c.DesdeReal.HasValue || (!c.IncluirHistoricos && c.FechaDesde < c.DesdeReal))) return "La fecha de elegibilidad real no puede ser anterior a la activación.";
        foreach (var r in c.Reglas)
        {
            if (r.DemoraUnidad is not ("MINUTO" or "HORA" or "DIA") || r.DemoraValor < 1 || r.DemoraValor > 43200 || r.Minutos > 43200)
                return "Cada demora debe estar entre 1 minuto y 30 días.";
            if (r.Mensaje == null || r.Mensaje.Length > 850 || (r.Activo && string.IsNullOrWhiteSpace(r.Mensaje))) return "Completá los mensajes activos (máximo 850 caracteres).";
            if (Regex.IsMatch(r.Mensaje, @"(?m)^\s*(?:\d{1,2}\s*[.)\-:]|[0-9]\uFE0F?\u20E3)"))
                return "No escribas numeraciones manuales: las opciones se toman de la etapa activa del flujo.";
            var limpio = Regex.Replace(r.Mensaje, @"\{([^{}]+)\}", m => Variables.Contains(m.Groups[1].Value) ? "" : "{");
            if (limpio.Contains('{') || limpio.Contains('}')) return "Usá únicamente las variables disponibles.";
        }
        return null;
    }
    public static bool EnHorario(ConfiguracionSeguimientoInmobiliario c, DateTime utc)
    {
        // Paraguay; nunca depender de la zona horaria del contenedor/SQL Server.
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById("America/Asuncion"); }
        catch (TimeZoneNotFoundException) { zona = TimeZoneInfo.FindSystemTimeZoneById("Paraguay Standard Time"); }
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zona).TimeOfDay;
        return HoraValida(c.HoraInicio, out var desde) && HoraValida(c.HoraFin, out var hasta) && local >= desde && local < hasta;
    }
    public static string Normalizar(string? s)
    {
        var texto = (s ?? "").Normalize(NormalizationForm.FormD);
        var limpio = new string(texto.Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
        return Regex.Replace(limpio.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
    }
    public static bool Excluido(string? mensaje, string? frases)
    {
        var decision = tuvendedorback.Helpers.PoliticaSeguimientoCliente.Evaluar(mensaje);
        if (decision.NoContactar || decision.Desiste || decision.PausaIndefinida || decision.PausaValor.HasValue) return true;
        var texto = Normalizar(mensaje);
        return (frases ?? "").Split('\n').Select(Normalizar).Any(f => f.Length > 0 && (" " + texto + " ").Contains(" " + f + " ", StringComparison.Ordinal));
    }
    public static string? Render(ReglaSeguimientoInmobiliario r, FlujoInmobiliario.Nodo nodo, CandidatoSeguimientoInmobiliario c)
    {
        var datos = new Dictionary<string,string> { ["propiedad"] = c.Propiedad, ["ubicacion"] = c.Ubicacion ?? "", ["url"] = $"https://www.tuvendedor.com.py/share/producto/{c.IdPublicacion}", ["cliente"] = c.Cliente ?? "" };
        var faltante = false;
        var mensaje = Regex.Replace(r.Mensaje, @"\{([^{}]+)\}", m => {
            if (!datos.TryGetValue(m.Groups[1].Value, out var dato) || string.IsNullOrWhiteSpace(dato)) { faltante = true; return ""; }
            return dato;
        }).Trim();
        if (faltante) return null;
        if (r.IncluirOpciones && c.PasoActual != MenuAnterior) mensaje += "\n\n" + string.Join("\n", nodo.Opciones.Select((o,i) => $"{i+1}. {o.Texto}"));
        return mensaje.Length is > 0 and <= 1000 ? mensaje : null;
    }
    public static PlanSeguimientoInmobiliario? Planificar(ConfiguracionSeguimientoInmobiliario config, FlujoInmobiliario flujo, CandidatoSeguimientoInmobiliario c)
    {
        var legado = c.PasoActual == MenuAnterior;
        var partes = c.PasoActual.Split(':');
        if (string.IsNullOrWhiteSpace(c.Propiedad) || string.IsNullOrWhiteSpace(c.Identificador) || string.IsNullOrWhiteSpace(c.UltimoTextoEnviado ?? c.UltimoTextoIA) ||
            Excluido(c.MensajeCliente, config.FrasesExcluir)) return null;
        // El menú anterior no es compatible con los números del nuevo flujo.
        // No alterar el contexto: enviar texto sin opciones y permitir que el
        // cliente reingrese por el enlace de la publicación si está configurado.
        string etapa;
        if (legado)
        {
            if (!AdmiteMenuAnterior(config) || !config.Etapas.Contains(flujo.Inicio) ||
                Normalizar(c.MensajeCliente) == "5") return null; // visita en el menú anterior
            etapa = flujo.Inicio;
        }
        else
        {
            if (partes.Length != 3 || partes[0] != "INM" || !int.TryParse(partes[1], out var version) || version != config.VersionFlujo || !config.Etapas.Contains(partes[2])) return null;
            etapa = partes[2];
        }
        var nodo = flujo.Nodos.FirstOrDefault(n => n.Id == etapa);
        if (nodo == null || !EtapaPermitida(nodo) || (legado && nodo.Accion != "MENU")) return null;
        var reglas = config.Reglas.Select((r,i) => (Regla:r, Orden:i+1)).Where(x => x.Regla.Activo).ToArray();
        if (c.Enviados < 0 || c.Enviados >= reglas.Length || (c.Enviados > 0 && !c.UltimoEnvio.HasValue)) return null;
        var siguiente = reglas[c.Enviados];
        var texto = ReglasSeguimientoInmobiliario.Render(siguiente.Regla, nodo, c);
        if (texto == null) return null;
        var programado = (c.UltimoEnvio ?? c.FechaIA).AddMinutes(siguiente.Regla.Minutos);
        return new(c, legado ? MenuAnterior : nodo.Id, siguiente.Orden, texto, programado);
    }
}

public sealed class CandidatoSeguimientoInmobiliario
{
    public int IdInteresado { get; set; }
    public int IdConversacion { get; set; }
    public int IdPublicacion { get; set; }
    public long IdMensajeCliente { get; set; }
    public long IdMensajeIA { get; set; }
    public string Telefono { get; set; } = "";
    public string Identificador { get; set; } = "";
    public string UltimoTextoIA { get; set; } = "";
    public string? UltimoTextoEnviado { get; set; }
    public string Cliente { get; set; } = "";
    public string Propiedad { get; set; } = "";
    public string? Ubicacion { get; set; }
    public string PasoActual { get; set; } = "";
    public string MensajeCliente { get; set; } = "";
    public DateTime FechaCliente { get; set; }
    public DateTime FechaIA { get; set; }
    public int Enviados { get; set; }
    public DateTime? UltimoEnvio { get; set; }
}

public sealed class EnvioSeguimientoInmobiliario
{
    public long Id { get; set; }
    public int IdConversacion { get; set; }
    public int IdPublicacion { get; set; }
    public string Telefono { get; set; } = "";
    public string Propiedad { get; set; } = "";
    public string Etapa { get; set; } = "";
    public int Orden { get; set; }
    public string Mensaje { get; set; } = "";
    public string Estado { get; set; } = "";
    public string Modo { get; set; } = "";
    public DateTime FechaProgramada { get; set; }
    public DateTime FechaIntento { get; set; }
    public DateTime? FechaEnvio { get; set; }
    public string? Error { get; set; }
}

public sealed record PlanSeguimientoInmobiliario(CandidatoSeguimientoInmobiliario Candidato, string Etapa, int Orden, string Mensaje, DateTime ProgramadoPara);
