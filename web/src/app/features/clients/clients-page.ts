import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiError, errorMessage } from '../../core/api-error';
import { AppointmentDto, ClientDetailDto, ClientSummaryDto } from '../../core/api-types';
import { Breakpoints } from '../../core/breakpoints';
import { ClinicApi } from '../../core/clinic-api';
import { ClinicClock } from '../../core/clinic-clock';
import { DataEvents } from '../../core/data-events';
import { MetaStore } from '../../core/meta-store';
import { Session } from '../../core/session';
import { STATUS_LABEL } from '../../domain/constants';
import { parseHm } from '../../domain/dates';
import { fmtDateShort, fmtMD, fmtMDY, fmtMoney, fmtRange, fmtTime, plural } from '../../domain/format';
import { Icon } from '../../shared/ui/icon';
import { StatusPill } from '../../shared/ui/status-pill';
import { BookingService } from '../booking/booking.service';

const PAGE = 50;

@Component({
  selector: 'app-clients-page',
  imports: [RouterLink, Icon, StatusPill, NgTemplateOutlet],
  templateUrl: './clients-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ClientsPage {
  /** Route param (clients/:id). */
  readonly id = input<string | undefined>(undefined);
  private readonly api = inject(ClinicApi);
  private readonly events = inject(DataEvents);
  private readonly booking = inject(BookingService);
  private readonly clock = inject(ClinicClock);
  protected readonly meta = inject(MetaStore);
  protected readonly bp = inject(Breakpoints);
  protected readonly session = inject(Session);

  protected readonly query = signal('');
  protected readonly rows = signal<ClientSummaryDto[]>([]);
  protected readonly total = signal(0);
  protected readonly limit = signal(PAGE);
  protected readonly listLoaded = signal(false);
  protected readonly detail = signal<ClientDetailDto | null>(null);
  protected readonly detailState = signal<'idle' | 'loading' | 'missing' | 'error' | 'ready'>('idle');
  protected readonly detailError = signal<string | null>(null);

  protected readonly clientId = computed(() => { const n = Number(this.id()); return Number.isInteger(n) && n > 0 ? n : this.id() ? -1 : null; });
  protected readonly canBook = computed(() => this.session.role() !== 'Doctor');
  protected readonly searching = computed(() => this.query().trim() !== '');
  protected readonly countText = computed(() => this.searching() ? plural(this.total(), 'match', 'matches') : plural(this.total(), 'client'));
  protected readonly age = computed(() => {
    const y = this.detail()?.client.birthYear;
    return y ? Number(this.clock.today().slice(0, 4)) - y : null;
  });
  protected readonly label = STATUS_LABEL;
  private listSeq = 0;
  private detailSeq = 0;

  constructor() {
    effect(() => {
      const q = this.query(), lim = this.limit();
      this.events.version();
      untracked(() => void this.loadList(q, lim));
    });
    effect(() => {
      const id = this.clientId();
      this.events.version();
      untracked(() => void this.loadDetail(id));
    });
  }

  private async loadList(q: string, limit: number): Promise<void> {
    const seq = ++this.listSeq;
    try {
      const page = await firstValueFrom(this.api.clients(q, 1, limit));
      if (seq !== this.listSeq) return;
      this.rows.set(page.items);
      this.total.set(page.total);
    } finally {
      if (seq === this.listSeq) this.listLoaded.set(true);
    }
  }

  private async loadDetail(id: number | null): Promise<void> {
    const seq = ++this.detailSeq;
    if (id === null) { this.detail.set(null); this.detailState.set('idle'); return; }
    if (id < 0) { this.detail.set(null); this.detailState.set('missing'); return; }
    if (this.detail()?.client.id !== id) this.detailState.set('loading');
    try {
      const d = await firstValueFrom(this.api.client(id));
      if (seq !== this.detailSeq) return;
      this.detail.set(d);
      this.detailState.set('ready');
    } catch (e) {
      if (seq !== this.detailSeq) return;
      this.detail.set(null);
      if (ApiError.is(e) && e.status === 404) this.detailState.set('missing');
      else { this.detailError.set(errorMessage(e)); this.detailState.set('error'); }
    }
  }

  protected onSearch(v: string): void { this.limit.set(PAGE); this.query.set(v); }
  protected clear(input: HTMLInputElement): void { this.onSearch(''); input.value = ''; input.focus(); }
  protected more(): void { this.limit.update((l) => l + PAGE); }

  protected bookFor(c: ClientSummaryDto): void {
    this.booking.open({ prefill: { clientId: c.id, date: this.clock.today() } });
  }
  protected bookNewClient(): void { this.booking.open({ prefill: { newClient: true, date: this.clock.today() } }); }
  protected openAppt(a: AppointmentDto, ev: Event): void {
    if (this.canBook()) this.booking.open({ appointment: a, opener: ev.currentTarget as HTMLElement });
  }

  protected lastText(c: ClientSummaryDto): string {
    if (!c.lastVisit) return 'No visits yet';
    return 'Last ' + (c.lastVisit.slice(0, 4) === this.clock.today().slice(0, 4) ? fmtMD(c.lastVisit) : fmtMDY(c.lastVisit));
  }
  protected visits(n: number): string { return plural(n, 'visit'); }
  protected md(d: string): string { return fmtMD(d); }
  protected mdy(d: string): string { return fmtMDY(d); }
  protected dateShort(d: string): string { return fmtDateShort(d); }
  protected time(t: string): string { return fmtTime(parseHm(t)!); }
  protected range(a: AppointmentDto): string { return fmtRange(parseHm(a.start)!, parseHm(a.end)!); }
  protected money(c: number): string { return fmtMoney(c); }
  protected svc(a: AppointmentDto): string { return this.meta.service(a.serviceId)?.name ?? ''; }
  protected doc(a: AppointmentDto): string { return this.meta.doctor(a.doctorId)?.shortName ?? ''; }
}
