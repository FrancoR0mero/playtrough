import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RoleChangeConfirmation } from './models/admin-users';
import { ConfirmationContentComponent } from '../../shared/components/confirmation/confirmation-content';
import { APP_ROLES, AppRole } from '../../core/authorization/roles';

const access: Partial<Record<AppRole, string>> = {
  Moderator: 'la cola y las decisiones de moderación',
  Admin: 'las herramientas administrativas y la gestión de roles',
};

@Component({
  selector: 'app-confirm-role-change',
  imports: [ConfirmationContentComponent],
  templateUrl: './confirm-role-change.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ConfirmRoleChangeComponent {
  protected readonly change = inject<RoleChangeConfirmation>(DIALOG_DATA);
  protected readonly dialog = inject<DialogRef<boolean>>(DialogRef);
  protected readonly effect = this.describeChange();

  private describeChange(): string {
    const before = APP_ROLES.indexOf(this.change.user.role);
    const after = APP_ROLES.indexOf(this.change.role);
    const scopes = APP_ROLES.slice(Math.min(before, after) + 1, Math.max(before, after) + 1)
      .map((role) => access[role])
      .filter(Boolean)
      .join(' y ');
    return (after > before ? 'Tendrá acceso a ' : 'Perderá acceso a ') + scopes + '.';
  }
}
