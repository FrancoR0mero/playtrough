import { MagneticActionDirective } from '../../shared/directives/magnetic-action';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { createRateLimitCooldown } from '../auth/rate-limit-cooldown';
import { PrivacyDto, Visibility } from './models/user';
import { profileError } from './profile-error';
import { UsersService } from './services/users';

@Component({
  selector: 'app-profile-privacy',
  imports: [MagneticActionDirective, ReactiveFormsModule],
  templateUrl: './profile-privacy.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProfilePrivacyComponent {
  private readonly users = inject(UsersService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly confirmation = viewChild<ElementRef<HTMLElement>>('confirmation');
  private readonly saveError = viewChild<ElementRef<HTMLElement>>('saveError');
  private readonly saved = signal<PrivacyDto | null>(null);
  protected readonly form = new FormGroup({
    visibility: new FormControl<Visibility>('public', { nonNullable: true }),
  });
  private readonly value = toSignal(this.form.valueChanges, { initialValue: this.form.value });
  protected readonly changed = computed(
    () => !!this.saved() && this.saved()!.visibility !== this.value().visibility,
  );
  protected readonly loaded = signal(false);
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly status = signal<string | null>(null);
  protected readonly cooldown = createRateLimitCooldown();
  protected readonly options = [
    {
      value: 'public' as const,
      label: 'Público',
      description: 'Cualquier jugador con sesión iniciada.',
    },
    {
      value: 'private' as const,
      label: 'Solo mis amigos',
      description: 'Solo vos y tus amigos.',
    },
  ];

  constructor() {
    this.load();
  }

  protected load(): void {
    if (this.loading() || this.cooldown.remaining()) return;
    this.loading.set(true);
    this.error.set(null);
    this.users
      .getPrivacy()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (value) => {
          this.saved.set(value);
          this.form.setValue(value);
          this.loaded.set(true);
          this.loading.set(false);
        },
        error: (error) => {
          this.loading.set(false);
          this.handleError(error, false);
        },
      });
  }

  protected save(trigger: HTMLButtonElement): void {
    if (!this.loaded() || !this.changed() || this.saving() || this.cooldown.remaining()) return;
    const origin = trigger.ownerDocument.activeElement;
    const restoreFocus = origin === trigger || trigger.form?.contains(origin);
    this.saving.set(true);
    this.error.set(null);
    this.status.set(null);
    this.users
      .updatePrivacy(this.form.getRawValue())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (value) => {
          this.saved.set(value);
          this.form.setValue(value);
          this.saving.set(false);
          this.status.set('Privacidad actualizada');
          if (restoreFocus) this.focusSaveResult(trigger, this.confirmation);
        },
        error: (error) => {
          this.saving.set(false);
          this.handleError(error, true);
          if (restoreFocus) this.focusSaveResult(trigger, this.saveError);
        },
      });
  }

  private focusSaveResult(
    trigger: HTMLButtonElement,
    target: () => ElementRef<HTMLElement> | undefined,
  ): void {
    afterNextRender(
      () => {
        const { activeElement, body } = trigger.ownerDocument;
        if (activeElement === trigger || activeElement === body) target()?.nativeElement.focus();
      },
      { injector: this.injector },
    );
  }

  protected keyboard(event: KeyboardEvent): void {
    if (this.saving()) return;
    const keys = ['ArrowRight', 'ArrowDown', 'ArrowLeft', 'ArrowUp', 'Home', 'End'];
    if (!keys.includes(event.key)) return;
    event.preventDefault();
    const index = this.options.findIndex(
      (option) => option.value === this.form.controls.visibility.value,
    );
    const next =
      event.key === 'Home'
        ? 0
        : event.key === 'End'
          ? this.options.length - 1
          : (index +
              (event.key === 'ArrowRight' || event.key === 'ArrowDown'
                ? 1
                : this.options.length - 1)) %
            this.options.length;
    this.form.controls.visibility.setValue(this.options[next].value);
    this.form.controls.visibility.markAsDirty();
    (event.currentTarget as HTMLElement).querySelectorAll<HTMLInputElement>('input')[next]?.focus();
    this.status.set(null);
  }

  private handleError(error: unknown, saving: boolean): void {
    if (this.cooldown.handle(error)) {
      this.error.set('Podés reintentar cuando termine la espera.');
      return;
    }
    this.error.set(
      profileError(error).code === 'invalid_visibility'
        ? 'Elegí Público o Solo mis amigos para tu cuenta.'
        : saving
          ? 'No pudimos guardar la privacidad. Revisá tu conexión e intentá de nuevo.'
          : 'No pudimos cargar la privacidad. Revisá tu conexión y reintentá.',
    );
  }
}
