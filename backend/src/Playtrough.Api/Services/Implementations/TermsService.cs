using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Playtrough.Api.Data;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Contracts;

namespace Playtrough.Api.Services.Implementations;

public sealed class TermsService(AppDbContext db, IOptions<TermsSettings> options, TimeProvider clock)
{
    public const string DefaultRegistrationVersion = "draft-6";
    private readonly TermsSettings settings = options.Value;
    public string? Version => settings.Version;
    public string RegistrationVersion => Version ?? DefaultRegistrationVersion;

    internal TermsDocument Document() => Version is null
        ? new(null, RegistrationVersion, null, settings.Responsible, settings.Contact, DraftTerms, DraftPrivacy)
        : new(Version, RegistrationVersion, settings.EffectiveOn, settings.Responsible, settings.Contact, settings.Terms, settings.Privacy);

    internal async Task<string?> RequiredVersionAsync(int userId, CancellationToken ct)
        => Version is { } version && !await AcceptedAsync(userId, version, ct) ? version : null;

    internal async Task AcceptAsync(int userId, string version, CancellationToken ct)
    {
        if (await AcceptedAsync(userId, version, ct)) return;
        var acceptance = new TermsAcceptance { UserId = userId, Version = version, AcceptedAt = clock.GetUtcNow().UtcDateTime };
        db.Add(acceptance);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.Entry(acceptance).State = EntityState.Detached;
            if (!await AcceptedAsync(userId, version, ct)) throw;
        }
    }

    private Task<bool> AcceptedAsync(int userId, string version, CancellationToken ct)
        => db.Set<TermsAcceptance>().AnyAsync(item => item.UserId == userId && item.Version == version, ct);

    private static readonly TermsSection[] DraftTerms =
    [
        new()
        {
            Title = "En pocas palabras",
            Paragraphs =
            [
                "Playtrough te permite organizar tu biblioteca de juegos, compartir reseñas, participar en la comunidad y consultar reportes y recomendaciones. Estos términos explican las reglas de uso, qué pasa con lo que publicás y cómo funciona Premium. La Política de Privacidad explica cómo se usa tu información.",
            ],
        },
        new()
        {
            Title = "Tu cuenta y su seguridad",
            Paragraphs =
            [
                "Registrate con un correo al que tengas acceso y mantené tus credenciales en privado. Usá una contraseña única y cerrá sesión en dispositivos compartidos. Si sospechás de un acceso ajeno, usá Recuperar contraseña para cambiarla.",
                "Playtrough almacena una representación protegida de tu contraseña mediante una función de hash y usa controles de sesión y límites de solicitudes para reducir el riesgo de abuso.",
            ],
        },
        new()
        {
            Title = "Reglas de la comunidad",
            Paragraphs =
            [
                "Usá la plataforma de forma respetuosa. Evitá el acoso, las amenazas, el spam, los fraudes, la suplantación de identidad y la publicación de información privada de otras personas sin permiso.",
                "Respetá los controles de acceso, los bloqueos y los límites del servicio. Está prohibido intentar entrar a cuentas ajenas, interferir con el funcionamiento de la plataforma o extraer datos de forma automatizada sin autorización.",
            ],
        },
        new()
        {
            Title = "Tus publicaciones y la propiedad intelectual",
            Paragraphs =
            [
                "Conservás los derechos que te corresponden sobre tus reseñas, comentarios y demás publicaciones. Al publicar, autorizás a Playtrough a almacenar, mostrar y gestionar ese contenido para ofrecer las funciones de la app según su visibilidad y las reglas de moderación.",
                "Publicá material que tengas derecho a compartir. El código, el diseño y los elementos propios de Playtrough se rigen por las licencias que les correspondan. Las imágenes, marcas y otros recursos de los videojuegos pertenecen a sus respectivos titulares.",
            ],
        },
        new()
        {
            Title = "Ocultamiento y eliminación de contenido",
            Paragraphs =
            [
                "Playtrough se reserva el derecho de ocultar o eliminar el contenido publicado por las personas usuarias cuando determine que infringe estos Términos y Condiciones o las normas de la comunidad. La medida podrá aplicarse a reseñas, comentarios y demás publicaciones, según la naturaleza y la gravedad del incumplimiento.",
            ],
        },
        new()
        {
            Title = "Denuncias, moderación y revisión",
            Paragraphs =
            [
                "Podés denunciar contenido desde su menú de acciones. Playtrough puede usar análisis automatizados y revisión humana para evaluar infracciones, ocultar contenido o aplicar restricciones a una cuenta.",
                "Si una decisión afecta una publicación tuya, consultá el motivo en Moderación de mi contenido. Cuando esté disponible, usá Solicitar revisión para pedir que se reevalúe la decisión.",
            ],
        },
        new()
        {
            Title = "Premium, cobros y cancelación",
            Paragraphs =
            [
                "En Planes podés revisar el importe, la frecuencia de cobro y los beneficios antes de contratar. Mercado Pago procesa el pago y Playtrough actualiza el acceso cuando verifica el estado de la suscripción.",
                "Podés revisar la próxima fecha de cobro y solicitar la cancelación desde Mi suscripción. Una vez confirmada la baja se detienen las renovaciones futuras. Si queda un período pagado vigente, conservás Premium hasta su vencimiento.",
            ],
        },
        new()
        {
            Title = "Cierre de la cuenta",
            Paragraphs =
            [
                "Podés cerrar tu cuenta desde Configuración de privacidad confirmando tu contraseña. El cierre es irreversible. Revocamos tus sesiones y retiramos tu perfil y tus publicaciones de Playtrough.",
                "Si tenés Premium, gestionamos la cancelación de las próximas renovaciones con Mercado Pago. El cierre termina el acceso a la plataforma, incluso si queda tiempo de un período pagado. Si la cancelación está pendiente, te enviamos un aviso cuando el proveedor la confirma.",
            ],
        },
        new()
        {
            Title = "Recomendaciones y cambios en los términos",
            Paragraphs =
            [
                "Las sugerencias de juegos pueden generarse con inteligencia artificial y contener errores. Podés indicar si te sirvieron para ajustar recomendaciones futuras.",
                "El documento publicado indica su versión y fecha de vigencia. Si Playtrough requiere una nueva aceptación, te muestra el texto actualizado antes de continuar con las funciones sujetas a esa versión.",
            ],
        },
    ];

    private static readonly TermsSection[] DraftPrivacy =
    [
        new()
        {
            Title = "Cómo usa Playtrough tus datos",
            Paragraphs =
            [
                "Cuenta y acceso. Usamos tu correo para identificar tu cuenta, enviar el enlace de confirmación y ayudarte a recuperar la contraseña. Tu nombre de usuario y tu avatar identifican tu perfil y tus publicaciones. Tu correo no forma parte del perfil que mostramos a otras personas. También registramos qué versión de los términos aceptaste y cuándo.",
                "Biblioteca y reportes personales. Usamos los juegos que agregás, sus estados y las fechas que registrás para guardar tu progreso y calcular estadísticas de actividad. Las reacciones y los comentarios que reciben tus reseñas permiten calcular las métricas de interacción que ves en tus reportes.",
                "Recomendaciones. Cuando pedís sugerencias, usamos señales como tus géneros, tus juegos terminados y tus puntuaciones. Si marcás una sugerencia como «Me sirvió», damos más peso a géneros relacionados. Si marcás «No me sirvió», baja la prioridad de ese juego en futuras sugerencias.",
                "Comunidad y reportes globales. Usamos amistades, grupos y bloqueos para mostrarte las interacciones correspondientes. En Juegos en tendencia, las altas de bibliotecas de cuentas con perfil e historial públicos se agrupan por juego y período. El reporte muestra el total de personas que agregaron cada juego, sin listar sus cuentas.",
                "Premium y pagos. Usamos las referencias, fechas, importes y estados de pago para verificar si corresponde activar, renovar o finalizar tu acceso Premium y mostrarte el historial de pagos.",
                "Moderación y seguridad. Usamos el contenido denunciado, el motivo de la denuncia y las decisiones de moderación para evaluar infracciones y tramitar solicitudes de revisión. También usamos datos técnicos de las solicitudes, como la dirección IP, para aplicar controles de seguridad y limitar intentos repetidos.",
            ],
        },
        new()
        {
            Title = "Quién puede ver tu actividad",
            Paragraphs =
            [
                "En Privacidad podés elegir quién puede consultar tu perfil, amigos, biblioteca y reseñas. Una cuenta pública puede ser consultada por otras personas con sesión iniciada. Una cuenta privada limita el acceso a tus amistades. Revisá también la visibilidad del historial y de las publicaciones antes de compartir.",
                "Podés bloquear y desbloquear cuentas desde la configuración.",
            ],
        },
        new()
        {
            Title = "Qué información reciben los servicios externos",
            Paragraphs =
            [
                "GameBrain. Cuando buscás juegos, Playtrough puede enviar los términos de búsqueda o identificadores de juegos para obtener fichas, imágenes y otros datos del catálogo.",
                "Mercado Pago. Para iniciar una suscripción, Playtrough envía el correo del pagador, una referencia de la operación, el importe y la moneda. Los datos del medio de pago se ingresan en Mercado Pago.",
                "Gemini de Google. Cuando pedís recomendaciones, Playtrough envía datos sobre juegos candidatos, géneros, juegos terminados y favoritos, puntuaciones y señales derivadas de tus valoraciones de sugerencias. Ese contexto se construye sin incluir tu correo, contraseña ni el texto de tus reseñas.",
                "OpenAI. Cuando está habilitado el análisis automático de moderación, Playtrough envía el texto seleccionado para evaluar posibles infracciones. Si el texto contiene datos personales que alguien escribió, esos datos pueden formar parte del análisis.",
                "Correo electrónico. El servicio de envío recibe la dirección de destino y el mensaje necesario para confirmación de cuenta o recuperación de contraseña.",
            ],
        },
        new()
        {
            Title = "Almacenamiento y conservación",
            Paragraphs =
            [
                "Playtrough guarda información de sesión en el almacenamiento local de tu navegador para mantenerte conectado. Al cerrar sesión en la app se quita la sesión guardada en ese navegador.",
                "Al cerrar tu cuenta retiramos el perfil y eliminamos sus datos de acceso, biblioteca, publicaciones e interacciones de la base de uso de Playtrough. Conservamos un registro interno del cierre para mantener desactivada la cuenta.",
                "Los registros mínimos vinculados con pagos, aceptación de términos o reclamos pueden conservarse con acceso restringido mientras sean necesarios para resolverlos o cumplir una obligación aplicable. Si hay una cancelación de Premium pendiente, el correo para notificarte se conserva protegido hasta enviar la confirmación o hasta 30 días desde el cierre.",
                "Los plazos de conservación de los comprobantes y de rotación de las copias de seguridad se detallarán en la versión publicada de esta política.",
            ],
        },
        new()
        {
            Title = "Controles y consultas sobre tus datos",
            Paragraphs =
            [
                "Desde tu perfil podés modificar los datos disponibles y cambiar tus preferencias de privacidad. También podés gestionar las reseñas y los juegos que agregaste a tu biblioteca desde sus pantallas correspondientes.",
                "Para consultas sobre tus datos personales o para solicitar acceso, corrección o supresión, podés escribir al correo de contacto que figura en esta política.",
            ],
        },
    ];
}

public sealed record TermsDocument(string? Version, string RegistrationVersion, string? EffectiveOn, string? Responsible, string? Contact,
    IReadOnlyList<TermsSection> Terms, IReadOnlyList<TermsSection> Privacy);
