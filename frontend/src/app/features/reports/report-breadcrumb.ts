import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { reportGroups } from './report-directory';

@Component({
  selector: 'app-report-breadcrumb',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <nav aria-label="Ubicación del reporte">
      <a routerLink="/reports" [queryParams]="{ report: item?.id }">Reportes</a>
      @if (group && item) {
        <span aria-hidden="true">/</span>
        <span>{{ group.title }}</span>
        <span aria-hidden="true">/</span>
        <span aria-current="page">{{ item.title }}</span>
      }
    </nav>
  `,
  styles: `
    nav {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0 0.55rem;
      color: var(--muted);
      font-size: 0.875rem;
    }
    a {
      display: inline-flex;
      min-height: 44px;
      align-items: center;
      color: #cfbeff;
      text-decoration: underline;
      text-underline-offset: 0.2em;
    }
    [aria-current='page'] {
      color: var(--text);
    }
  `,
})
export class ReportBreadcrumb {
  private readonly path = '/' + inject(ActivatedRoute).snapshot.routeConfig?.path;
  protected readonly group = reportGroups.find((group) =>
    group.items.some((item) => item.path === this.path),
  );
  protected readonly item = this.group?.items.find((item) => item.path === this.path);
}
