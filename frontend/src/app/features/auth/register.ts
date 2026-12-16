import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { rxResource, takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  AbstractControl,
  FormBuilder,
  FormControl,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import type { RegisterRequest } from './models/register';
import { AuthService, LoginError, RegisterError } from './services/auth';
import { authDestination, termsRedirect } from './auth-navigation';
import { TermsService } from './services/terms';
import { passwordComplexityValidator } from './password-validation';
import { ResendConfirmationComponent } from './resend-confirmation';
import { createRateLimitCooldown } from './rate-limit-cooldown';

type RegisterField = 'email' | 'username' | 'password';

/** Charset mirrors the backend regex; length is enforced separately by the min/max validators. */
const USERNAME_PATTERN = /^[a-zA-Z0-9_.]+$/;

@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink, ResendConfirmationComponent],
  templateUrl: './register.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RegisterComponent implements OnInit {
  private readonly formBuilder = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly routeData = toSignal(this.route.data, {
    initialValue: this.route.snapshot.data,
  });

  protected readonly isLogin = computed(() => this.routeData()['mode'] === 'login');
  private readonly termsService = inject(TermsService);
  protected readonly terms = rxResource({
    params: () => (this.isLogin() ? undefined : true),
    stream: () => this.termsService.read(),
  });
  protected readonly acceptedTerms = signal<string | null>(null);
  protected readonly registrationTermsVersion = computed(() => {
    if (this.terms.isLoading() || !this.terms.hasValue()) return null;
    const document = this.terms.value();
    // Older APIs returned only the published version, leaving it null for the base document.
    return document.registrationVersion ?? document.version ?? 'draft-1';
  });
  protected readonly canRegisterWithTerms = computed(
    () =>
      !!this.registrationTermsVersion() && this.registrationTermsVersion() === this.acceptedTerms(),
  );
  private readonly loginRateLimit = createRateLimitCooldown();
  private readonly registerRateLimit = createRateLimitCooldown();
  protected readonly rateLimit = computed(() =>
    this.isLogin() ? this.loginRateLimit : this.registerRateLimit,
  );
  protected readonly showPassword = signal(false);
  protected readonly registeredEmail = signal<string | null>(null);
  protected readonly correctingEmail = signal(false);
  protected readonly correctionError = signal<string | null>(null);
  protected readonly correctionRateLimit = createRateLimitCooldown();
  protected readonly correctionForm = this.formBuilder.nonNullable.group({
    newEmail: ['', [Validators.required, Validators.email]],
    currentPassword: ['', Validators.required],
  });
  protected readonly needsConfirmation = signal(false);
  protected readonly confirmationEmail = signal('');
  private readonly queryParams = toSignal(this.route.queryParamMap, {
    initialValue: this.route.snapshot.queryParamMap,
  });
  protected readonly returnUrl = computed(() => this.queryParams().get('returnUrl'));
  private readonly expirationNoticeDismissed = signal(false);
  protected readonly sessionExpired = computed(
    () =>
      this.isLogin() &&
      this.queryParams().get('sessionExpired') === 'true' &&
      !this.expirationNoticeDismissed(),
  );

  protected readonly passwordUpdated = computed(
    () =>
      this.isLogin() &&
      this.queryParams().get('passwordUpdated') === 'true' &&
      !this.expirationNoticeDismissed(),
  );

  ngOnInit(): void {
    this.auth.restoreSession();
    if (this.auth.isAuthenticated()) this.redirectAfterLogin();
  }

  private redirectAfterLogin(): void {
    const destination = authDestination(this.router, this.returnUrl());
    void this.router.navigateByUrl(
      termsRedirect(this.router, destination, this.auth.requiredTermsVersion()) ?? destination,
      {
        replaceUrl: true,
      },
    );
  }

  protected readonly submitting = signal(false);
  protected readonly submitAttempted = signal(false);
  protected readonly fieldErrors = signal<Record<string, string>>({});
  protected readonly formError = signal<string | null>(null);

  protected readonly loginForm = this.formBuilder.nonNullable.group({
    identifier: ['', Validators.required],
    password: ['', Validators.required],
  });

  protected loginFieldError(field: 'identifier' | 'password'): string | null {
    const control = this.loginForm.controls[field];
    if (!control.touched) return null;
    return (
      this.fieldErrors()[field] ??
      (control.hasError('required')
        ? field === 'identifier'
          ? 'El email o nombre de usuario es obligatorio.'
          : 'La contraseña es obligatoria.'
        : null)
    );
  }

  protected clearFieldError(field: string): void {
    if (field === 'identifier') this.needsConfirmation.set(false);
    this.fieldErrors.update((errors) => {
      const updated = { ...errors };
      delete updated[field];
      return updated;
    });
    this.formError.set(null);
  }

  private focusFirstError(): void {
    const fields = this.isLogin() ? ['identifier', 'password'] : ['email', 'username', 'password'];
    const form: AbstractControl = this.isLogin() ? this.loginForm : this.form;
    const field = fields.find((name) => form.get(name)?.invalid || this.fieldErrors()[name]);
    const target = field
      ? `[formControlName="${field}"]`
      : !this.isLogin() && this.registrationTermsVersion() && !this.canRegisterWithTerms()
        ? '#accept-terms'
        : null;
    if (target) this.element.nativeElement.querySelector<HTMLInputElement>(target)?.focus();
  }

  protected readonly form = this.formBuilder.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    username: [
      '',
      [
        Validators.required,
        Validators.minLength(3),
        Validators.maxLength(20),
        Validators.pattern(USERNAME_PATTERN),
      ],
    ],
    password: ['', [Validators.required, Validators.minLength(8), passwordComplexityValidator]],
  });

  protected toggleEmailCorrection(open: boolean): void {
    this.correctionForm.reset();
    this.correctionError.set(null);
    this.correctingEmail.set(open);
    afterNextRender(
      () => {
        this.element.nativeElement
          .querySelector<HTMLElement>(open ? '#corrected-email' : '#correct-email')
          ?.focus();
      },
      { injector: this.injector },
    );
  }

  protected submitEmailCorrection(): void {
    const email = this.registeredEmail();
    if (
      !email ||
      this.correctionForm.invalid ||
      this.submitting() ||
      this.correctionRateLimit.remaining() > 0
    )
      return;

    const { newEmail, currentPassword } = this.correctionForm.getRawValue();
    this.submitting.set(true);
    this.correctionError.set(null);
    this.auth
      .correctPendingEmail(email, newEmail, currentPassword)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.submitting.set(false)),
      )
      .subscribe({
        next: () => {
          this.registeredEmail.set(newEmail.trim());
          this.toggleEmailCorrection(false);
        },
        error: (error: unknown) => {
          if (this.correctionRateLimit.handle(error)) return;
          const status = error instanceof HttpErrorResponse ? error.status : 0;
          this.correctionError.set(
            status === 409
              ? 'Ese correo ya está en uso. Ingresá otro.'
              : status === 400
                ? 'No pudimos verificar el registro pendiente. Revisá tu contraseña o intentá iniciar sesión.'
                : 'No pudimos corregir el correo. Intentá de nuevo.',
          );
        },
      });
  }

  protected onSubmit(): void {
    if (this.submitting() || this.rateLimit().remaining() > 0) return;
    if (!this.isLogin() && this.registeredEmail()) return;
    this.expirationNoticeDismissed.set(true);
    if (this.isLogin()) {
      this.submitLogin();
      return;
    }
    this.submitAttempted.set(true);
    this.form.markAllAsTouched();
    this.fieldErrors.set({});
    this.formError.set(null);

    if (this.form.invalid || !this.canRegisterWithTerms()) {
      this.focusFirstError();
      return;
    }

    this.submitting.set(true);
    const version = this.acceptedTerms();
    const payload: RegisterRequest = {
      ...this.form.getRawValue(),
      ...(version ? { acceptedTermsVersion: version } : {}),
    };

    this.auth
      .register(payload)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.submitting.set(false);
          this.registeredEmail.set(response.email);
          this.showPassword.set(false);
          this.form.controls.password.reset();
        },
        error: (error: unknown) => {
          this.submitting.set(false);
          if (this.registerRateLimit.handle(error)) return;

          if (error instanceof RegisterError) {
            if (error.code === 'terms_required') {
              this.acceptedTerms.set(null);
              this.terms.reload();
            }
            this.fieldErrors.set(error.fieldErrors);
            this.formError.set(error.formError);
            this.focusFirstError();
            return;
          }

          this.formError.set('Ocurrió un error inesperado. Inténtalo de nuevo.');
        },
      });
  }

  private submitLogin(): void {
    this.loginForm.markAllAsTouched();
    this.fieldErrors.set({});
    this.formError.set(null);
    if (this.loginForm.invalid) {
      this.focusFirstError();
      return;
    }
    this.submitting.set(true);
    const { identifier, password } = this.loginForm.getRawValue();
    this.auth
      .login(identifier, password)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.submitting.set(false)),
      )
      .subscribe({
        next: () => this.redirectAfterLogin(),
        error: (error: unknown) => {
          if (this.loginRateLimit.handle(error)) {
            this.needsConfirmation.set(false);
            return;
          }
          if (error instanceof LoginError) {
            this.needsConfirmation.set(error.code === 'email_not_confirmed');
            const email = identifier.trim();
            this.confirmationEmail.set(
              email && !Validators.email(new FormControl(email)) ? email : '',
            );
            this.fieldErrors.set(error.fieldErrors);
            this.formError.set(error.formError);
            this.focusFirstError();
          } else {
            this.needsConfirmation.set(false);
            this.formError.set('Ocurrió un error inesperado. Inténtalo de nuevo.');
          }
        },
      });
  }

  protected fieldError(field: RegisterField): string | null {
    const serverError = this.fieldErrors()[field];
    if (serverError) {
      return serverError;
    }

    const control = this.form.controls[field];
    if (!control.invalid || (!control.touched && !this.submitAttempted())) {
      return null;
    }

    return this.describeError(field, control.errors ?? {});
  }

  private describeError(field: RegisterField, errors: ValidationErrors): string | null {
    if (errors['required']) {
      if (field === 'email') {
        return 'El email es obligatorio.';
      }
      if (field === 'username') {
        return 'El nombre de usuario es obligatorio.';
      }
      return 'La contraseña es obligatoria.';
    }

    if (field === 'email' && errors['email']) {
      return 'El email no es válido.';
    }

    if (field === 'username' && (errors['minlength'] || errors['maxlength'])) {
      return 'El nombre de usuario debe tener entre 3 y 20 caracteres.';
    }

    if (field === 'username' && errors['pattern']) {
      return 'El nombre de usuario solo puede contener letras, números, guion bajo y punto.';
    }

    if (field === 'password' && errors['minlength']) {
      return 'La contraseña debe tener al menos 8 caracteres.';
    }

    if (field === 'password' && errors['uppercase']) {
      return 'Debe incluir al menos una mayúscula.';
    }

    if (field === 'password' && errors['lowercase']) {
      return 'Debe incluir al menos una minúscula.';
    }

    if (field === 'password' && errors['digit']) {
      return 'Debe incluir al menos un número.';
    }

    return null;
  }
}
