import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthService } from '../auth/services/auth';
import { UsersService } from './services/users';

@Component({
  selector: 'app-close-account',
  imports: [ReactiveFormsModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="page-container py-8" aria-labelledby="close-account-title">
      <div class="max-w-2xl">
        <h1 id="close-account-title" class="page-heading">Cerrar mi cuenta</h1>
        @if (result(); as closed) {
          <div class="mt-5 space-y-3" role="status">
            <p>Tu cuenta se cerró y se retiró su contenido de Playtrough.</p>
            @if (closed.premiumCancellationPending) {
              <p>
                La cancelación de las próximas renovaciones está pendiente en Mercado Pago. Te
                avisaremos por correo cuando se confirme.
              </p>
            }
          </div>
          <a
            routerLink="/auth/login"
            class="mt-6 inline-flex min-h-11 items-center text-indigo-300 underline"
            >Ir a Iniciar sesión</a
          >
        } @else {
          <p class="mt-4 text-slate-300">
            El cierre es irreversible. Se cerrarán tus sesiones y se retirarán tu perfil,
            biblioteca, reseñas, comentarios y mensajes.
          </p>
          <p class="mt-3 text-slate-300">
            Si tenés Premium, gestionaremos la cancelación de las próximas renovaciones. Al cerrar
            tu cuenta perdés el acceso, aunque te quede tiempo del período pagado.
          </p>
          <p class="mt-3">
            <a routerLink="/politica-de-privacidad" class="text-indigo-300 underline"
              >Leer la Política de Privacidad</a
            >
          </p>
          <form
            class="mt-6 max-w-md space-y-4"
            (submit)="$event.preventDefault(); close()"
            [attr.aria-busy]="sending()"
          >
            <label for="closure-password" class="block font-medium">Confirmá tu contraseña</label>
            <input
              id="closure-password"
              type="password"
              autocomplete="current-password"
              required
              [formControl]="password"
              [readOnly]="sending()"
              class="ui-input block w-full border text-white"
            />
            @if (error(); as message) {
              <p role="alert" class="text-red-300">{{ message }}</p>
            }
            <div class="flex flex-wrap items-center gap-4">
              <button
                type="submit"
                class="ui-button destructive disabled:opacity-50"
                [disabled]="password.invalid || sending()"
              >
                {{ sending() ? 'Cerrando cuenta…' : 'Confirmar cierre de cuenta' }}
              </button>
              <a
                routerLink="/profile/settings/privacy"
                class="inline-flex min-h-11 items-center underline"
                >Volver a privacidad</a
              >
            </div>
          </form>
        }
      </div>
    </section>
  `,
})
export class CloseAccount {
  private readonly users = inject(UsersService);
  private readonly auth = inject(AuthService);
  private readonly destroy = inject(DestroyRef);
  protected readonly password = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required],
  });
  protected readonly sending = signal(false);
  protected readonly error = signal('');
  protected readonly result = signal<{ premiumCancellationPending: boolean } | null>(null);

  protected close(): void {
    if (this.password.invalid || this.sending() || this.result()) return;
    this.sending.set(true);
    this.error.set('');
    this.users
      .closeAccount(this.password.value)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.sending.set(false)),
      )
      .subscribe({
        next: (result) => {
          this.password.reset();
          this.result.set(result);
          this.auth.clearSession();
        },
        error: (error: unknown) => {
          const title = error instanceof HttpErrorResponse ? error.error?.title : null;
          this.error.set(
            typeof title === 'string' ? title : 'No pudimos confirmar el cierre. Volvé a intentar.',
          );
        },
      });
  }
}
