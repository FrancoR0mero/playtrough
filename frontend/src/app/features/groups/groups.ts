import { MagneticActionDirective } from '../../shared/directives/magnetic-action';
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
  viewChildren,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { GroupClassificationSummaryComponent } from './group-classification-summary';
import { UserAvatarComponent } from '../../shared/components/user-avatar/user-avatar';
import { groupFilterQuery, readGroupFilters } from './group-list-query';
import { GroupTagPickerComponent } from './group-tag-picker';
import { GroupClassificationCatalog, GroupFilters, GroupsApi, SocialGroup } from './groups-api';

@Component({
  selector: 'app-groups',
  imports: [
    MagneticActionDirective,
    ReactiveFormsModule,
    RouterLink,
    GroupClassificationSummaryComponent,
    GroupTagPickerComponent,
    UserAvatarComponent,
  ],
  templateUrl: './groups.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GroupsComponent implements OnInit {
  private readonly api = inject(GroupsApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly heading = viewChild<ElementRef<HTMLElement>>('heading');
  private readonly rows = viewChildren<ElementRef<HTMLAnchorElement>>('row');
  private readonly more = viewChild<ElementRef<HTMLButtonElement>>('more');
  private readonly retry = viewChild<ElementRef<HTMLButtonElement>>('retry');
  private request?: Subscription;
  protected readonly filters = signal<GroupFilters>(
    readGroupFilters(this.route.snapshot.queryParamMap),
  );
  protected readonly listQuery = computed(() => groupFilterQuery(this.filters()));
  protected readonly filterCount = computed(() => {
    const { genreId, subgenreId, tagIds } = this.filters();
    return Number(!!genreId) + Number(!!subgenreId) + tagIds.length;
  });
  protected readonly activeFilters = computed(() => {
    const { genreId, subgenreId, tagIds } = this.filters();
    const catalog = this.catalog();
    return [
      catalog?.genres.find((item) => item.id === genreId)?.name,
      catalog?.subgenres.find((item) => item.id === subgenreId)?.name,
      ...tagIds.map((id) => catalog?.tags.find((item) => item.id === id)?.name),
    ].filter(Boolean);
  });

  protected readonly form = new FormGroup({
    q: new FormControl('', { nonNullable: true, validators: Validators.maxLength(100) }),
    genreId: new FormControl('', { nonNullable: true }),
    subgenreId: new FormControl('', { nonNullable: true }),
    tagIds: new FormControl<string[]>([], { nonNullable: true }),
  });
  protected readonly items = signal<SocialGroup[]>([]);
  protected readonly catalog = signal<GroupClassificationCatalog | null>(null);
  protected readonly genreId = toSignal(this.form.controls.genreId.valueChanges, {
    initialValue: '',
  });
  protected readonly subgenres = computed(
    () => this.catalog()?.subgenres.filter((item) => item.genreId === this.genreId()) ?? [],
  );
  protected readonly cursor = signal<number | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly catalogLoading = signal(false);
  protected readonly catalogError = signal(false);
  protected readonly pageNotice = signal('');

  ngOnInit(): void {
    this.loadCatalog();
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const filters = readGroupFilters(params);
      this.filters.set(filters);
      this.form.setValue(filters);
      this.resetResults();
    });
    afterNextRender(() => this.heading()?.nativeElement.focus(), { injector: this.injector });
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

  protected search(): void {
    if (this.form.invalid) return;
    const filters = this.form.getRawValue();
    const target = this.router.createUrlTree([], {
      relativeTo: this.route,
      queryParams: groupFilterQuery({ ...filters, q: filters.q.trim() }),
    });
    if (this.router.serializeUrl(target) === this.router.url) this.resetResults();
    else void this.router.navigateByUrl(target);
  }

  private resetResults(): void {
    this.items.set([]);
    this.cursor.set(null);
    this.pageNotice.set('');
    this.load(null);
  }

  protected load(cursor: number | null, trigger?: HTMLButtonElement): void {
    if (trigger && this.loading()) return;
    const origin = trigger?.ownerDocument.activeElement === trigger ? trigger : undefined;
    const filters = this.filters();
    const offset = cursor === null ? 0 : this.items().length;
    this.request?.unsubscribe();
    this.loading.set(true);
    this.error.set('');
    this.pageNotice.set('');
    this.request = this.api
      .list(filters, cursor)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (page) => {
          const items = cursor === null ? [] : this.items();
          const groups = new Map(items.map((group) => [group.id, group]));
          page.items.forEach((group) => groups.set(group.id, group));
          this.items.set([...groups.values()]);
          this.cursor.set(page.nextCursor);
          this.loading.set(false);
          if (cursor !== null) {
            const added = groups.size - offset;
            this.pageNotice.set(added === 1 ? 'Se cargó 1 grupo.' : `Se cargaron ${added} grupos.`);
          }
          this.restoreFocus(
            origin,
            filters,
            () => this.rows()[offset]?.nativeElement ?? this.more()?.nativeElement,
          );
        },
        error: () => {
          this.error.set('No pudimos cargar los grupos.');
          this.loading.set(false);
          this.restoreFocus(origin, filters, () => this.retry()?.nativeElement);
        },
      });
  }

  private restoreFocus(
    origin: HTMLButtonElement | undefined,
    filters: GroupFilters,
    target: () => HTMLElement | undefined,
  ): void {
    if (!origin) return;
    afterNextRender(
      () => {
        const { activeElement, body } = origin.ownerDocument;
        if (this.filters() === filters && (activeElement === origin || activeElement === body))
          (target() ?? this.heading()?.nativeElement)?.focus();
      },
      { injector: this.injector },
    );
  }
}
