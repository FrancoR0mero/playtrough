import { ChangeDetectionStrategy, Component, ElementRef, inject, viewChild } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { PeopleSearchState } from './people-search-state';

@Component({
  selector: 'app-people-search',
  imports: [ReactiveFormsModule],
  template: `
    <form role="search" aria-label="Buscar personas" (submit)="submit($event)">
      <label class="sr-only" for="header-people-search">Buscar personas</label>
      <div class="search-controls">
        <div class="search-field">
          <svg aria-hidden="true" viewBox="0 0 24 24">
            <circle cx="10.5" cy="10.5" r="6.5" />
            <path d="m16 16 4 4" />
          </svg>
          <input
            #searchInput
            id="header-people-search"
            class="ui-input"
            type="search"
            [formControl]="state.control"
            placeholder="Buscar personas…"
            autocomplete="off"
            enterkeyhint="search"
            [attr.aria-describedby]="state.invalid() ? 'header-people-hint' : null"
            [attr.aria-invalid]="state.invalid()"
          />
        </div>
        <button class="ui-button secondary" type="submit" aria-label="Buscar personas">
          <span>Buscar</span>
          <svg class="submit-icon" aria-hidden="true" viewBox="0 0 24 24">
            <circle cx="10.5" cy="10.5" r="6.5" />
            <path d="m16 16 4 4" />
          </svg>
        </button>
      </div>
      <p id="header-people-hint" class="search-hint" role="status">
        @if (state.invalid()) {
          Escribí al menos 2 caracteres.
        }
      </p>
    </form>
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
      container-type: var(--people-search-container-type, normal);
    }
    .search-hint {
      min-height: 1rem;
      margin-top: 0.2rem;
      font-size: 0.75rem;
      line-height: 1rem;
      color: var(--control-error);
    }
    .search-hint:empty {
      display: var(--people-search-empty-hint-display, block);
    }
    .search-controls {
      display: grid;
      grid-template-columns: minmax(0, 1fr) auto;
      align-items: center;
      gap: 0.4rem;
    }
    .search-field {
      position: relative;
    }
    .ui-input {
      width: 100%;
      min-width: 0;
      min-height: 44px;
      border-width: 1px;
      padding-inline-start: 2.2rem;
    }
    .search-field svg {
      position: absolute;
      left: 0.65rem;
      top: 50%;
      width: 1rem;
      height: 1rem;
      transform: translateY(-50%);
      fill: none;
      stroke: #a8a8b5;
      stroke-width: 1.7;
      stroke-linecap: round;
      pointer-events: none;
    }
    .submit-icon {
      display: none;
      width: 1.1rem;
      fill: none;
      stroke: currentColor;
      stroke-width: 1.7;
      stroke-linecap: round;
    }
    @container (width < 16rem) {
      .search-field svg,
      button span {
        display: none;
      }
      .ui-input {
        padding-inline-start: 0.65rem;
      }
      button {
        display: grid;
        width: 44px;
        place-items: center;
        padding-inline: 0;
      }
      .submit-icon {
        display: block;
      }
    }
    @container (width >= 16rem) {
      .ui-input {
        font-size: 0.875rem;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PeopleSearchComponent {
  protected readonly state = inject(PeopleSearchState);
  private readonly router = inject(Router);
  private readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  protected submit(event: Event): void {
    event.preventDefault();
    const q = this.state.control.value.trim();
    if (Array.from(q).length < 2) {
      this.state.invalid.set(true);
      this.searchInput()?.nativeElement.focus();
      return;
    }
    this.state.invalid.set(false);
    void this.router.navigate(['/people'], { queryParams: { q } });
  }
}
