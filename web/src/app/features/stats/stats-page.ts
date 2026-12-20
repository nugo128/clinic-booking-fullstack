import { ChangeDetectionStrategy, Component, computed, DestroyRef, effect, ElementRef, inject, signal, untracked, viewChild } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/api-error';
import { WeekStatsDto } from '../../core/api-types';
import { ClinicApi } from '../../core/clinic-api';
import { ClinicClock } from '../../core/clinic-clock';
import { DataEvents } from '../../core/data-events';
import { fmtDateShort, fmtHour, fmtMD, fmtMDY, fmtMoney, fmtPct, fmtWeekdayShort } from '../../domain/format';
import { weekRange } from '../../domain/stats';
import { Icon } from '../../shared/ui/icon';
import { columnChart, revenueChart } from './charts';

@Component({
  selector: 'app-stats-page',
  imports: [Icon],
  templateUrl: './stats-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StatsPage {
  private readonly api = inject(ClinicApi);
  private readonly clock = inject(ClinicClock);
  private readonly events = inject(DataEvents);
  protected readonly week = signal<'this' | 'last'>('this');
  protected readonly stats = signal<WeekStatsDto | null>(null);
  protected readonly error = signal<string | null>(null);
  private readonly chartsEl = viewChild<ElementRef<HTMLElement>>('charts');
  /** Width of a half-width chart card's plot area and of the full-width one (measured, so SVG text stays 13px). */
  protected readonly halfW = signal(520);
  protected readonly fullW = signal(1000);

  protected readonly range = computed(() => weekRange(this.clock.today(), this.week()));
  protected readonly rangeText = computed(() => {
    const { from, to } = this.range();
    return (from.slice(0, 4) === to.slice(0, 4) ? fmtMD(from) : fmtMDY(from)) + ' – ' + fmtMDY(to);
  });
  protected readonly money = fmtMoney;
  protected readonly hour = fmtHour;
  protected readonly dateShort = fmtDateShort;

  protected readonly noShow = computed(() => {
    const s = this.stats();
    if (!s || s.noShowRate === null) return { value: '—', sub: 'nothing to count yet' };
    return { value: fmtPct(s.noShowRate), sub: `${s.noShows} of ${s.doneCount + s.noShows} past visits` };
  });
  protected readonly cancelSub = computed(() => {
    const s = this.stats();
    const all = s ? s.bookings + s.cancellations : 0;
    return s && all ? `${fmtPct(s.cancellations / all)} of all booked visits` : 'nothing booked yet';
  });
  protected readonly donePct = computed(() => {
    const s = this.stats();
    return s && s.revenueProjectedCents ? Math.round((s.revenueDoneCents / s.revenueProjectedCents) * 100) : 0;
  });
  protected readonly busiest = computed(() => {
    const s = this.stats();
    if (!s) return null;
    const b = s.hours.reduce((m, x) => (x.count > m.count ? x : m), { hour: 0, count: 0 });
    return b.count ? b : null;
  });
  protected readonly daysChart = computed(() => {
    const s = this.stats();
    return s ? columnChart(this.halfW(), s.days.map((d) => ({ label: fmtWeekdayShort(d.date), value: d.count, title: `${fmtDateShort(d.date)}: ${d.count}` })), null) : null;
  });
  protected readonly hoursChart = computed(() => {
    const s = this.stats();
    if (!s) return null;
    const max = Math.max(0, ...s.hours.map((x) => x.count));
    const w = this.halfW();
    return columnChart(w, s.hours.map((x) => ({ label: w >= 440 ? fmtHour(x.hour) : String(x.hour % 12 || 12), value: x.count, title: `${fmtHour(x.hour)}: ${x.count}` })), max > 0 ? max : null);
  });
  protected readonly revChart = computed(() => {
    const s = this.stats();
    return s ? revenueChart(this.fullW(), s.services.map((x) => ({ name: x.name, done: x.doneCents, projected: x.projectedCents, doneLabel: fmtMoney(x.doneCents), projLabel: fmtMoney(x.projectedCents) }))) : null;
  });
  protected readonly daysLabel = computed(() => 'Bookings per day: ' + (this.stats()?.days.map((d) => `${fmtWeekdayShort(d.date)} ${d.count}`).join(', ') ?? ''));
  protected readonly hoursLabel = computed(() => {
    const s = this.stats();
    if (!s) return '';
    const b = this.busiest();
    return 'Bookings by start hour: ' + s.hours.map((x) => `${fmtHour(x.hour)} ${x.count}`).join(', ') + (b ? `. Busiest ${fmtHour(b.hour)}` : '');
  });
  protected readonly revLabel = computed(() => 'Revenue by service: ' + (this.stats()?.services.map((x) => `${x.name} done ${fmtMoney(x.doneCents)}, projected ${fmtMoney(x.projectedCents)}`).join('; ') || 'none'));

  constructor() {
    effect(() => {
      const from = this.range().from;
      this.events.version();
      untracked(() => void this.load(from));
    });
    const ro = new ResizeObserver(() => this.measure());
    effect(() => { const el = this.chartsEl()?.nativeElement; if (el) { ro.observe(el); this.measure(); } });
    inject(DestroyRef).onDestroy(() => ro.disconnect());
  }

  private measure(): void {
    const el = this.chartsEl()?.nativeElement;
    if (!el) return;
    const half = el.querySelector<HTMLElement>('[data-chart="bookings"]');
    const full = el.querySelector<HTMLElement>('[data-chart="revenue"]');
    if (half) this.halfW.set(Math.max(260, Math.floor(half.clientWidth)));
    if (full) this.fullW.set(Math.max(260, Math.floor(full.clientWidth)));
  }

  private async load(from: string): Promise<void> {
    try {
      this.stats.set(await firstValueFrom(this.api.weekStats(from)));
      this.error.set(null);
    } catch (e) {
      this.error.set(errorMessage(e));
    }
  }
}
