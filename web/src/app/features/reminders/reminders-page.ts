import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/api-error';
import { ReminderCountsDto, ReminderDto, ReminderFilter } from '../../core/api-types';
import { ClinicApi } from '../../core/clinic-api';
import { DataEvents } from '../../core/data-events';
import { ToastService } from '../../core/toast.service';
import { parseHm } from '../../domain/dates';
import { fmtDateShort, fmtDTShort, fmtTime } from '../../domain/format';
import { Icon } from '../../shared/ui/icon';
import { StatusPill } from '../../shared/ui/status-pill';

const PAGE = 50;
const EMPTY: Record<ReminderFilter, [string, string]> = {
  pending: ['Nothing waiting to send', 'New bookings add a reminder here automatically.'],
  failed: ['No failed reminders', "Messages that can't be delivered show up here for a retry."],
  sent: ['Nothing sent yet', 'Sent reminders will appear here.'],
  all: ['No reminders', 'Reminders appear when appointments are booked.']
};

@Component({
  selector: 'app-reminders-page',
  imports: [Icon, StatusPill],
  templateUrl: './reminders-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class RemindersPage {
  private readonly api = inject(ClinicApi);
  private readonly events = inject(DataEvents);
  private readonly toast = inject(ToastService);
  protected readonly demo = this.api.mode === 'demo';

  protected readonly filter = signal<ReminderFilter>('pending');
  protected readonly limit = signal(PAGE);
  protected readonly rows = signal<ReminderDto[]>([]);
  protected readonly total = signal(0);
  protected readonly counts = signal<ReminderCountsDto>({ pending: 0, failed: 0, sent: 0, all: 0 });
  protected readonly loaded = signal(false);
  protected readonly sending = signal<ReadonlySet<number>>(new Set());
  protected readonly tabs: { key: ReminderFilter; label: string }[] = [
    { key: 'pending', label: 'Pending' }, { key: 'failed', label: 'Failed' }, { key: 'sent', label: 'Sent' }, { key: 'all', label: 'All' }
  ];
  protected readonly empty = EMPTY;
  private seq = 0;

  constructor() {
    effect(() => {
      const f = this.filter(), l = this.limit();
      this.events.version();
      untracked(() => void this.load(f, l));
    });
    // The reminder job runs on the server every 30 s; keep the queue current without a reload.
    const id = setInterval(() => void this.load(this.filter(), this.limit()), 15_000);
    inject(DestroyRef).onDestroy(() => clearInterval(id));
  }

  private async load(f: ReminderFilter, limit: number): Promise<void> {
    const seq = ++this.seq;
    try {
      const [page, counts] = await Promise.all([firstValueFrom(this.api.reminders(f, 1, limit)), firstValueFrom(this.api.reminderCounts())]);
      if (seq !== this.seq) return;
      this.rows.set(page.items);
      this.total.set(page.total);
      this.counts.set(counts);
    } catch (e) {
      if (seq === this.seq && !this.loaded()) this.toast.error(errorMessage(e));
    } finally {
      if (seq === this.seq) this.loaded.set(true);
    }
  }

  protected setFilter(f: ReminderFilter): void { this.limit.set(PAGE); this.filter.set(f); }
  protected more(): void { this.limit.update((l) => l + PAGE); }

  protected async send(r: ReminderDto): Promise<void> {
    if (this.sending().has(r.id)) return;
    this.sending.update((s) => new Set(s).add(r.id));
    try {
      const res = await firstValueFrom(this.api.sendReminder(r.id));
      if (res.status === 'sent') this.toast.show(`Reminder sent to ${res.clientName}`);
      else this.toast.error(`Sending failed: ${res.error ?? 'Unknown error'}`);
    } catch (e) {
      this.toast.error(errorMessage(e));
    } finally {
      this.sending.update((s) => { const n = new Set(s); n.delete(r.id); return n; });
      this.events.changed();
    }
  }

  protected timeText(r: ReminderDto): string {
    if (this.sending().has(r.id)) return 'Sending now…';
    if (r.status === 'sent') return 'Sent ' + fmtDTShort(r.sentAt!);
    if (r.status === 'failed') return 'Failed ' + fmtDTShort(r.attemptedAt ?? r.scheduledAt) + ' — ' + (r.error ?? 'Unknown error');
    if (r.error) return `Retry ${fmtDTShort(r.scheduledAt)} — attempt ${r.attempts} failed: ${r.error}`;
    return 'Scheduled ' + fmtDTShort(r.scheduledAt);
  }
  protected when(r: ReminderDto): string {
    return `${fmtDateShort(r.appointmentDate)} · ${fmtTime(parseHm(r.appointmentStart)!)} · ${r.doctorShortName}`;
  }
}
