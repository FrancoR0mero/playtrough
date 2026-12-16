import { afterNextRender, DestroyRef, Directive, ElementRef, inject, signal } from '@angular/core';

@Directive({
  selector: '[appReportTableScroll]',
  exportAs: 'reportTableScroll',
  host: {
    class: 'report-table-scroll',
    '[attr.tabindex]': 'hasOverflow() ? 0 : null',
  },
})
export class ReportTableScroll {
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly destroyRef = inject(DestroyRef);
  readonly hasOverflow = signal(false);

  constructor() {
    afterNextRender(() => {
      const update = () =>
        this.hasOverflow.set(this.element.scrollWidth > this.element.clientWidth);
      update();
      if (typeof ResizeObserver === 'undefined') return;
      const observer = new ResizeObserver(update);
      observer.observe(this.element);
      const table = this.element.querySelector('table');
      if (table) observer.observe(table);
      this.destroyRef.onDestroy(() => observer.disconnect());
    });
  }
}
