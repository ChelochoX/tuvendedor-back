using System.Text.Json;
using System.Text.RegularExpressions;

namespace tuvendedorback.Services;

// Contrato técnico: los textos, opciones y transiciones se publican desde el editor.
public sealed class FlujoInmobiliario
{
    public const string Codigo = "INMOBILIARIA_FLUJO";
    public const string Prefijo = "INM:";
    public string Inicio { get; set; } = "";
    public string Inactivo { get; set; } = "";
    public List<Nodo> Nodos { get; set; } = new();
    public sealed class Nodo
    {
        public string Id { get; set; } = "";
        public string Titulo { get; set; } = "";
        public string Mensaje { get; set; } = "";
        public string Invalido { get; set; } = "";
        public string Accion { get; set; } = "";
        public string Siguiente { get; set; } = "";
        public string SinDato { get; set; } = "";
        public List<Opcion> Opciones { get; set; } = new();
    }
    public sealed class Opcion
    {
        public string Texto { get; set; } = "";
        public string Destino { get; set; } = "";
        public string Alias { get; set; } = "";
    }
    private static readonly HashSet<string> Acciones = new() { "MENU", "PRECIO", "MEDIDAS", "UBICACION", "FOTOS", "CAPTURAR", "HUMANO", "FIN" };
    private static readonly HashSet<string> Variables = new() { "NOMBRE", "PRECIO", "MEDIDAS", "UBICACION", "URL", "PREFERENCIA" };
    public static bool TryParse(string? json, out FlujoInmobiliario flujo, out string error)
    {
        flujo = new(); error = "Configuración inmobiliaria inválida.";
        try
        {
            var f = JsonSerializer.Deserialize<FlujoInmobiliario>(json ?? "", new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (f == null || f.Nodos == null || f.Nodos.Count < 1 || f.Nodos.Count > 40) return false;
            bool TextoValido(string t) => !string.IsNullOrWhiteSpace(t) && t.Length <= 1000 && Regex.Matches(t, @"\{([^{}]+)\}").Cast<Match>().All(m => Variables.Contains(m.Groups[1].Value));
            if (!TextoValido(f.Inactivo)) { error = "Configurá el mensaje de propiedad inactiva."; return false; }
            var ids = new HashSet<string>();
            foreach (var n in f.Nodos)
                if (n == null || n.Id == null || !Regex.IsMatch(n.Id, "^[a-zA-Z0-9_]{1,12}$") || !ids.Add(n.Id)) { error = "Identificadores de etapas inválidos o repetidos."; return false; }
            if (!ids.Contains(f.Inicio)) { error = "Seleccioná una etapa inicial válida."; return false; }
            foreach (var n in f.Nodos)
            {
                error = $"Revisá la etapa {n.Titulo} ({n.Id}).";
                if (string.IsNullOrWhiteSpace(n.Titulo) || !Acciones.Contains(n.Accion) || !TextoValido(n.Mensaje) || n.Opciones == null || n.Opciones.Count > 9) return false;
                if (n.Accion is "PRECIO" or "MEDIDAS" or "UBICACION" or "FOTOS")
                    if (!TextoValido(n.SinDato)) return false;
                if (n.Accion is "HUMANO" or "FIN") { if (n.Opciones.Count != 0) return false; }
                else if (n.Accion == "CAPTURAR") { if (!ids.Contains(n.Siguiente) || !TextoValido(n.Invalido) || f.Nodos.First(x=>x.Id==n.Siguiente).Accion != "HUMANO") return false; }
                else if (n.Opciones.Count == 0 || !TextoValido(n.Invalido)) return false;
                foreach (var o in n.Opciones)
                    if (o == null || string.IsNullOrWhiteSpace(o.Texto) || o.Texto.Length > 160 || o.Texto.Contains('\n') || !ids.Contains(o.Destino) || o.Alias == null || o.Alias.Length > 1000) return false;
            }
            flujo = f; error = ""; return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NullReferenceException) { return false; }
    }
}
