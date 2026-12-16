import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

@Component({
  selector: 'app-report-load-state',
  template: `
    @if (loading()) {
      <p class="message" role="status">
        {{ message() }}
        @if (previousScope()) {
          Seguís viendo {{ previousScope() }}.
        }
      </p>
    } @else if (error()) {
      <p class="message error" role="alert">
        {{ error() }}
        @if (previousScope()) {
          Seguís viendo {{ previousScope() }}.
        }
      </p>
      <button class="ui-button secondary message" type="button" (click)="retry.emit()">
        Reintentar
      </button>
    }
  `,
  styleUrl: './library-report.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportLoadState {
  readonly loading = input(false);
  readonly message = input('Cargando reporte…');
  readonly error = input('');
  readonly previousScope = input('');
  readonly retry = output<void>();
}
