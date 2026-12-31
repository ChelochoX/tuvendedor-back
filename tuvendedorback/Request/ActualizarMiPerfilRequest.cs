using FluentValidation;

namespace tuvendedorback.Request;

public class ActualizarMiPerfilRequest
{
    public string? NombreUsuario { get; set; }
    public string? Telefono { get; set; }
    public string? Ciudad { get; set; }
    public string? Direccion { get; set; }

    public string? NombreNegocio { get; set; }
    public string? Ruc { get; set; }
    public string? Rubro { get; set; }

    public IFormFile? Foto { get; set; }
    public bool QuitarFoto { get; set; }
}

public class ActualizarMiPerfilRequestValidator : AbstractValidator<ActualizarMiPerfilRequest>
{
    public const long MaximoFotoBytes = 5 * 1024 * 1024;

    // Los largos coinciden con database/perfil-usuario/01_verificar.sql.
    public ActualizarMiPerfilRequestValidator()
    {
        RuleFor(x => x.NombreUsuario)
            .NotEmpty().WithMessage("El nombre es obligatorio.")
            .MaximumLength(100).WithMessage("El nombre no puede tener más de 100 caracteres.");

        RuleFor(x => x.Telefono)
            .MaximumLength(20).WithMessage("El teléfono no puede tener más de 20 caracteres.")
            .Must(x => x!.Count(char.IsDigit) >= 6).WithMessage("El teléfono está incompleto.")
            .When(x => !string.IsNullOrWhiteSpace(x.Telefono));

        RuleFor(x => x.Ciudad)
            .MaximumLength(100).WithMessage("La ciudad no puede tener más de 100 caracteres.");

        RuleFor(x => x.Direccion)
            .MaximumLength(200).WithMessage("La dirección no puede tener más de 200 caracteres.");

        RuleFor(x => x.NombreNegocio)
            .MaximumLength(100).WithMessage("El nombre del negocio no puede tener más de 100 caracteres.");

        RuleFor(x => x.Ruc)
            .MaximumLength(20).WithMessage("El RUC no puede tener más de 20 caracteres.");

        RuleFor(x => x.Rubro)
            .MaximumLength(100).WithMessage("El rubro no puede tener más de 100 caracteres.");

        RuleFor(x => x.Foto)
            .Must(x => x!.Length <= MaximoFotoBytes).WithMessage("La foto no puede pesar más de 5 MB.")
            .Must(x => x!.ContentType is "image/jpeg" or "image/png" or "image/webp")
            .WithMessage("La foto tiene que ser JPG, PNG o WebP.")
            .When(x => x.Foto != null);
    }
}
