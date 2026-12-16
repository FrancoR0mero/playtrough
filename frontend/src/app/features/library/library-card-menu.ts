import { DOCUMENT } from '@angular/common';
import { CdkConnectedOverlay, CdkOverlayOrigin, ConnectedPosition } from '@angular/cdk/overlay';
import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { LIBRARY_STATUSES, LibraryStatus } from './models/library';

export interface LibraryMenuAction {
  value: LibraryStatus | 'remove';
  origin: HTMLButtonElement;
}

@Component({
  selector: 'app-library-card-menu',
  imports: [CdkConnectedOverlay, CdkOverlayOrigin],
  templateUrl: './library-card-menu.html',
  host: { class: 'absolute top-2 right-2', '(focusout)': 'onFocusOut($event)' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LibraryCardMenuComponent {
  readonly gameId = input.required<number>();
  readonly gameName = input.required<string>();
  readonly status = input.required<LibraryStatus>();
  readonly disabled = input(false);
  readonly chosen = output<LibraryMenuAction>();
  protected readonly opened = signal(false);
  protected readonly viewportMargin = signal(12);
  protected readonly states = LIBRARY_STATUSES;
  protected readonly positions: ConnectedPosition[] = [
    { originX: 'end', originY: 'bottom', overlayX: 'end', overlayY: 'top', offsetY: 4 },
    { originX: 'end', originY: 'top', overlayX: 'end', overlayY: 'bottom', offsetY: -4 },
  ];
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly document = inject(DOCUMENT);
  private readonly injector = inject(Injector);
  private readonly overlay = viewChild.required(CdkConnectedOverlay);
  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  private focusLast = false;

  protected toggle(): void {
    if (this.disabled()) return;
    if (this.opened()) this.close(true);
    else this.open();
  }

  protected triggerKey(event: KeyboardEvent): void {
    if (this.disabled() || !['ArrowDown', 'ArrowUp', 'Escape'].includes(event.key)) return;
    event.preventDefault();
    event.stopPropagation();
    if (event.key === 'Escape') this.close(true);
    else this.open(event.key === 'ArrowUp');
  }

  private open(last = false): void {
    const navigation = this.document.querySelector('.mobile-game-navigation');
    this.viewportMargin.set(Math.ceil(navigation?.getBoundingClientRect().height ?? 0) + 12);
    this.focusLast = last;
    this.opened.set(true);
  }

  protected focusMenu(): void {
    afterNextRender(
      () => {
        const items = this.menuItems();
        items[this.focusLast ? items.length - 1 : 0]?.focus();
      },
      { injector: this.injector },
    );
  }

  protected menuKey(event: KeyboardEvent): void {
    if (event.key === 'Tab') {
      this.close(true);
      return;
    }
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      this.close(true);
      return;
    }
    const items = this.menuItems();
    const index = items.indexOf(event.target as HTMLButtonElement);
    const count = items.length;
    if (!count || !['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault();
    const next =
      event.key === 'Home'
        ? 0
        : event.key === 'End'
          ? count - 1
          : (index + (event.key === 'ArrowDown' ? 1 : -1) + count) % count;
    items[next]?.focus();
  }

  protected choose(value: LibraryStatus | 'remove'): void {
    if (this.disabled() || value === this.status()) return;
    const origin = this.trigger().nativeElement;
    this.close(true);
    this.chosen.emit({ value, origin });
  }

  protected onFocusOut(event: FocusEvent): void {
    const target = event.relatedTarget as Node | null;
    if (target && !this.isWithinMenu(target)) this.close(false);
  }

  protected outsideClick(event: MouseEvent): void {
    if (!this.isWithinMenu(event.target as Node)) this.close(false);
  }

  private isWithinMenu(target: Node): boolean {
    return (
      this.element.nativeElement.contains(target) ||
      !!this.overlay().overlayRef?.overlayElement.contains(target)
    );
  }

  private close(restore: boolean): void {
    this.opened.set(false);
    if (restore) this.trigger().nativeElement.focus();
  }

  private menuItems(): HTMLButtonElement[] {
    return Array.from(
      this.overlay().overlayRef?.overlayElement.querySelectorAll<HTMLButtonElement>(
        '[role^="menuitem"]:not(:disabled)',
      ) ?? [],
    );
  }
}
