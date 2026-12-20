import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { REMINDER_LABEL, ReminderStatus, Status, STATUS_LABEL } from '../../domain/constants';
import { Icon, IconName } from './icon';

export const STATUS_ICON: Record<Status, IconName> = { confirmed: 'ring', checked_in: 'halfRing', done: 'checkCircle', no_show: 'xCircle', cancelled: 'slash' };
const REMINDER_ICON: Record<ReminderStatus, IconName> = { pending: 'clock', sending: 'send', sent: 'checkCircle', failed: 'alert' };

/** Status as colour + icon + text (never colour alone). Read-only; the menu button variant lives in StatusMenu. */
@Component({
  selector: 'app-status-pill',
  imports: [Icon],
  template: `<span class="pill" [class]="kind()"><app-icon [name]="icon()" /><span class="pill-label">{{ label() }}</span></span>`,
  host: { style: 'display:contents' },
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StatusPill {
  readonly status = input<Status | null>(null);
  readonly reminder = input<ReminderStatus | null>(null);
  protected readonly kind = computed(() => 'pill ' + (this.status() ?? this.reminder() ?? ''));
  protected readonly icon = computed<IconName>(() => this.status() ? STATUS_ICON[this.status()!] : REMINDER_ICON[this.reminder() ?? 'pending']);
  protected readonly label = computed(() => this.status() ? STATUS_LABEL[this.status()!] : REMINDER_LABEL[this.reminder() ?? 'pending']);
}
