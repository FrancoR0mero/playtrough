import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../auth/services/auth';

@Component({
  selector: 'app-reports-home',
  imports: [RouterLink],
  templateUrl: './reports-home.html',
  styleUrls: ['./library-report.css', './reports-home.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportsHome {
  private readonly auth = inject(AuthService);
  private readonly personalReports = [
    {
      path: '/library/statistics',
      title: 'Estadísticas de biblioteca',
      detail: 'Estados, géneros, lanzamientos y puntuaciones.',
    },
    {
      path: '/library/statistics/progress',
      title: 'Progreso de biblioteca',
      detail: 'Estado actual de los juegos que agregaste en el período y pendientes más antiguos.',
    },
    {
      path: '/library/statistics/activity',
      title: 'Actividad y rachas',
      detail: 'Cambios en tu biblioteca, reseñas, rachas y comparación Premium.',
    },
    {
      path: '/reports/reviews',
      title: 'Impacto de mis reseñas',
      detail: 'Likes, dislikes y comentarios que recibieron tus reseñas de juegos.',
    },
  ];
  private readonly communityReports = [
    {
      path: '/reports/games/trending',
      title: 'Juegos en tendencia',
      detail: 'Juegos que más personas agregaron a su biblioteca y cómo cambió su popularidad.',
    },
    {
      path: '/reports/reviews/ranking',
      title: 'Ranking de reseñas de juegos',
      detail: 'Reseñas públicas con más likes, dislikes y comentarios.',
    },
  ];
  private readonly adminReports = [
    {
      path: '/admin/reports/users',
      title: 'Usuarios y actividad',
      detail: 'Altas y cuentas activas de la plataforma.',
    },
    {
      path: '/admin/reports/moderation',
      title: 'Métricas de moderación',
      detail: 'Casos, tiempos de resolución y reversiones de la moderación automática.',
    },
    {
      path: '/admin/reports/subscriptions',
      title: 'Métricas de suscripciones',
      detail: 'Acceso Premium, cobros e ingresos estimados.',
    },
    {
      path: '/admin/reports/premium-funnel',
      title: 'Conversión y renovación Premium',
      detail: 'Del inicio del checkout al primer cobro y la renovación.',
    },
    {
      path: '/admin/reports/recommendations',
      title: 'Utilidad de las recomendaciones',
      detail: 'Valoraciones y participación de quienes reciben sugerencias.',
    },
  ];

  protected readonly groups = computed(() => {
    const groups = [
      { id: 'personal-reports-title', title: 'Mis reportes', items: this.personalReports },
      { id: 'community-reports-title', title: 'Comunidad', items: this.communityReports },
    ];
    if (this.auth.hasRole('Admin')) {
      groups.push({ id: 'admin-reports-title', title: 'Administración', items: this.adminReports });
    }
    return groups;
  });
}
