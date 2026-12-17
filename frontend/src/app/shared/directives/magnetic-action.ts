import { DestroyRef, Directive, ElementRef, NgZone, afterNextRender, inject } from '@angular/core';

@Directive({ selector: '[appMagneticAction]', host: { class: 'magnetic-action' } })
export class MagneticActionDirective {
  constructor() {
    const control = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const zone = inject(NgZone);
    const listeners = new AbortController();
    inject(DestroyRef).onDestroy(() => listeners.abort());

    afterNextRender(() => {
      const motion = control.ownerDocument.defaultView?.matchMedia?.(
        '(hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference)',
      );
      const options = { passive: true, signal: listeners.signal };
      const reset = () => {
        control.style.removeProperty('--magnetic-x');
        control.style.removeProperty('--magnetic-y');
      };

      zone.runOutsideAngular(() => {
        control.addEventListener(
          'pointermove',
          (event) => {
            if (
              event.pointerType !== 'mouse' ||
              !motion?.matches ||
              control.matches(':disabled, [aria-disabled="true"]')
            ) return;

            const { left, top, width, height } = control.getBoundingClientRect();
            const x = (event.clientX - left) / width - 0.5;
            const y = (event.clientY - top) / height - 0.5;
            const distance = control.tagName === 'SUMMARY' ? 0.5 : 1;
            control.style.setProperty('--magnetic-x', `${x * 12 * distance}px`);
            control.style.setProperty('--magnetic-y', `${y * 8 * distance}px`);
          },
          options,
        );
        control.addEventListener('pointerleave', reset, options);
        control.addEventListener('pointercancel', reset, options);
        motion?.addEventListener('change', reset, options);
      });
    });
  }
}
