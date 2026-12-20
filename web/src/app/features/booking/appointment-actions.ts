import { inject, Injectable } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiError, errorMessage } from '../../core/api-error';
import { AppointmentDto, Status } from '../../core/api-types';
import { ClinicApi } from '../../core/clinic-api';
import { DataEvents } from '../../core/data-events';
import { ToastService } from '../../core/toast.service';

/** Status changes with confirmation toasts; cancelling offers Undo (which restores through the API). */
@Injectable({ providedIn: 'root' })
export class AppointmentActions {
  private readonly api = inject(ClinicApi);
  private readonly toast = inject(ToastService);
  private readonly events = inject(DataEvents);

  async changeStatus(a: AppointmentDto, to: Status): Promise<AppointmentDto | null> {
    try {
      const updated = await firstValueFrom(this.api.changeStatus(a.id, { status: to, version: a.version }));
      this.events.changed();
      const name = a.clientName;
      const label: Record<Status, string> = {
        checked_in: a.status === 'done' ? `${name} reopened as checked in` : `${name} checked in`,
        done: `${name} marked as done`,
        no_show: `${name} marked as no-show`,
        cancelled: `Appointment cancelled · ${name}`,
        confirmed: a.status === 'cancelled' ? `Appointment restored · ${name}` : `${name} set back to confirmed`
      };
      if (to === 'cancelled') {
        this.toast.show(label[to], { action: { label: 'Undo', run: () => void this.changeStatus(updated, 'confirmed') } });
      } else {
        this.toast.show(label[to]);
      }
      return updated;
    } catch (e) {
      this.toast.error(errorMessage(e));
      if (ApiError.is(e) && (e.status === 409 || e.status === 404)) this.events.changed();
      return null;
    }
  }
}
