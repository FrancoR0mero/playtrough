import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

@Component({
  selector: 'app-moderation-pager',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <nav [attr.aria-label]="name()" class="mt-6 flex flex-wrap items-center gap-3">
      <button
        type="button"
        class="ui-button min-h-11 border border-slate-600 px-4 disabled:opacity-50"
        [disabled]="page() === 1 || busy()"
        (click)="changePage.emit(page() - 1)"
      >
        Anterior
      </button>
      <span role="status" class="text-sm text-slate-300">Página {{ page() }}</span>
      <button
        type="button"
        class="ui-button min-h-11 border border-slate-600 px-4 disabled:opacity-50"
        [disabled]="!more() || busy()"
        (click)="changePage.emit(page() + 1)"
      >
        Siguiente
      </button>
    </nav>
  `,
})
export class ModerationPager {
  readonly name = input.required<string>();
  readonly page = input.required<number>();
  readonly more = input.required<boolean>();
  readonly busy = input(false);
  readonly changePage = output<number>();
}
