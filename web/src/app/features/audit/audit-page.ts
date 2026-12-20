import { ChangeDetectionStrategy, Component, computed, effect, ElementRef, inject, signal, untracked, viewChild } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/api-error';
import { AuditEntryDto } from '../../core/api-types';
import { ClinicApi } from '../../core/clinic-api';
import { DataEvents } from '../../core/data-events';
import { MetaStore } from '../../core/meta-store';
import { ToastService } from '../../core/toast.service';
import { Icon } from '../../shared/ui/icon';
import { ROLE_LABEL } from '../../shared/roles';

const PAGE = 50;
const ACTIONS: { value: string; label: string }[] = [
  { value: '', label: 'All actions' },
  { value: 'appointment.', label: 'Appointments' },
  { value: 'reminder.', label: 'Reminders' },
  { value: 'client.', label: 'Clients' },
  { value: 'auth.', label: 'Sign-ins' },
  { value: 'demo.', label: 'Demo data' }
];

@Component({
  selector: 'app-audit-page',
  imports: [Icon],
  templateUrl: './audit-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AuditPage {
  private readonly api = inject(ClinicApi);
  private readonly meta = inject(MetaStore);
  private readonly toast = inject(ToastService);
  private readonly events = inject(DataEvents);
  private readonly confirm = viewChild.required<ElementRef<HTMLDialogElement>>('confirm');

  protected readonly actions = ACTIONS;
  protected readonly action = signal('');
  protected readonly actor = signal('');
  protected readonly limit = signal(PAGE);
  protected readonly rows = signal<AuditEntryDto[]>([]);
  protected readonly total = signal(0);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly resetting = signal(false);
  private seq = 0;

  private readonly fmt = computed(() => new Intl.DateTimeFormat('en-US', { timeZone: this.meta.timeZone(), month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit', second: '2-digit' }));

  constructor() {
    effect(() => {
      const q = { action: this.action(), actor: this.actor(), page: 1, pageSize: this.limit() };
      this.events.version();
      untracked(() => void this.load(q));
    });
  }

  private async load(q: { action: string; actor: string; page: number; pageSize: number }): Promise<void> {
    const seq = ++this.seq;
    try {
      const page = await firstValueFrom(this.api.audit(q));
      if (seq !== this.seq) return;
      this.rows.set(page.items);
      this.total.set(page.total);
      this.error.set(null);
    } catch (e) {
      if (seq === this.seq) this.error.set(errorMessage(e));
    } finally {
      if (seq === this.seq) this.loaded.set(true);
    }
  }

  protected setAction(v: string): void { this.limit.set(PAGE); this.action.set(v); }
  protected setActor(v: string): void { this.limit.set(PAGE); this.actor.set(v); }
  protected more(): void { this.limit.update((l) => l + PAGE); }

  protected at(e: AuditEntryDto): string { return this.fmt().format(new Date(e.at)); }
  protected role(e: AuditEntryDto): string { return e.actorRole === 'System' ? 'System' : ROLE_LABEL[e.actorRole]; }
  protected changes(e: AuditEntryDto): { key: string; from: string; to: string }[] {
    return Object.entries(e.changes ?? {}).map(([key, v]) => ({ key, from: v.from || '—', to: v.to || '—' }));
  }
  protected kind(e: AuditEntryDto): string {
    if (e.action.endsWith('failed') || e.action.endsWith('login_failed')) return 'bad';
    if (e.actorRole === 'System') return 'sys';
    return '';
  }

  protected askReset(): void { this.confirm().nativeElement.showModal(); }
  protected closeReset(): void { this.confirm().nativeElement.close(); }
  protected async reset(): Promise<void> {
    this.resetting.set(true);
    try {
      await firstValueFrom(this.api.resetDemo());
      this.closeReset();
      this.toast.show('Demo data reset');
      this.events.changed();
    } catch (e) {
      this.toast.error(errorMessage(e));
    } finally {
      this.resetting.set(false);
    }
  }
}
