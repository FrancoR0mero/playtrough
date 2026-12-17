import { MagneticActionDirective } from '../../shared/directives/magnetic-action';
import { HttpErrorResponse } from '@angular/common/http';
import { Clipboard } from '@angular/cdk/clipboard';
import { Dialog, DialogModule } from '@angular/cdk/dialog';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, map, of, startWith, Subject, switchMap } from 'rxjs';
import { normalizePlainText } from '../../shared/plain-text';
import { UserAvatarComponent } from '../../shared/components/user-avatar/user-avatar';
import { GroupTagPickerComponent } from './group-tag-picker';
import { GroupConfirmation, GroupConfirmationComponent } from './group-confirmation';
import { groupFilterQuery, readGroupFilters } from './group-list-query';
import { GroupClassificationCatalog, GroupPrivacy, GroupProfile, GroupsApi } from './groups-api';

@Component({
  selector: 'app-group-form',
  imports: [
    MagneticActionDirective,
    ReactiveFormsModule,
    RouterLink,
    GroupTagPickerComponent,
    DialogModule,
    UserAvatarComponent,
  ],
  templateUrl: './group-form.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GroupFormComponent implements OnInit {
  private readonly api = inject(GroupsApi);
  private readonly clipboard = inject(Clipboard);
  private readonly dialogs = inject(Dialog);
  private readonly injector = inject(Injector);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly reload = new Subject<void>();
  private readonly group = signal<GroupProfile | null>(null);
  private readonly section = viewChild<ElementRef<HTMLElement>>('section');
  protected readonly listQuery = toSignal(
    this.route.queryParamMap.pipe(map((params) => groupFilterQuery(readGroupFilters(params)))),
    { requireSync: true },
  );

  protected readonly form = new FormGroup({
    name: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(80)],
    }),
    description: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(500)],
    }),
    genreId: new FormControl('', { nonNullable: true, validators: Validators.required }),
    subgenreIds: new FormControl<string[]>([], { nonNullable: true }),
    tagIds: new FormControl<string[]>([], { nonNullable: true }),
    privacy: new FormControl<GroupPrivacy>('public', { nonNullable: true }),
  });
  protected readonly genreId = toSignal(this.form.controls.genreId.valueChanges, {
    initialValue: '',
  });
  protected readonly catalog = signal<GroupClassificationCatalog | null>(null);
  protected readonly availableSubgenres = computed(
    () => this.catalog()?.subgenres.filter((item) => item.genreId === this.genreId()) ?? [],
  );
  protected readonly keepsExistingGenre = computed(() => {
    const group = this.group();
    return (
      this.genreId() === 'otros' && group?.genre.id === 'otros' && group.subgenres.length === 0
    );
  });
  protected readonly catalogLoading = signal(false);
  protected readonly catalogError = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly editId = signal<string | null>(null);
  protected readonly groupLoading = signal(false);
  protected readonly groupError = signal('');
  protected readonly conflict = signal(false);
  protected readonly draftCopy = signal('');
  protected readonly copyNotice = signal('');
  protected readonly photoChange = signal<File | 'remove' | null>(null);
  protected readonly photoError = signal('');
  protected readonly currentPhoto = computed(() => this.group()?.photoUrl ?? null);
  private readonly photoPreview = signal<string | null>(null);
  protected readonly displayedPhoto = computed(() =>
    this.photoChange() === 'remove' ? null : this.photoPreview() ?? this.currentPhoto(),
  );

  ngOnInit(): void {
    this.destroyRef.onDestroy(() => this.clearPhotoChange());
    this.loadCatalog();
    this.focusField('#group-form-title');
    this.route.paramMap
      .pipe(
        switchMap((params) => {
          const id = params.get('id');
          this.editId.set(id);
          this.clearPhotoChange();
          this.saving.set(false);
          this.conflict.set(false);
          this.error.set('');
          this.draftCopy.set('');
          this.copyNotice.set('');
          if (id === null) {
            this.form.reset();
            return of(null);
          }
          return this.reload.pipe(
            startWith(undefined),
            switchMap(() => {
              const restoring = this.conflict();
              if (!restoring) this.group.set(null);
              this.groupLoading.set(true);
              this.groupError.set('');
              this.error.set('');
              return this.api.get(id).pipe(
                catchError((response: HttpErrorResponse) => {
                  if (restoring) {
                    this.error.set(
                      'No pudimos cargar la versión actual. Tu borrador sigue disponible.',
                    );
                    this.focusField('#group-save-error');
                  } else {
                    this.groupError.set(
                      response.status === 404
                        ? 'El grupo no está disponible.'
                        : 'No pudimos cargar el grupo.',
                    );
                  }
                  return of(null);
                }),
              );
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((group) => {
        this.groupLoading.set(false);
        if (!group) return;
        if (group.membership !== 'owner' || !group.version) {
          if (this.conflict()) {
            this.error.set('Ya no podés editar este grupo. Todavía podés copiar tu borrador.');
            this.focusField('#group-save-error');
          } else {
            this.groupError.set('Solo el propietario puede editar este grupo.');
          }
          return;
        }
        const restored = this.conflict();
        this.form.reset({
          name: group.name,
          description: group.description,
          genreId: group.genre.id,
          subgenreIds: group.subgenres.map((item) => item.id),
          tagIds: group.tags.map((item) => item.id),
          privacy: group.privacy,
        });
        this.group.set(group);
        this.clearPhotoChange();
        this.conflict.set(false);
        this.draftCopy.set('');
        this.copyNotice.set('');
        if (restored) this.focusField('#group-name');
      });
  }

  protected reloadGroup(): void {
    this.reload.next();
  }

  protected confirmReload(): void {
    if (!this.conflict() || this.groupLoading()) return;
    const editId = this.editId();
    this.dialogs
      .open<boolean, GroupConfirmation>(GroupConfirmationComponent, {
        data: {
          title: '¿Descartar el borrador?',
          message: 'Al cargar la versión actual se reemplazarán tus cambios en este formulario.',
          label: 'Descartar y cargar',
        },
        ariaLabelledBy: 'group-confirmation-title',
        ariaDescribedBy: 'group-confirmation-description',
        autoFocus: '[data-action="cancel"]',
      })
      .closed.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((confirmed) => {
        if (confirmed && this.editId() === editId && this.conflict()) this.reloadGroup();
      });
  }

  protected copyDraft(): void {
    const { name, description, privacy, genreId, subgenreIds, tagIds } = this.form.getRawValue();
    const catalog = this.catalog();
    const text = [
      `Nombre: ${name}`,
      `Descripción: ${description}`,
      `Privacidad: ${privacy === 'private' ? 'Privado' : 'Público'}`,
      `Género: ${catalog?.genres.find((genre) => genre.id === genreId)?.name ?? genreId}`,
      `Subgéneros: ${subgenreIds.map((id) => catalog?.subgenres.find((item) => item.id === id)?.name ?? id).join(', ')}`,
      `Etiquetas: ${tagIds.map((id) => catalog?.tags.find((item) => item.id === id)?.name ?? id).join(', ')}`,
    ].join('\n');
    if (this.clipboard.copy(text)) {
      this.copyNotice.set('Borrador copiado.');
    } else {
      this.draftCopy.set(text);
      this.copyNotice.set('Seleccioná y copiá el texto del borrador.');
      this.focusField('#group-draft-copy');
    }
  }

  protected loadCatalog(): void {
    this.catalogLoading.set(true);
    this.catalogError.set(false);
    this.api
      .classification()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (catalog) => {
          this.catalog.set(catalog);
          this.catalogLoading.set(false);
        },
        error: () => {
          this.catalogError.set(true);
          this.catalogLoading.set(false);
        },
      });
  }

  protected resetSubgenres(): void {
    this.form.controls.subgenreIds.reset();
  }

  protected toggleSubgenre(id: string, checked: boolean): void {
    const control = this.form.controls.subgenreIds;
    control.setValue(
      checked ? [...control.value, id] : control.value.filter((item) => item !== id),
    );
  }

  protected selectPhoto(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file || this.saving()) return;
    if (file.size > 5 * 1024 * 1024) {
      this.photoError.set('La foto debe pesar hasta 5 MB.');
      return;
    }
    if (
      !file.size ||
      !/\.(jpe?g|png|webp)$/i.test(file.name) ||
      !['image/jpeg', 'image/png', 'image/webp'].includes(file.type)
    ) {
      this.photoError.set('Elegí una imagen JPG, PNG o WebP.');
      return;
    }
    this.clearPhotoChange();
    this.photoChange.set(file);
    this.photoPreview.set(URL.createObjectURL(file));
  }

  protected clearPhotoChange(): void {
    const preview = this.photoPreview();
    if (preview) URL.revokeObjectURL(preview);
    this.photoPreview.set(null);
    this.photoChange.set(null);
    this.photoError.set('');
  }

  protected removeGroupPhoto(): void {
    this.clearPhotoChange();
    this.photoChange.set('remove');
  }

  protected save(): void {
    const group = this.group();
    const editId = this.editId();
    if (
      this.saving() ||
      this.catalogLoading() ||
      this.catalogError() ||
      this.conflict() ||
      (editId !== null && !group?.version)
    )
      return;
    this.error.set('');
    this.photoError.set('');
    const { name, description, genreId, subgenreIds, tagIds, privacy } = this.form.getRawValue();
    const draft = {
      name: normalizePlainText(name),
      description: normalizePlainText(description),
      genreId,
      subgenreIds,
      tagIds,
      privacy,
    };
    this.form.patchValue({ name: draft.name, description: draft.description });
    this.form.markAllAsTouched();
    if (this.form.invalid || (!subgenreIds.length && !this.keepsExistingGenre())) {
      this.focusField('form [aria-invalid="true"], #group-subgenres-invalid input');
      return;
    }

    this.saving.set(true);
    const photo = this.photoChange();
    const request = group?.version
      ? this.api.update(group.id, draft, group.version, photo ?? undefined).pipe(map(() => group.id))
      : this.api
          .create(draft, photo && photo !== 'remove' ? photo : undefined)
          .pipe(map((created) => created.id));
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (id) => {
        if (this.editId() === editId)
          void this.router.navigate(['/groups', id], {
            replaceUrl: group !== null,
            queryParams: this.listQuery(),
          });
      },
      error: (response: HttpErrorResponse) => {
        if (this.editId() !== editId) return;
        this.saving.set(false);
        if (response.status === 412) {
          this.conflict.set(true);
          this.error.set(
            'El grupo cambió mientras editabas. Podés copiar tu borrador antes de cargar la versión actual.',
          );
          this.focusField('#group-save-error');
          return;
        }
        if (photo && photo !== 'remove') {
          const code = response.error?.code ?? response.error?.extensions?.code;
          const messages: Record<string, string> = {
            invalid_avatar: 'Elegí una imagen JPG, PNG o WebP válida, sin animación.',
            invalid_avatar_dimensions:
              'La foto debe tener entre 64 y 4096 píxeles por lado y hasta 16 megapíxeles.',
          };
          const message =
            response.status === 413
              ? 'La foto debe pesar hasta 5 MB.'
              : response.status === 429
                ? 'Esperá un momento antes de volver a subir la foto.'
                : messages[code];
          if (message) {
            this.photoError.set(message);
            this.focusField('#group-photo');
            return;
          }
        }
        const fields = response.status === 400 ? response.error?.errors : undefined;
        const first =
          fields &&
          Object.values(fields)
            .flat()
            .find((value) => typeof value === 'string');
        this.error.set(
          typeof first === 'string'
            ? first
            : group
              ? 'No pudimos guardar los cambios. Volvé a intentarlo.'
              : 'No pudimos crear el grupo. Volvé a intentarlo.',
        );
        this.focusField('#group-save-error');
      },
    });
  }

  private focusField(selector: string): void {
    afterNextRender(
      () => this.section()?.nativeElement.querySelector<HTMLElement>(selector)?.focus(),
      { injector: this.injector },
    );
  }
}
