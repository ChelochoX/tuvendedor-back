using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using tuvendedorback.DTOs;

namespace tuvendedorback.Services;

// Solo construye borradores: no llama a Meta, no modifica precios ni publica.
public static class PanambiSocialCopyService
{
    public sealed class Borrador
    {
        public string Titulo { get; set; } = string.Empty;
        public string Mensaje { get; set; } = string.Empty;
        public string CuotaTexto { get; set; } = string.Empty;
        public string LlamadoAccion { get; set; } = string.Empty;
        public List<string> Hashtags { get; set; } = new();
        public string TextoCompleto { get; set; } = string.Empty;
        // WhatsApp acepta *negrita*; las redes reciben TextoCompleto sin asteriscos.
        public string TextoWhatsApp { get; set; } = string.Empty;
        public string? UrlWhatsApp { get; set; }
        public string? UrlProducto { get; set; }
        public string Estado { get; set; } = "PENDIENTE_APROBACION";
        public bool PuedePublicar { get; set; } = false;
    }

    // Datos comerciales: SIEMPRE del catálogo, no del texto impreso en el flyer.
    // Esta clase únicamente redacta. No autoriza ni ejecuta publicaciones.
    public static Borrador? Generar(int idModelo, MotoOfertaDto? oferta, string? numeroWhatsapp, string? urlSitio, int? plantillaIndice = null)
    {
        if (oferta is null) return null;
        var nombre = string.Join(" ", new[] { oferta.Modelo?.Marca, oferta.Modelo?.Nombre }
            .Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        if (string.IsNullOrWhiteSpace(nombre)) return null;

        var planes = oferta.Credito?.Planes?
            .Where(p => p.CantidadCuotas > 0 && p.ImporteCuota > 0 && p.EntregaInicial >= 0)
            .OrderBy(p => p.ImporteCuota)
            .ThenBy(p => p.EntregaInicial)
            .ToList() ?? new List<MotoPlanOfertaDto>();
        var plan = planes.FirstOrDefault();
        var contado = oferta.Contado?.PrecioFinal;
        var tieneContado = contado.HasValue && contado.Value > 0;
        if (plan is null && !tieneContado) return null;

        // Diez plantillas comerciales originales proporcionadas por el negocio.
        // El bridge envía un índice diferente por flyer, con inicio aleatorio
        // por lote. Sin índice, elegimos una variante aleatoria en el servidor.
        int indice = plantillaIndice is >= 0 and < 10
            ? plantillaIndice.Value
            : System.Security.Cryptography.RandomNumberGenerator.GetInt32(10);
        var titulos = new[] {
            "🔥🏍️ ¡TU PRÓXIMA {MODELO} TE ESTÁ ESPERANDO! 🔥",
            "🚦💥 ¡MENOS ESPERA, MÁS LIBERTAD CON {MODELO}! 🏍️🔥",
            "😎🔥 ¡TU ESTILO MERECE UNA {MODELO}! 🔥🏍️",
            "💪🏍️ ¡TRABAJÁS DURO, TE MERECÉS TU {MODELO}! 🔥",
            "🌆🏍️ ¡LA CIUDAD TE ESPERA CON {MODELO}! 💨🔥",
            "🚨🔥 ¡ESA {MODELO} QUE TANTO QUERÉS PUEDE SER TUYA! 🏍️💥",
            "💼🏍️ ¡TUS PROYECTOS NECESITAN QUE SIGAS AVANZANDO! 🔥",
            "🎁🔥 ¡HAY REGALOS QUE SE RECUERDAN PARA SIEMPRE! 🏍️❤️",
            "🏍️💙 ¡LA EMOCIÓN DE TENER TU PRIMERA MOTO NO SE COMPARA! 🔥",
            "🔥🏁 ¡NUEVOS CAMINOS, NUEVAS HISTORIAS, NUEVA {MODELO}! 🏍️💨"
        };
        var mensajes = new[] {
            "¿Buscás una moto que combine estilo, comodidad y personalidad? 😎💨\n\nConocé la {MODELO} y elegí una opción que vaya con vos. 🌟\n\n✅ Diseños que llaman la atención\n✅ Elegí según tu estilo de vida\n✅ Una alternativa para tu día a día\n\n🚀 ¡Empezá a hacer realidad tu próxima moto!",
            "¿Cansado de esperar transporte o depender de alguien para movilizarte? 😩\n\n¡Pensá en tu propia {MODELO}! 😍\n\n🏍️ Movete a tu ritmo\n⏰ Organizá tus horarios\n💼 Ganá independencia para trabajar o estudiar\n\n💥 ¡La libertad de moverte como querés puede empezar hoy!",
            "Hay motos que te llevan a un lugar… ¡y otras que hacen especial cada recorrido! 💨\n\nConocé la {MODELO} y descubrí una opción con personalidad.\n\n✔️ Presencia y estilo\n✔️ Un nuevo aire a tus recorridos\n✔️ Una alternativa para tus próximos caminos\n\n🏁 ¡Dale un nuevo estilo a tus días!",
            "Cada día te esforzás por alcanzar tus objetivos. ¿Por qué no dar otro paso hacia tu moto propia? 🙌\n\nLa {MODELO} puede formar parte de esa nueva etapa.\n\n🌟 Más independencia\n🏍️ Movilidad para tus actividades\n🔥 Un logro para disfrutar\n\n🎯 ¡Convertí tu esfuerzo en una meta cumplida!",
            "Del trabajo a casa, de una salida con amigos a tus actividades diarias… ¡cada recorrido merece disfrutarse! 😍\n\nConocé la {MODELO} y consultá si encaja en tu rutina.\n\n✅ Movilidad para el día a día\n✅ Un nuevo estilo para tus recorridos\n✅ La emoción de manejar tu propia moto\n\n🚀 ¡Dale un giro a tu manera de movilizarte!",
            "¿Cuántas veces dijiste: «Algún día voy a tener mi propia moto»? 🤔\n\n¡Tal vez llegó el momento de comenzar a buscarla en serio!\n\n🏍️ Conocé la {MODELO}\n💬 Consultá sus condiciones\n🤝 Recibí asesoramiento para decidir\n\n❤️ ¡Los grandes sueños comienzan con una decisión!",
            "Para trabajar, estudiar, emprender o simplemente moverte con mayor independencia… ¡tu propia moto abre nuevas posibilidades! 🚀\n\nDescubrí la {MODELO} y consultá si se adapta a tus necesidades.\n\n✔️ Impulso para tus proyectos\n✔️ Movilidad para tu rutina\n✔️ Un paso hacia mayor independencia\n\n💥 ¡Que nada detenga tus ganas de progresar!",
            "¿Querés sorprender a alguien especial o darte ese gusto que venís postergando? 😍\n\nLa {MODELO} puede ser parte de un momento inolvidable.\n\n🎉 Celebrá tus logros\n❤️ Pensá en alguien especial\n🏍️ Elegí con personalidad\n✨ Convertí un sueño en realidad\n\n💥 ¡Las mejores emociones empiezan con grandes decisiones!",
            "¿Te imaginás salir por primera vez con tu propia {MODELO}? 😍\n\nEsa sensación de independencia y de comenzar una nueva etapa es especial.\n\n🌟 Conocé tus opciones\n💬 Pedí asesoramiento antes de decidir\n🚀 Empezá a construir nuevas experiencias\n\n🎯 Tu primera moto merece una buena elección. ¡Estamos para ayudarte!",
            "Cada camino tiene una historia por descubrir y cada día una nueva oportunidad de avanzar. 🌎✨\n\n¡Que tu próximo destino comience sobre dos ruedas!\n\n🏍️ Descubrí la {MODELO}\n🌟 Pensá en tus próximos recorridos\n💪 Ganá independencia para llegar a tus destinos\n❤️ Disfrutá la satisfacción de tener una moto propia\n\n🔥 ¡Salí a buscar nuevas oportunidades!"
        };
        var llamados = new[] {
            "📲 ¡Consultanos por tu próxima moto!",
            "📲 ¡Escribinos y descubrí tus opciones!",
            "📲 ¡Preguntanos por las condiciones vigentes!",
            "📲 ¡Consultanos y encontrá tu próxima moto!",
            "📲 ¡Conocé más sobre este modelo!",
            "📲 ¡Mandanos un mensaje y hablemos de tu próxima moto!",
            "📲 ¡Escribinos para conocer todos los detalles!",
            "📲 ¡Consultanos por este modelo!",
            "📲 ¡Consultanos sin compromiso!",
            "📲 ¡Escribinos y elegí tu próxima moto!"
        };
        var hashtags = new[] {
            "#Kenton #MotosKenton #TuNuevaMoto #Paraguay #VentasYMas",
            "#KentonParaguay #MotoPropia #LibertadSobreRuedas #VentasYMas",
            "#Kenton #EstiloSobreRuedas #MotosParaguay #VentasYMas",
            "#MiPrimeraMoto #KentonParaguay #MetasCumplidas #VentasYMas",
            "#KentonMotos #VidaEnDosRuedas #MotoNueva #VentasYMas",
            "#QuieroMiKenton #MotoPropia #KentonParaguay #VentasYMas",
            "#Kenton #Emprendedores #Movilidad #MotosEnParaguay #VentasYMas",
            "#KentonParaguay #RegaloEspecial #MotoSonada #VentasYMas",
            "#PrimeraMoto #MiKenton #MotosParaguay #VentasYMas",
            "#KentonMotos #NuevosCaminos #MotosParaguay #VentasYMas"
        };
        // Las plantillas son Kenton: otros fabricantes no deben recibir
        // hashtags de Kenton. No añadimos características del vehículo.
        var esKenton = string.Equals(oferta.Modelo?.Marca?.Trim(), "KENTON", StringComparison.OrdinalIgnoreCase)
            || nombre.StartsWith("KENTON ", StringComparison.OrdinalIgnoreCase);
        var titulo = titulos[indice].Replace("{MODELO}", nombre);
        var mensaje = mensajes[indice].Replace("{MODELO}", nombre);
        var llamado = llamados[indice];
        var etiquetas = esKenton ? hashtags[indice].Split(' ').ToList() : new List<string> {
            Hashtag(oferta.Modelo?.Marca), "#MotoPropia", "#Paraguay", "#VentasYMas"
        };
        if (!esKenton)
        {
            // Textos emocionales genéricos, sin presentar otra marca como Kenton.
            titulo = $"🏍️🔥 ¡Conocé la {nombre} y descubrí nuevos caminos!";
            mensaje = $"¿Buscás tu próxima moto? 😎💨\n\nConocé la {nombre} y pedinos información verificada para elegir con confianza. 🏍️\n\n✅ Una alternativa para tus recorridos\n✅ Una nueva etapa sobre dos ruedas\n\n🚀 ¡Consultanos y da el siguiente paso!";
        }
        var cuota = plan is null ? string.Empty :
            $"💳 {plan.CantidadCuotas} cuotas de Gs. {plan.ImporteCuota.ToString("N0", CultureInfo.GetCultureInfo("es-PY"))}";
        var entrega = plan?.EntregaInicial > 0 ?
            $"Entrega inicial: Gs. {plan.EntregaInicial.ToString("N0", CultureInfo.GetCultureInfo("es-PY"))}" : string.Empty;
        var contadoTexto = tieneContado ?
            $"💰 Precio contado: Gs. {contado!.Value.ToString("N0", CultureInfo.GetCultureInfo("es-PY"))}" : string.Empty;
        // Enlace de consulta directo al bot Panambí, personalizado por modelo.
        // Usar exclusivamente el número público del bot: no redirigir al
        // contacto alternativo ni inventar un destino si la configuración cambia.
        const string telefonoBot = "595982121269";
        var mensajeConsulta = $"Hola, quiero consultar por la {nombre}.";
        var urlWhatsApp = $"https://wa.me/{telefonoBot}?text={Uri.EscapeDataString(mensajeConsulta)}";

        // Solamente las condiciones comerciales verificadas pueden incluirse.
        // El enlace de WhatsApp es un canal de consulta, no otra red social.
        var lineas = new[] {
            titulo, mensaje, cuota, entrega, contadoTexto,
            plan is null ? null : "Financiación sujeta a evaluación y condiciones vigentes.",
            llamado,
            "📞 0991 645 806",
            "📞 0982 121 269",
            $"📲 Consultá directamente por WhatsApp: {urlWhatsApp}",
            string.Join(" ", etiquetas)
        }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();

        string? urlProducto = null;
        // En el chat destacamos título y montos; en el post de Meta no enviamos
        // marcadores de formato propios de WhatsApp.
        var lineasWhatsApp = lineas.Select(linea =>
            linea == titulo || linea == cuota || linea == contadoTexto
                ? $"*{linea}*"
                : linea);

        return new Borrador {
            Titulo = titulo,
            Mensaje = mensaje,
            CuotaTexto = cuota,
            LlamadoAccion = llamado,
            Hashtags = etiquetas,
            TextoCompleto = string.Join("\n\n", lineas),
            TextoWhatsApp = string.Join("\n\n", lineasWhatsApp),
            UrlWhatsApp = urlWhatsApp,
            UrlProducto = urlProducto,
            Estado = "PENDIENTE_APROBACION",
            PuedePublicar = false
        };
    }

    private static string Hashtag(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return "";
        var limpio = new string(texto.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)).ToArray());
        return string.IsNullOrEmpty(limpio) ? "" : "#" + limpio;
    }
}
