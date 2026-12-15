import { Injectable } from '@angular/core';

export const reportGroups = [
  {
    id: 'personal',
    title: 'Mis reportes',
    items: [
      {
        id: 'statistics',
        path: '/library/statistics',
        title: 'Estadísticas de biblioteca',
        detail: 'Qué tenés en tu biblioteca, por estado, género, lanzamiento y puntuación.',
      },
      {
        id: 'progress',
        path: '/library/statistics/progress',
        title: 'Progreso de biblioteca',
        detail:
          'Estado actual de los juegos que agregaste en el período y pendientes más antiguos.',
      },
      {
        id: 'activity',
        path: '/library/statistics/activity',
        title: 'Actividad y rachas',
        detail: 'Cuándo estuviste activo, qué publicaste y cuánto duraron tus rachas.',
      },
      {
        id: 'my-reviews',
        path: '/reports/reviews',
        title: 'Impacto de mis reseñas',
        detail: 'Likes, dislikes y comentarios que recibieron tus reseñas de juegos.',
      },
    ],
  },
  {
    id: 'community',
    title: 'Comunidad',
    items: [
      {
        id: 'trending',
        path: '/reports/games/trending',
        title: 'Juegos en tendencia',
        detail: 'Juegos que más personas agregaron a su biblioteca y cómo cambió su popularidad.',
      },
      {
        id: 'ranking',
        path: '/reports/reviews/ranking',
        title: 'Ranking de reseñas de juegos',
        detail: 'Reseñas públicas con más likes, dislikes y comentarios.',
      },
    ],
  },
  {
    id: 'admin',
    title: 'Administración',
    items: [
      {
        id: 'users',
        path: '/admin/reports/users',
        title: 'Usuarios y actividad',
        detail: 'Altas y cuentas activas de la plataforma.',
      },
      {
        id: 'moderation',
        path: '/admin/reports/moderation',
        title: 'Métricas de moderación',
        detail: 'Casos, tiempos de resolución y reversiones de la moderación automática.',
      },
      {
        id: 'subscriptions',
        path: '/admin/reports/subscriptions',
        title: 'Métricas de suscripciones',
        detail: 'Acceso Premium, cobros e ingresos estimados.',
      },
      {
        id: 'premium-funnel',
        path: '/admin/reports/premium-funnel',
        title: 'Conversión y renovación Premium',
        detail: 'Del inicio del checkout al primer cobro y la renovación.',
      },
      {
        id: 'recommendations',
        path: '/admin/reports/recommendations',
        title: 'Utilidad de las recomendaciones',
        detail: 'Valoraciones y participación de quienes reciben sugerencias.',
      },
    ],
  },
];

@Injectable({ providedIn: 'root' })
export class ReportDirectoryHistory {
  lastReport: string | null = null;
}
