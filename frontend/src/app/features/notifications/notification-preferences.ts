import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  afterNextRender,
  inject,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { NotificationPreference, NotificationsApi } from './notifications-api';

const categoryLabels: Record<string, { title: string; description: string }> = {
  friends: { title: 'Amistades', description: 'Solicitudes de amistad y aceptaciones.' },
  interactions: {
    title: 'Interacciones',
    description: 'Me gusta y comentarios en tus publicaciones.',
  },
  groups: { title: 'Grupos', description: 'Solicitudes de ingreso y cambios de membresía.' },
  account: { title: 'Cuenta', description: 'Cambios importantes de tu cuenta y suscripción.' },
  moderation: { title: 'Moderación', description: 'Decisiones y respuestas a tus apelaciones.' },
};

type PreferenceSave = { state: 'saving' | 'saved' } | { state: 'error'; enabled: boolean };

@Component({
  selector: 'app-notification-preferences',
  imports: [RouterLink],
  templateUrl: './notification-preferences.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NotificationPreferencesComponent implements OnInit {
  private readonly api = inject(NotificationsApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly heading = viewChild<ElementRef<HTMLElement>>('heading');
  private readonly items = signal<NotificationPreference[]>([]);
  protected readonly optional = computed(() => this.items().filter((option) => option.editable));
  protected readonly essential = computed(() => this.items().filter((option) => !option.editable));
  protected readonly loading = signal(false);
  protected readonly loadError = signal(false);
  protected readonly saves = signal<ReadonlyMap<string, PreferenceSave>>(new Map());

  constructor() {
    afterNextRender(() => this.heading()?.nativeElement.focus());
  }

  ngOnInit(): void {
    this.load();
  }

  protected label(category: string) {
    return categoryLabels[category] ?? { title: category, description: '' };
  }

  protected load(): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.loadError.set(false);
    this.api
      .preferences()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: (preferences) => this.items.set(preferences),
        error: () => this.loadError.set(true),
      });
  }

  protected change(option: NotificationPreference, input: HTMLInputElement): void {
    const current = this.items().find((item) => item.category === option.category);
    if (!current) return;
    if (this.saves().get(option.category)?.state === 'saving') {
      input.checked = current.enabled;
      return;
    }
    this.save(current, input.checked, input);
  }

  protected retry(option: NotificationPreference, input: HTMLInputElement): void {
    const failed = this.saves().get(option.category);
    if (failed?.state !== 'error') return;
    input.focus({ preventScroll: true });
    this.save(option, failed.enabled, input);
  }

  private save(option: NotificationPreference, enabled: boolean, input: HTMLInputElement): void {
    if (!option.editable || option.enabled === enabled) return;
    this.setSave(option.category, { state: 'saving' });
    this.replace({ ...option, enabled });
    this.api
      .setPreference(option.category, enabled)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (saved) => {
          this.replace(saved);
          this.setSave(saved.category, { state: 'saved' });
        },
        error: () => {
          input.checked = option.enabled;
          this.replace(option);
          this.setSave(option.category, { state: 'error', enabled });
        },
      });
  }

  private setSave(category: string, save: PreferenceSave): void {
    this.saves.update((items) => new Map(items).set(category, save));
  }

  private replace(preference: NotificationPreference): void {
    this.items.update((items) =>
      items.map((item) => (item.category === preference.category ? preference : item)),
    );
  }
}
