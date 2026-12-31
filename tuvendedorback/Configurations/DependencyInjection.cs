using tuvendedorback.Prospeccion;
using Microsoft.AspNetCore.Identity;
using tuvendedorback.ERP.ERPRepositories;
using tuvendedorback.ERP.ERPRepositories.Interfaces;
using tuvendedorback.ERP.ERPServices;
using tuvendedorback.ERP.ERPServices.Interfaces;
using tuvendedorback.Repositories;
using tuvendedorback.Repositories.Interfaces;
using tuvendedorback.Services;
using tuvendedorback.Services.Interfaces;
using tuvendedorback.Services.Storage;

namespace tuvendedorback.Configurations;

public static class DependencyInjection
{
    public static IServiceCollection AddRepositories(this IServiceCollection services)
    {
        // Marketplace
        services.AddScoped<IUsuariosRepository, UsuariosRepository>();
        services.AddScoped<IPerfilUsuarioRepository, PerfilUsuarioRepository>();
        services.AddScoped<IPermisosRepository, PermisosRepository>();
        services.AddScoped<IPublicacionRepository, PublicacionRepository>();
        services.AddScoped<IClientesRepository, ClientesRepository>();
        services.AddScoped<IPrecioProductoRepository, PrecioProductoRepository>();
        services.AddScoped<IMarcaRepository, MarcaRepository>();
        services.AddScoped<IModeloProductoRepository, ModeloProductoRepository>();
        services.AddScoped<IPerfilVendedorRepository, PerfilVendedorRepository>();
        services.AddScoped<ICompartirRepository, CompartirRepository>();
        services.AddScoped<ISolicitudVisitaRepository, SolicitudVisitaRepository>();
        services.AddScoped<IPublicacionInteraccionRepository, PublicacionInteraccionRepository>();
        services.AddScoped<IServicioPremiumRepository, ServicioPremiumRepository>();
        services.AddScoped<IBannerPublicitarioRepository, BannerPublicitarioRepository>();
        services.AddScoped<IComercialDashboardRepository, ComercialDashboardRepository>();

        // ERP
        services.AddScoped<IERPClienteRepository, ERPClienteRepository>();

        //IA
        services.AddScoped<IMotoOfertaRepository, MotoOfertaRepository>();
        services.AddScoped<IIAConversacionRepository, IAConversacionRepository>();
        services.AddScoped<PanambiPromptsEditorRepository>();
        services.AddScoped<PanambiEnlacePendienteRepository>();
        services.AddScoped<ISolicitudMotoRepository, SolicitudMotoRepository>();
        services.AddScoped<ICreditoMotoGestionRepository, CreditoMotoGestionRepository>();
        services.AddScoped<IDescuentoContadoMotoRepository, DescuentoContadoMotoRepository>();
        services.AddScoped<IContadoMotoGestionRepository, ContadoMotoGestionRepository>();
        services.AddScoped<ISeguimientoWhatsappRepository, SeguimientoWhatsappRepository>();
        services.AddScoped<SeguimientoInmobiliarioRepository>();

        services.AddScoped<ProspeccionRepository>();

        return services;
    }

    public static IServiceCollection AddServices(this IServiceCollection services)
    {
        // Marketplace
        services.AddScoped<IUsuarioService, UsuarioService>();
        services.AddScoped<IPerfilUsuarioService, PerfilUsuarioService>();
        services.AddScoped<IPermisosService, PermisosService>();
        services.AddScoped<IPasswordHasher<string>, PasswordHasher<string>>();
        services.AddScoped<IPublicacionService, PublicacionService>();

        // Storage activo: Cloudflare R2
        services.AddScoped<IImageStorageService, R2ImageStorageService>();
        services.AddScoped<IBannerImageStorageService, R2BannerImageStorageService>();

        services.AddScoped<IClientesService, ClientesService>();
        services.AddScoped<IPrecioProductoService, PrecioProductoService>();
        services.AddScoped<IMarcaService, MarcaService>();
        services.AddScoped<IModeloProductoService, ModeloProductoService>();
        services.AddScoped<IPerfilVendedorService, PerfilVendedorService>();
        services.AddScoped<ICompartirService, CompartirService>();
        services.AddScoped<ISolicitudVisitaService, SolicitudVisitaService>();
        services.AddScoped<IWhatsAppNotificationService, WhatsAppNotificationService>();
        services.AddScoped<IPublicacionInteraccionService, PublicacionInteraccionService>();
        services.AddScoped<IServicioPremiumService, ServicioPremiumService>();
        services.AddHostedService<PremiumVencimientosBackgroundService>();
        services.AddScoped<IBannerPublicitarioService, BannerPublicitarioService>();
        services.AddScoped<IComercialDashboardService, ComercialDashboardService>();

        // ERP
        services.AddScoped<IERPClienteService, ERPClienteService>();

        //IA
        services.AddScoped<IMotoOfertaService, MotoOfertaService>();
        services.AddScoped<IMotoConversacionService, MotoConversacionService>();
        services.AddScoped<PanambiSocialBorradorService>();
        services.AddHttpClient<PanambiMetaPublishingService>();
        services.AddHttpClient<IOllamaService, OllamaService>();
        services.AddScoped<ISolicitudMotoService, SolicitudMotoService>();
        services.AddScoped<ICreditoMotoGestionService, CreditoMotoGestionService>();
        services.AddScoped<IDescuentoContadoMotoService, DescuentoContadoMotoService>();
        services.AddScoped<IContadoMotoGestionService, ContadoMotoGestionService>();
        services.AddScoped<ICreditoMotoPdfService, CreditoMotoPdfService>();
        services.AddScoped<ISeguimientoWhatsappService, SeguimientoWhatsappService>();
        services.AddHttpClient<ISeguimientoWhatsappSender, SeguimientoWhatsappSender>();
        services.AddHttpClient<tuvendedorback.Controllers.CanalesWhatsappController>();
        services.AddHostedService<SeguimientoWhatsappBackgroundService>();
        services.AddScoped<SeguimientoInmobiliarioService>();
        services.AddHttpClient<SeguimientoInmobiliarioSender>(client => client.Timeout = TimeSpan.FromSeconds(45));
        services.AddHostedService<SeguimientoInmobiliarioBackgroundService>();

        services.AddHttpClient<GoogleProspeccionReader>();
        services.AddScoped<ProspeccionService>();
        services.AddSingleton<ProspeccionSyncCoordinator>();
        services.AddHostedService<ProspeccionSyncWorker>();
        services.AddHostedService<ProspeccionBackgroundService>();

        return services;
    }
}
