using System.Net.Http.Json;
using System.Text.Json;

namespace tuvendedorback.Services;

// No comparte la ruta, el archivo de deduplicación ni el cliente de envío de motos.
public sealed class SeguimientoInmobiliarioSender
{
    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    public SeguimientoInmobiliarioSender(HttpClient http, IConfiguration config) { _http = http; _config = config; }
    public sealed record Resultado(bool Enviado, bool Cancelado, string? MessageId, string? Error);
    public async Task<Resultado> Enviar(long id, CandidatoSeguimientoInmobiliario c, string mensaje, CancellationToken ct)
    {
        var url = (_config["WhatsApp:BridgeUrl"] ?? _config["WHATSAPP_BRIDGE_URL"] ?? "http://tuvendedor_wa:3100").TrimEnd('/');
        var key = _config["TUVENDEDOR_INTERNAL_KEY"] ?? _config["WhatsApp:InternalKey"];
        if (string.IsNullOrWhiteSpace(key)) return new(false, true, null, "No se configuró la autenticación del bridge.");
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{url}/crm/enviar-seguimiento-inmobiliario");
        req.Headers.Add("X-TuVendedor-Internal-Key", key);
        req.Content = JsonContent.Create(new { idEnvio = id, telefono = c.Telefono, identificador = c.Identificador,
            esperado = c.UltimoTextoEnviado ?? c.UltimoTextoIA, mensaje });
        using var res = await _http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        bool Flag(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        string? Texto(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (res.IsSuccessStatusCode && Flag("success")) return new(true, false, Texto("messageId"), null);
        return new(false, Flag("noEnviado"), null, Texto("message") ?? $"Bridge HTTP {(int)res.StatusCode}; envío no confirmado.");
    }
}
