import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';

interface FaqQuestion {
  question: string;
  answer: string;
  link?: { path: string; label: string };
  image?: { src: string; alt: string; width: number; height: number };
}

interface FaqTopic {
  id: string;
  title: string;
  questions: FaqQuestion[];
}

const libraryImage = {
  src: 'faq/estados-biblioteca.png',
  alt: 'Sección Mi biblioteca en la ficha de un juego, con Terminado y Completado entre los estados y el botón Agregar a mi biblioteca.',
  width: 470,
  height: 372,
};

const renewalImage = {
  src: 'faq/cancelar-renovacion.png',
  alt: 'Ejemplo de una suscripción Premium activa con la fecha de próxima renovación y el botón Cancelar renovación.',
  width: 425,
  height: 323,
};

const recommendationsImage = {
  src: 'faq/recomendaciones.png',
  alt: 'Panel de recomendaciones con un juego sugerido, el motivo de la sugerencia y los botones Me sirvió y No me sirvió.',
  width: 465,
  height: 413,
};

const topics: FaqTopic[] = [
  {
    id: 'cuenta',
    title: 'Cuenta y acceso',
    questions: [
      {
        question: '¿Cómo recupero mi contraseña?',
        answer:
          'Ingresá el correo asociado a tu cuenta en la pantalla de recuperación. Si corresponde, vas a recibir un enlace para elegir una contraseña nueva.',
        link: { path: '/auth/forgot-password', label: 'Recuperar contraseña' },
        image: {
          src: 'faq/recuperar-contrasena.png',
          alt: 'Formulario de recuperación con el campo Email y el botón Enviar enlace.',
          width: 440,
          height: 422,
        },
      },
      {
        question: '¿Dónde puedo leer los Términos y Condiciones?',
        answer:
          'Podés abrirlos desde el pie de página o desde los formularios de acceso. Ahí también está enlazada la Política de Privacidad.',
        link: { path: '/terminos-y-condiciones', label: 'Leer los Términos y Condiciones' },
        image: {
          src: 'faq/terminos-en-el-pie.png',
          alt: 'Enlaces a Términos y Condiciones y Política de Privacidad en el pie de página.',
          width: 334,
          height: 33,
        },
      },
    ],
  },
  {
    id: 'biblioteca',
    title: 'Biblioteca y reseñas',
    questions: [
      {
        question: '¿Cómo agrego un juego a mi biblioteca?',
        answer:
          'Buscá el título en Juegos y abrí su ficha. Elegí el estado que querés registrar y seleccioná Agregar a mi biblioteca. Podés actualizar el estado más adelante.',
        link: { path: '/games', label: 'Buscar juegos' },
        image: libraryImage,
      },
      {
        question: '¿Cuál es la diferencia entre Terminado y Completado?',
        answer:
          'Marcá un juego como Terminado cuando llegues al final de la historia principal o superes su objetivo principal. Marcá Completado cuando alcances el 100 % del juego, incluidas todas las misiones secundarias, los secretos, los coleccionables y el resto del contenido opcional que tenga.',
        link: { path: '/library', label: 'Abrir mi biblioteca' },
        image: libraryImage,
      },
      {
        question: '¿Cómo edito mi reseña?',
        answer:
          'Abrí la ficha del juego y bajá hasta Mi reseña. Elegí Editar, actualizá el texto o la puntuación y guardá los cambios.',
        link: { path: '/games', label: 'Ir al catálogo' },
        image: {
          src: 'faq/editar-resena.png',
          alt: 'Sección Mi reseña en la ficha del juego, con la puntuación, el texto y el botón Editar.',
          width: 470,
          height: 204,
        },
      },
    ],
  },
  {
    id: 'comunidad',
    title: 'Comunidad y privacidad',
    questions: [
      {
        question: '¿Quién puede ver mi biblioteca?',
        answer:
          'Si tu cuenta es pública, otras cuentas pueden consultar tu biblioteca. Si la ponés en privado, el acceso queda reservado a tus amistades. Los bloqueos restringen la visibilidad entre las cuentas involucradas.',
        link: { path: '/profile/settings/privacy', label: 'Abrir mis preferencias de privacidad' },
        image: {
          src: 'faq/privacidad-biblioteca.png',
          alt: 'Preferencias de privacidad con las opciones Público y Privado, aplicables también a la biblioteca.',
          width: 485,
          height: 360,
        },
      },
      {
        question: '¿Cómo bloqueo o desbloqueo a alguien?',
        answer:
          'Abrí el perfil de la persona y buscá Bloquear en sus acciones. Podés consultar tus bloqueos y deshacerlos desde la configuración de tu perfil.',
        link: { path: '/profile/settings/blocked', label: 'Ver mis cuentas bloqueadas' },
        image: {
          src: 'faq/usuarios-bloqueados.png',
          alt: 'Pantalla Usuarios bloqueados con el botón Desbloquear junto a una cuenta de ejemplo.',
          width: 540,
          height: 352,
        },
      },
      {
        question: '¿Cómo denuncio contenido o apelo una decisión?',
        answer:
          'Usá Denunciar en el menú del contenido y elegí el motivo. Si una decisión afecta contenido tuyo, podés consultarla en Moderación de mi contenido y apelar si la opción está disponible.',
        link: { path: '/account/moderation', label: 'Consultar la moderación de mi contenido' },
        image: {
          src: 'faq/revision-moderacion.png',
          alt: 'Pantalla Moderación de mi contenido con el motivo de una decisión y el botón Solicitar revisión.',
          width: 540,
          height: 489,
        },
      },
    ],
  },
  {
    id: 'premium',
    title: 'Premium y pagos',
    questions: [
      {
        question: '¿Qué incluye Premium?',
        answer:
          'Premium incluye generaciones de recomendaciones sin límite diario del plan y la comparación de períodos en Actividad y rachas. En Planes podés consultar los beneficios y el precio vigente.',
        link: { path: '/plans', label: 'Comparar los planes' },
        image: {
          src: 'faq/beneficios-premium.png',
          alt: 'Beneficios de Premium en Planes: recomendaciones sin límite diario y comparación de períodos de actividad.',
          width: 466,
          height: 88,
        },
      },
      {
        question: '¿Dónde veo la próxima renovación?',
        answer:
          'En Mi suscripción podés ver tu plan, su estado y la próxima fecha de renovación cuando esté programada. Si ya cancelaste la renovación, la pantalla puede mostrar la fecha de fin del acceso.',
        link: { path: '/subscription', label: 'Abrir Mi suscripción' },
        image: renewalImage,
      },
      {
        question: '¿Qué pasa si cancelo la renovación?',
        answer:
          'Entrá en Mi suscripción, elegí Cancelar renovación y confirmá. Cuando Mercado Pago confirma la baja, se detienen los cobros futuros. Si todavía tenés un período pagado vigente, conservás Premium hasta su vencimiento.',
        link: { path: '/subscription', label: 'Gestionar mi suscripción' },
        image: renewalImage,
      },
      {
        question: '¿Por qué mi pago sigue pendiente?',
        answer:
          'Playtrough comprueba periódicamente el estado del cobro en Mercado Pago. En Mi suscripción podés usar Actualizar estado para volver a consultar. Si el pago figura rechazado, revisá el medio de pago en Mercado Pago.',
        link: { path: '/subscription', label: 'Consultar el estado de mi pago' },
        image: {
          src: 'faq/pago-pendiente.png',
          alt: 'Mi suscripción con un pago pendiente y el botón Actualizar estado.',
          width: 500,
          height: 262,
        },
      },
    ],
  },
  {
    id: 'recomendaciones',
    title: 'Recomendaciones y reportes',
    questions: [
      {
        question: '¿Cómo se generan mis recomendaciones?',
        answer:
          'Desde el botón de recomendaciones del encabezado podés pedir sugerencias. Playtrough usa señales de tu biblioteca, tus reseñas y tus valoraciones previas para elegir juegos y explicar por qué podrían interesarte.',
        image: recommendationsImage,
      },
      {
        question: '¿Para qué sirven Me sirvió y No me sirvió?',
        answer:
          'Tu valoración ayuda a ajustar futuras sugerencias. Me sirvió da más peso a géneros relacionados. No me sirvió reduce la prioridad de ese juego. Podés cambiar o quitar tu valoración.',
        image: recommendationsImage,
      },
      {
        question: '¿Cómo se calcula Juegos en tendencia?',
        answer:
          'El reporte muestra los juegos que más personas agregaron a sus bibliotecas públicas dentro del período. Cada persona cuenta una vez por juego en cada período. La variación compara el resultado con el período inmediatamente anterior de igual duración.',
        link: { path: '/reports/games/trending', label: 'Ver Juegos en tendencia' },
        image: {
          src: 'faq/juegos-en-tendencia.png',
          alt: 'Gráfico y tabla de Juegos en tendencia con ejemplos de altas en el período seleccionado, el período anterior y su variación.',
          width: 485,
          height: 500,
        },
      },
    ],
  },
];

@Component({
  selector: 'app-faq',
  imports: [RouterLink],
  templateUrl: './faq.html',
  styleUrl: './faq.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FaqPage {
  protected readonly topics = topics;
}
