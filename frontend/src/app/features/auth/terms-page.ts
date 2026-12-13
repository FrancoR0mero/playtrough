import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { authDestination } from './auth-navigation';
import { AuthService } from './services/auth';
import { TermsService } from './services/terms';

@Component({
  selector: 'app-terms-page',
  imports: [RouterLink],
  styles: `
    .legal-copy {
      max-width: 70ch;
      padding-block: 3rem;
    }
    .legal-copy h2 {
      margin-block: 1.75rem 0.5rem;
      font-size: 1.125rem;
      font-weight: 650;
    }
    .legal-copy p {
      margin-block: 0.75rem;
      line-height: 1.65;
    }
    .legal-copy a {
      color: #c9b5ff;
      text-decoration: underline;
      text-underline-offset: 0.2em;
    }
    .draft {
      border: 1px solid var(--line);
      border-radius: var(--radius);
      padding: 0.75rem 1rem;
      background: var(--surface);
    }
  `,
  template: `
    <article class="page-container legal-copy" aria-labelledby="legal-title">
      <h1 id="legal-title" class="page-heading">
        {{ privacy ? 'Política de Privacidad' : 'Términos y Condiciones' }}
      </h1>
      @if (document.isLoading()) {
        <p role="status">Cargando el documento…</p>
      } @else if (document.error()) {
        <p role="alert">No pudimos cargar el documento.</p>
        <button type="button" class="ui-button border px-4" (click)="document.reload()">
          Reintentar
        </button>
      } @else if (document.hasValue()) {
        @let current = document.value();
        @if (current.version) {
          <p>Versión {{ current.version }} · Vigente desde {{ current.effectiveOn }}</p>
        } @else {
          <p class="draft">
            <strong>Borrador informativo.</strong>
            @if (current.registrationVersion) {
              Versión {{ current.registrationVersion }}.
            }
            El texto definitivo está pendiente de validación.
          </p>
        }
        @if (privacy) {
          @if (current.responsible) {
            <p>
              <strong>Responsable del tratamiento de datos</strong><br />{{ current.responsible }}
            </p>
          }
          @if (current.contact) {
            <p>
              <strong>Contacto para consultas sobre datos personales</strong><br />{{
                current.contact
              }}
            </p>
          }
        } @else if (current.version) {
          <p>Responsable {{ current.responsible }}<br />Contacto {{ current.contact }}</p>
        }
        @for (section of privacy ? current.privacy : current.terms; track $index) {
          <section>
            <h2>{{ section.title }}</h2>
            @for (paragraph of section.paragraphs; track $index) {
              <p>{{ paragraph }}</p>
            }
          </section>
        }
        <p>
          <a
            [routerLink]="privacy ? '/terminos-y-condiciones' : '/politica-de-privacidad'"
            [attr.target]="acceptance ? '_blank' : null"
            rel="noopener"
          >
            {{ privacy ? 'Leer los Términos y Condiciones' : 'Leer la Política de Privacidad' }}
          </a>
        </p>
        @if (acceptance) {
          @if (current.version; as version) {
            <button
              type="button"
              class="ui-button bg-accent px-4 text-white"
              [disabled]="busy()"
              (click)="accept(version)"
            >
              {{ busy() ? 'Registrando aceptación…' : 'Acepto los Términos y Condiciones' }}
            </button>
          } @else {
            <button type="button" class="ui-button border px-4" (click)="finish()">
              Continuar
            </button>
          }
          <div class="mt-4 flex flex-wrap items-center gap-4">
            <a routerLink="/subscription">Gestionar mi suscripción</a>
            <a routerLink="/account/close">Cerrar mi cuenta</a>
            <button
              type="button"
              class="ui-button px-2 underline"
              [disabled]="busy()"
              (click)="logout()"
            >
              Cerrar sesión
            </button>
          </div>
        }
        @if (error(); as message) {
          <p role="alert" class="text-red-400">{{ message }}</p>
        }
      }
    </article>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TermsPage {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly terms = inject(TermsService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly privacy = this.route.snapshot.data['privacy'] === true;
  protected readonly acceptance = this.route.snapshot.data['acceptance'] === true;
  protected readonly document = rxResource({ stream: () => this.terms.read() });
  protected readonly busy = signal(false);
  protected readonly error = signal('');

  protected accept(version: string): void {
    if (this.busy()) return;
    this.error.set('');
    this.busy.set(true);
    this.terms
      .accept(version)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: () => this.finish(),
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse && error.status === 409) {
            this.error.set('Los términos cambiaron. Revisá la nueva versión antes de continuar.');
            this.document.reload();
          } else {
            this.error.set('No pudimos registrar tu aceptación. Volvé a intentarlo.');
          }
        },
      });
  }

  protected finish(): void {
    this.auth.setRequiredTermsVersion(null);
    void this.router.navigateByUrl(
      authDestination(this.router, this.route.snapshot.queryParamMap.get('returnUrl')),
      { replaceUrl: true },
    );
  }

  protected logout(): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.auth
      .logout()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => {
          this.busy.set(false);
          void this.router.navigateByUrl('/auth/login', { replaceUrl: true });
        }),
      )
      .subscribe();
  }
}
