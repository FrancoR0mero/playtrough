import { DestroyRef, Directive, ElementRef, NgZone, afterNextRender, inject, input } from '@angular/core';

@Directive({ selector: '[appCardTilt]' })
export class CardTiltDirective {
  readonly maxAngle = input.required<number>({ alias: 'appCardTilt' });

  constructor() {
    const element = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const zone = inject(NgZone);
    const listeners = new AbortController();
    inject(DestroyRef).onDestroy(() => listeners.abort());

    afterNextRender(() => {
      const motion = element.ownerDocument.defaultView?.matchMedia?.(
        '(hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference)',
      );
      const options = { passive: true, signal: listeners.signal };
      const reset = () => element.removeAttribute('data-tilting');

      zone.runOutsideAngular(() => {
        element.addEventListener(
          'pointermove',
          (event) => {
            if (event.pointerType !== 'mouse' || !motion?.matches) return;

            const bounds = element.getBoundingClientRect();
            const x = (event.clientX - bounds.left) / bounds.width;
            const y = (event.clientY - bounds.top) / bounds.height;
            const rotationRange = this.maxAngle() * 2;
            element.style.setProperty('--card-rotate-x', `${(0.5 - y) * rotationRange}deg`);
            element.style.setProperty('--card-rotate-y', `${(x - 0.5) * rotationRange}deg`);
            element.style.setProperty('--card-light-x', `${x * 100}%`);
            element.style.setProperty('--card-light-y', `${y * 100}%`);
            element.setAttribute('data-tilting', '');
          },
          options,
        );
        element.addEventListener('pointerleave', reset, options);
        element.addEventListener('pointercancel', reset, options);
        motion?.addEventListener('change', reset, options);
      });
    });
  }
}
