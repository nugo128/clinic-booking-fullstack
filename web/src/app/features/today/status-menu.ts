import { ChangeDetectionStrategy, Component, ElementRef, afterRenderEffect, input, output, viewChildren } from '@angular/core';
import { AppointmentDto, Status } from '../../core/api-types';
import { STATUS_LABEL } from '../../domain/constants';
import { Icon } from '../../shared/ui/icon';
import { STATUS_ICON } from '../../shared/ui/status-pill';

/** role="menu" popover listing only the allowed targets. Arrow keys move, Enter picks, Escape closes. */
@Component({
  selector: 'app-status-menu',
  imports: [Icon],
  template: `
    <div class="menu" role="menu" [attr.aria-label]="'Change status for ' + appt().clientName" [style.top.px]="pos().top" [style.left.px]="pos().left"
         (keydown)="onKey($event)">
      <div class="menu-title" aria-hidden="true">Change status</div>
      @for (to of nonCancel(); track to) {
        <button type="button" role="menuitem" class="menu-item" [class]="'menu-item ' + to" tabindex="-1" #item (click)="pick.emit(to)">
          <app-icon [name]="icon[to]" />{{ to === 'confirmed' && appt().status === 'cancelled' ? 'Restore' : label[to] }}
        </button>
      }
      @if (canCancel()) {
        <div class="menu-sep" role="separator"></div>
        <button type="button" role="menuitem" class="menu-item cancelled" tabindex="-1" #item (click)="pick.emit('cancelled')">
          <app-icon name="slash" />Cancel appointment
        </button>
      }
    </div>`,
  host: { style: 'display:contents' },
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StatusMenu {
  readonly appt = input.required<AppointmentDto>();
  readonly pos = input.required<{ top: number; left: number }>();
  readonly pick = output<Status>();
  readonly closed = output<void>();
  protected readonly label = STATUS_LABEL;
  protected readonly icon = STATUS_ICON;
  private readonly items = viewChildren<ElementRef<HTMLButtonElement>>('item');

  protected nonCancel(): Status[] { return this.appt().allowedTransitions.filter((s) => s !== 'cancelled'); }
  protected canCancel(): boolean { return this.appt().allowedTransitions.includes('cancelled'); }

  constructor() {
    afterRenderEffect(() => { this.items()[0]?.nativeElement.focus(); });
  }

  protected onKey(e: KeyboardEvent): void {
    const list = this.items().map((r) => r.nativeElement);
    const i = list.indexOf(document.activeElement as HTMLButtonElement);
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      const n = list.length;
      list[(i + (e.key === 'ArrowDown' ? 1 : -1) + n) % n]?.focus();
    } else if (e.key === 'Home' || e.key === 'End') {
      e.preventDefault();
      list[e.key === 'Home' ? 0 : list.length - 1]?.focus();
    } else if (e.key === 'Escape' || e.key === 'Tab') {
      e.preventDefault();
      this.closed.emit();
    }
  }
}
