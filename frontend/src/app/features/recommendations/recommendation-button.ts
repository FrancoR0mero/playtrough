import { Dialog, DialogRef } from '@angular/cdk/dialog';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationStart, Router } from '@angular/router';
import { filter } from 'rxjs';
import { AuthService } from '../auth/services/auth';

@Component({
  selector: 'app-recommendation-button',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button
      #trigger
      type="button"
      class="trigger"
      [class.menu-trigger]="returnFocusTo()"
      aria-label="Recomendaciones de juegos"
      title="Recomendaciones de juegos"
      aria-haspopup="dialog"
      [attr.aria-expanded]="dialog() !== null"
      [attr.aria-busy]="opening()"
      (click)="open(trigger)"
    >
      <svg viewBox="0 0 24 24" aria-hidden="true">
        <path
          d="M12 2.8 14.3 9l6.2 2.3-6.2 2.3L12 20l-2.3-6.4-6.2-2.3L9.7 9 12 2.8ZM20 3v4m-2-2h4"
        />
      </svg>
      <span>Recomendaciones</span>
    </button>
    @if (openingFailed()) {
      <p role="alert" class="load-error">El panel no abrió. Volvé a tocar el botón.</p>
    }
  `,
  styles: `
    :host {
      display: block;
      position: relative;
    }
    .trigger {
      display: flex;
      align-items: center;
      justify-content: center;
      gap: 0.45rem;
      min-width: 44px;
      min-height: 44px;
      border-radius: 9px;
      color: var(--focus-ring);
      font-size: 0.875rem;
      font-weight: 650;
    }
    .trigger span {
      display: none;
    }
    .menu-trigger {
      width: 100%;
      justify-content: flex-start;
      padding-inline: 0.65rem;
    }
    .menu-trigger span {
      display: inline;
    }
    @media (min-width: 768px) {
      .trigger {
        padding-inline: 0.65rem;
      }
      .trigger span {
        display: inline;
      }
    }
    .trigger:hover,
    .trigger[aria-expanded='true'] {
      background: var(--surface-raised);
    }
    svg {
      width: 22px;
      flex: 0 0 22px;
      fill: none;
      stroke: currentColor;
      stroke-width: 1.6;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
    .load-error {
      position: absolute;
      z-index: 41;
      right: 0;
      width: 14rem;
      padding: 0.75rem;
      border: 1px solid var(--line);
      border-radius: 9px;
      background: var(--surface);
      font-size: 0.875rem;
    }
  `,
})
export class RecommendationButton {
  readonly returnFocusTo = input<HTMLElement>();
  private readonly dialogs = inject(Dialog);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  protected readonly dialog = signal<DialogRef<void> | null>(null);
  protected readonly opening = signal(false);
  protected readonly openingFailed = signal(false);
  private owner: number | undefined;

  constructor() {
    this.destroy.onDestroy(() => this.dialog()?.close());
    this.router.events
      .pipe(
        filter((event) => event instanceof NavigationStart),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe(() => this.dialog()?.close());
    effect(() => {
      if (this.auth.currentUser()?.id !== this.owner) this.dialog()?.close();
    });
  }

  protected async open(origin: HTMLButtonElement): Promise<void> {
    const owner = this.auth.currentUser()?.id;
    if (owner === undefined || this.dialog() || this.opening()) return;
    this.opening.set(true);
    this.openingFailed.set(false);
    const path = this.router.url;
    try {
      const { RecommendationsPanel } = await import('./recommendations-panel');
      if (
        this.destroy.destroyed ||
        this.auth.currentUser()?.id !== owner ||
        this.router.url !== path
      )
        return;
      this.owner = owner;
      const dialog = this.dialogs.open<void>(RecommendationsPanel, {
        ariaModal: true,
        ariaLabelledBy: 'recommendations-title',
        autoFocus: '[data-action="close-recommendations"]',
        restoreFocus: this.returnFocusTo() ?? origin,
        width: 'calc(100vw - 24px)',
        maxWidth: '29rem',
      });
      this.dialog.set(dialog);
      dialog.closed.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => this.dialog.set(null));
    } catch {
      if (!this.destroy.destroyed) this.openingFailed.set(true);
    } finally {
      if (!this.destroy.destroyed) this.opening.set(false);
    }
  }
}
