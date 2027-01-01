namespace tuvendedorback.DTOs;

/// <summary>Datos que el usuario ve y edita en "Mi perfil".</summary>
public class MiPerfilUsuarioDto
{
    public int IdUsuario { get; set; }
    public string? NombreUsuario { get; set; }

    // Solo lectura: identifican la cuenta para iniciar sesión.
    public string? UsuarioLogin { get; set; }
    public string? Email { get; set; }

    public string? FotoPerfil { get; set; }
    public string? Telefono { get; set; }
    public string? Ciudad { get; set; }
    public string? Direccion { get; set; }

    // Solo si el usuario tiene registro en dbo.Vendedores.
    public bool EsVendedor { get; set; }
    public string? NombreNegocio { get; set; }
    public string? Ruc { get; set; }
    public string? Rubro { get; set; }
}
