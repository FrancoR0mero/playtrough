import { MagneticActionDirective } from '../../shared/directives/magnetic-action';
import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { PeriodReportControls } from './period-report';

@Component({
  selector: 'app-report-period-filter',
  imports: [MagneticActionDirective, ReactiveFormsModule],
  templateUrl: './report-period-filter.html',
  styleUrls: ['./library-report.css', './period-report.css'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportPeriodFilter {
  readonly period = input.required<PeriodReportControls>();
  readonly label = input('Período del reporte');
  readonly hint = input('');
  readonly resetLabel = input('Restablecer período');
}
