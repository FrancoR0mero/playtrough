import { DOCUMENT } from '@angular/common';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
} from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../auth/services/auth';
import { ReportDirectoryHistory, reportGroups } from './report-directory';

@Component({
  selector: 'app-reports-home',
  imports: [RouterLink],
  templateUrl: './reports-home.html',
  styleUrls: ['./library-report.css', './reports-home.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportsHome {
  private readonly auth = inject(AuthService);
  private readonly document = inject(DOCUMENT);
  private readonly history = inject(ReportDirectoryHistory);
  protected readonly groups = computed(() =>
    reportGroups.filter((group) => group.id !== 'admin' || this.auth.hasRole('Admin')),
  );

  constructor() {
    const route = inject(ActivatedRoute);
    afterNextRender(() => {
      const report = route.snapshot.queryParamMap.get('report') ?? this.history.lastReport;
      this.history.lastReport = null;
      if (report && this.groups().some((group) => group.items.some((item) => item.id === report))) {
        this.focus('report-link-' + report);
      }
    });
  }

  protected rememberReport(id: string): void {
    this.history.lastReport = id;
  }

  protected jumpTo(event: MouseEvent, id: string): void {
    event.preventDefault();
    this.focus(id);
  }

  private focus(id: string): void {
    this.document.getElementById(id)?.focus();
  }
}
