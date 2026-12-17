import { Dialog, DialogModule } from '@angular/cdk/dialog';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, map, of, startWith, Subject, switchMap } from 'rxjs';
import { GroupConfirmation, GroupConfirmationComponent } from './group-confirmation';
import { GroupChatComponent } from './group-chat';
import { GroupClassificationSummaryComponent } from './group-classification-summary';
import { GroupPeopleComponent } from './group-people';
import { groupFilterQuery, readGroupFilters } from './group-list-query';
import { GroupReviewsComponent } from './group-reviews';
import { GroupProfile, GroupsApi } from './groups-api';
import { UserAvatarComponent } from '../../shared/components/user-avatar/user-avatar';

@Component({
  selector: 'app-group-detail',
  imports: [
    DialogModule,
    RouterLink,
    GroupPeopleComponent,
    GroupReviewsComponent,
    GroupChatComponent,
    GroupClassificationSummaryComponent,
    UserAvatarComponent,
  ],
  templateUrl: './group-detail.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class GroupDetailComponent {
  private readonly api = inject(GroupsApi);
  private readonly dialog = inject(Dialog);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly heading = viewChild<ElementRef<HTMLElement>>('heading');
  private readonly membershipNotice = viewChild<ElementRef<HTMLElement>>('membershipNotice');
  private readonly membershipError = viewChild<ElementRef<HTMLElement>>('membershipError');
  private readonly reload = new Subject<void>();
  private focusOnLoad = false;
  protected readonly listQuery = toSignal(
    this.route.queryParamMap.pipe(map((params) => groupFilterQuery(readGroupFilters(params)))),
    { requireSync: true },
  );

  protected readonly group = signal<GroupProfile | null>(null);
  protected readonly error = signal('');
  protected readonly actionError = signal('');
  protected readonly status = signal('');
  protected readonly pending = signal(false);
  protected readonly tab = toSignal(
    this.route.queryParamMap.pipe(
      map((params) => {
        const tab = params.get('tab');
        return tab === 'chat' || tab === 'reviews' ? tab : 'members';
      }),
    ),
    { initialValue: 'members' },
  );

  constructor() {
    this.route.paramMap
      .pipe(
        switchMap((params) => {
          this.focusOnLoad = true;
          this.pending.set(false);
          this.status.set('');
          this.actionError.set('');
          const id = params.get('id')!;
          return this.reload.pipe(
            startWith(undefined),
            switchMap(() => {
              this.group.set(null);
              this.error.set('');
              return this.api.get(id).pipe(
                catchError((response: HttpErrorResponse) => {
                  this.error.set(
                    response.status === 404
                      ? 'El grupo no está disponible.'
                      : 'No pudimos cargar el grupo.',
                  );
                  return of(null);
                }),
              );
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((group) => {
        this.group.set(group);
        if (!this.focusOnLoad) return;
        this.focusOnLoad = false;
        if (
          this.tab() === 'chat' &&
          (group?.membership === 'member' || group?.membership === 'owner')
        )
          return;
        afterNextRender(() => this.heading()?.nativeElement.focus(), { injector: this.injector });
      });
  }

  protected refresh(): void {
    if (!this.pending()) this.reload.next();
  }

  protected join(group: GroupProfile, origin: HTMLButtonElement): void {
    if (this.pending()) return;
    const focused = origin.ownerDocument.activeElement === origin;
    this.pending.set(true);
    this.actionError.set('');
    this.api
      .join(group.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ status }) => {
          if (this.group()?.id !== group.id) return;
          this.pending.set(false);
          this.group.set({ ...group, membership: status });
          this.status.set(status === 'pending' ? 'Solicitud enviada.' : 'Te uniste al grupo.');
          if (focused) this.focusMembershipResult(origin, this.membershipNotice);
        },
        error: (response: HttpErrorResponse) => {
          this.failed(group.id, response);
          if (focused && this.group()?.id === group.id)
            this.focusMembershipResult(origin, this.membershipError);
        },
      });
  }

  protected confirmLeave(group: GroupProfile): void {
    if (this.pending()) return;
    const cancelling = group.membership === 'pending';
    const data: GroupConfirmation = cancelling
      ? {
          title: 'Cancelar solicitud',
          message: 'Podés volver a solicitar acceso más adelante.',
          label: 'Cancelar solicitud',
        }
      : {
          title: 'Salir del grupo',
          message: 'Vas a perder acceso a los miembros y a la actividad del grupo.',
          label: 'Salir del grupo',
        };
    this.dialog
      .open<boolean, GroupConfirmation>(GroupConfirmationComponent, {
        data,
        ariaLabelledBy: 'group-confirmation-title',
        ariaDescribedBy: 'group-confirmation-description',
        autoFocus: '[data-action="cancel"]',
      })
      .closed.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((confirmed) => {
        if (confirmed && this.group()?.id === group.id) this.leave(group.id, cancelling);
      });
  }

  protected confirmDelete(group: GroupProfile): void {
    if (this.pending() || group.membership !== 'owner' || !group.version) return;
    const version = group.version;
    this.dialog
      .open<boolean, GroupConfirmation>(GroupConfirmationComponent, {
        data: {
          title: 'Eliminar grupo',
          message: `Si eliminás ${group.name}, dejará de aparecer en Grupos y sus miembros perderán el acceso.`,
          label: 'Eliminar grupo',
        },
        ariaLabelledBy: 'group-confirmation-title',
        ariaDescribedBy: 'group-confirmation-description',
        autoFocus: '[data-action="cancel"]',
      })
      .closed.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((confirmed) => {
        if (!confirmed || this.group()?.id !== group.id || this.pending()) return;
        this.pending.set(true);
        this.actionError.set('');
        this.api
          .deleteGroup(group.id, version)
          .pipe(takeUntilDestroyed(this.destroyRef))
          .subscribe({
            next: () => {
              if (this.group()?.id === group.id)
                void this.router.navigate(['/groups'], {
                  replaceUrl: true,
                  queryParams: this.listQuery(),
                });
            },
            error: (response: HttpErrorResponse) => {
              if (this.group()?.id !== group.id) return;
              this.pending.set(false);
              this.actionError.set(
                response.error?.detail || 'No pudimos eliminar el grupo. Volvé a intentarlo.',
              );
              if (response.status === 404 || response.status === 412) this.refresh();
            },
          });
      });
  }

  private leave(id: number, cancelling: boolean): void {
    this.pending.set(true);
    this.actionError.set('');
    this.api
      .leave(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          if (this.group()?.id !== id) return;
          this.pending.set(false);
          this.status.set(cancelling ? 'Solicitud cancelada.' : 'Saliste del grupo.');
          this.focusOnLoad = true;
          this.refresh();
        },
        error: (response: HttpErrorResponse) => this.failed(id, response),
      });
  }

  private focusMembershipResult(
    origin: HTMLButtonElement,
    target: () => ElementRef<HTMLElement> | undefined,
  ): void {
    afterNextRender(
      () => {
        const { activeElement, body } = origin.ownerDocument;
        if (activeElement === origin || activeElement === body) target()?.nativeElement.focus();
      },
      { injector: this.injector },
    );
  }

  private failed(id: number, response: HttpErrorResponse): void {
    if (this.group()?.id !== id) return;
    this.pending.set(false);
    this.actionError.set(
      response.error?.detail || 'No pudimos actualizar tu membresía. Volvé a intentarlo.',
    );
  }
}
