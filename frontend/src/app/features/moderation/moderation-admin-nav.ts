import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

@Component({
  selector: 'app-moderation-admin-nav',
  imports: [RouterLink, RouterLinkActive],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <details class="min-w-0">
      <summary
        class="inline-flex min-h-11 cursor-pointer items-center gap-2 rounded-md border border-slate-700 px-3 text-sm font-medium"
      >
        <svg
          aria-hidden="true"
          width="14"
          height="14"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          stroke-width="2"
        >
          <path d="m6 9 6 6 6-6" />
        </svg>
        Herramientas de administración
      </summary>
      <nav
        aria-label="Herramientas de administración"
        class="mt-2 flex flex-wrap gap-x-4 rounded-md border border-slate-800 px-3"
      >
        @for (item of items; track item.path) {
          <a
            [routerLink]="item.path"
            routerLinkActive="font-semibold text-white"
            ariaCurrentWhenActive="page"
            class="inline-flex min-h-11 items-center text-sm text-indigo-200 underline underline-offset-4"
            >{{ item.label }}</a
          >
        }
      </nav>
    </details>
  `,
})
export class ModerationAdminNav {
  protected readonly items = [
    { path: '/moderation', label: 'Cola de casos' },
    { path: '/admin/moderation/analyses', label: 'Análisis de IA' },
    { path: '/admin/moderation/policy', label: 'Política de IA' },
    { path: '/admin/moderation/decisions', label: 'Auditoría' },
    { path: '/admin/moderation/sanctions', label: 'Sanciones' },
    { path: '/admin/roles', label: 'Roles de usuarios' },
    { path: '/admin/reports/moderation', label: 'Métricas' },
  ];
}
