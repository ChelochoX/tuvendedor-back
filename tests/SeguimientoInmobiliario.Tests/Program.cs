using tuvendedorback.Services;

var nodo = new FlujoInmobiliario.Nodo { Id = "precio", Titulo = "Precio", Accion = "PRECIO", Opciones = new() {
    new() { Texto = "Visitar", Destino = "visita" }, new() { Texto = "Volver", Destino = "precio" }
} };
var flujo = new FlujoInmobiliario { Inicio = "precio", Nodos = new() { nodo, new() { Id="visita", Accion="CAPTURAR" } } };
var config = new ConfiguracionSeguimientoInmobiliario { Activo = true, Modo = "SIMULACION", VersionFlujo = 1, FechaDesde = new(2026,12,8),
    Etapas = new() { "precio" }, Reglas = new() {
        new() { DemoraValor=1, DemoraUnidad="HORA", Mensaje="¿Seguís interesado en {propiedad}?" },
        new() { DemoraValor=2, DemoraUnidad="DIA", Mensaje="{propiedad}", IncluirOpciones=false }
    }, FrasesExcluir = "todavía estoy pensando\nno gracias" };
var candidato = new CandidatoSeguimientoInmobiliario { IdPublicacion=12, Propiedad="Terreno", PasoActual="INM:1:precio", Telefono="595981234567", Identificador="595981234567", UltimoTextoIA="Precio", MensajeCliente="Precio", FechaIA=new(2026,12,8,10,0,0) };
void Verificar(bool condicion,string nombre) { if (!condicion) throw new Exception(nombre); Console.WriteLine("OK " + nombre); }
Verificar(ReglasSeguimientoInmobiliario.Validar(config,flujo,1)==null,"configuración válida");
config.Modo = "REAL"; config.DesdeReal = new(2026,12,10);
Verificar(ReglasSeguimientoInmobiliario.Validar(config,flujo,1)!=null,"históricos bloqueados por defecto");
config.IncluirHistoricos = true;
Verificar(ReglasSeguimientoInmobiliario.Validar(config,flujo,1)==null,"históricos autorizados desde fecha seleccionada");
config.DesdeReal = null;
Verificar(ReglasSeguimientoInmobiliario.Validar(config,flujo,1)!=null,"activación real sigue requerida");
config.IncluirHistoricos = false; config.Modo = "SIMULACION";
Verificar(ReglasSeguimientoInmobiliario.Validar(config,flujo,2)!=null,"versión de flujo distinta bloqueada");
Verificar(!ReglasSeguimientoInmobiliario.EtapaPermitida(flujo.Nodos[1]),"captura de visita excluida");
var primero=ReglasSeguimientoInmobiliario.Planificar(config,flujo,candidato)!;
Verificar(primero.Mensaje=="¿Seguís interesado en Terreno?\n\n1. Visitar\n2. Volver" && primero.ProgramadoPara==candidato.FechaIA.AddHours(1),"primer mensaje y numeración de la etapa exacta");
candidato.Enviados=1;candidato.UltimoEnvio=new(2026,12,8,11,0,0);
var segundo=ReglasSeguimientoInmobiliario.Planificar(config,flujo,candidato)!;
Verificar(segundo.Orden==2 && segundo.Mensaje=="Terreno" && segundo.ProgramadoPara==candidato.UltimoEnvio.Value.AddDays(2),"siguiente paso desde envío anterior");
candidato.MensajeCliente="No, todavía estoy pensando";
Verificar(ReglasSeguimientoInmobiliario.Planificar(config,flujo,candidato)==null,"frase de suspensión configurable");
candidato.MensajeCliente="No me escribas más";
Verificar(ReglasSeguimientoInmobiliario.Planificar(config,flujo,candidato)==null,"baja explícita");
candidato.MensajeCliente="Precio"; candidato.PasoActual="INM:2:precio";
Verificar(ReglasSeguimientoInmobiliario.Planificar(config,flujo,candidato)==null,"menú antiguo/nueva versión no se mezcla");
config.Reglas[0].Mensaje="1. Visitar";
Verificar(ReglasSeguimientoInmobiliario.Validar(config,flujo,1)!=null,"numeración manual rechazada");
config.Reglas[0].Mensaje="{ubicacion}";
Verificar(ReglasSeguimientoInmobiliario.Render(config.Reglas[0],nodo,candidato)==null,"dato faltante no se inventa");
Console.WriteLine("Pruebas de reglas inmobiliarias finalizadas.");
