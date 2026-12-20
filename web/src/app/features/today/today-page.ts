import { ChangeDetectionStrategy, Component, computed, DestroyRef, effect, ElementRef, inject, signal, untracked, viewChild } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { errorMessage } from '../../core/api-error';
import { AppointmentDto, DoctorDto, Status } from '../../core/api-types';
import { Breakpoints } from '../../core/breakpoints';
import { ClinicApi } from '../../core/clinic-api';
import { ClinicClock } from '../../core/clinic-clock';
import { DataEvents } from '../../core/data-events';
import { MetaStore } from '../../core/meta-store';
import { Session } from '../../core/session';
import { hoursFor, SLOT, STATUS_LABEL } from '../../domain/constants';
import { addDays, isDateStr, parseHm } from '../../domain/dates';
import { fmtDateLong, fmtHour, fmtMD, fmtRange, fmtTime, fmtTimeShort, fmtWeekday, plural, timeParts } from '../../domain/format';
import { layoutLanes } from '../../domain/lanes';
import { Icon } from '../../shared/ui/icon';
import { Monogram } from '../../shared/ui/monogram';
import { STATUS_ICON } from '../../shared/ui/status-pill';
import { AppointmentActions } from '../booking/appointment-actions';
import { BookingService } from '../booking/booking.service';
import { StatusMenu } from './status-menu';

export const SLOT_PX = 28;
const GRID_PAD_TOP = 10;

interface Block {
  a: AppointmentDto; start: number; end: number; top: number; height: number; left: string; width: string;
  size: 'd15' | 'd30' | 'd45' | 'dL'; upNext: boolean;
}

@Component({
  selector: 'app-today-page',
  imports: [Icon, Monogram, StatusMenu, NgTemplateOutlet],
  templateUrl: './today-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown)': 'onShortcut($event)', '(document:click)': 'onDocClick($event)' }
})
export class TodayPage {
  private readonly api = inject(ClinicApi);
  private readonly events = inject(DataEvents);
  private readonly actions = inject(AppointmentActions);
  private readonly booking = inject(BookingService);
  private readonly router = inject(Router);
  protected readonly meta = inject(MetaStore);
  protected readonly clock = inject(ClinicClock);
  protected readonly bp = inject(Breakpoints);
  protected readonly session = inject(Session);

  protected readonly date = signal(this.clock.today());
  protected readonly doctorFilter = signal<string>('all');
  protected readonly appointments = signal<AppointmentDto[]>([]);
  protected readonly loaded = signal(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly menu = signal<{ appt: AppointmentDto; top: number; left: number; anchor: HTMLElement } | null>(null);
  private readonly scroller = viewChild<ElementRef<HTMLElement>>('gridScroll');
  private scrolledFor: string | null = null;
  private seq = 0;

  protected readonly isDoctor = computed(() => this.session.role() === 'Doctor');
  protected readonly canBook = computed(() => !this.isDoctor());
  protected readonly isToday = computed(() => this.date() === this.clock.today());
  protected readonly hours = computed(() => hoursFor(this.date()));
  protected readonly slots = computed(() => (this.hours().close - this.hours().open) / SLOT);
  protected readonly label = STATUS_LABEL;
  protected readonly statusIcon = STATUS_ICON;
  protected readonly fmtDateLong = fmtDateLong;

  /** Doctors shown as columns: a doctor sees only their own column. */
  protected readonly doctors = computed<DoctorDto[]>(() => {
    const all = this.meta.doctors();
    const mine = this.session.user()?.doctorId;
    if (this.isDoctor()) return all.filter((d) => d.id === mine);
    const f = this.doctorFilter();
    return f === 'all' ? all : all.filter((d) => d.id === f);
  });

  protected readonly live = computed(() => {
    const ids = new Set(this.doctors().map((d) => d.id));
    return this.appointments().filter((a) => a.status !== 'cancelled' && ids.has(a.doctorId));
  });
  protected readonly cancelled = computed(() => {
    const ids = new Set(this.doctors().map((d) => d.id));
    return this.appointments().filter((a) => a.status === 'cancelled' && ids.has(a.doctorId));
  });
  protected readonly summary = computed(() => {
    const all = this.appointments();
    const n = (s: Status) => all.filter((a) => a.status === s).length;
    return [
      { key: 'booked', label: 'booked', icon: 'calendar' as const, n: all.filter((a) => a.status !== 'cancelled').length },
      { key: 'checked_in', label: 'checked in', icon: 'arrive' as const, n: n('checked_in') },
      { key: 'done', label: 'done', icon: 'checkCircle' as const, n: n('done') },
      { key: 'no_show', label: 'no-show', icon: 'xCircle' as const, n: n('no_show') },
      { key: 'cancelled', label: 'cancelled', icon: 'slash' as const, n: n('cancelled') }
    ];
  });
  protected readonly perDoctor = computed(() => {
    const m = new Map<string, number>();
    for (const a of this.appointments()) if (a.status !== 'cancelled') m.set(a.doctorId, (m.get(a.doctorId) ?? 0) + 1);
    return m;
  });

  protected readonly timeLabels = computed(() => {
    const { open } = this.hours();
    const out: { top: number; text: string; half: boolean }[] = [];
    for (let i = 0; i < this.slots(); i += 2) {
      const m = open + i * SLOT;
      out.push({ top: i * SLOT_PX, text: m % 60 ? fmtTimeShort(m) : fmtHour(m / 60), half: m % 60 !== 0 });
    }
    return out;
  });

  protected readonly slotRows = computed(() => {
    const { open } = this.hours();
    const limit = this.date() < this.clock.today() ? Infinity : this.isToday() ? this.clock.nowMin() : -1;
    return Array.from({ length: this.slots() }, (_, i) => {
      const m = open + i * SLOT;
      return { m, cls: 'slot' + (m % 60 === 0 ? ' hour' : m % 30 === 0 ? ' half' : '') + (m < limit || !this.canBook() ? ' past' : ''), label: fmtTime(m), past: m < limit };
    });
  });

  protected readonly columns = computed(() => {
    const { open } = this.hours();
    const now = this.clock.nowMin();
    return this.doctors().map((d) => {
      const mine = this.live().filter((a) => a.doctorId === d.id).map((a) => ({ a, id: a.id, start: parseHm(a.start)!, duration: a.durationMin }));
      const lanes = layoutLanes(mine);
      const upNext = this.isToday() ? mine.find((x) => x.a.status === 'confirmed' && x.start >= now - 15)?.id : undefined;
      const blocks: Block[] = mine.map((x) => {
        const L = lanes.get(x.id) ?? { lane: 0, lanes: 1 };
        const w = 100 / L.lanes;
        return {
          a: x.a, start: x.start, end: x.start + x.duration,
          top: ((x.start - open) / SLOT) * SLOT_PX + 1, height: (x.duration / SLOT) * SLOT_PX - 2,
          left: `calc(${w * L.lane}% + 2px)`, width: `calc(${w}% - 4px)`,
          size: x.duration <= 15 ? 'd15' : x.duration <= 30 ? 'd30' : x.duration <= 45 ? 'd45' : 'dL',
          upNext: x.id === upNext
        };
      });
      return { doctor: d, blocks, count: mine.length };
    });
  });

  protected readonly nowLine = computed(() => {
    const { open, close } = this.hours();
    const n = this.clock.nowMin();
    if (!this.isToday() || n < open || n > close) return null;
    return { y: GRID_PAD_TOP + ((n - open) / SLOT) * SLOT_PX, short: fmtTimeShort(n), full: fmtTime(n) };
  });

  /** Phone agenda: finished visits fold into "Earlier today", a Now divider splits past and upcoming. */
  protected readonly agenda = computed(() => {
    const now = this.clock.nowMin();
    const list = this.live();
    const end = (a: AppointmentDto) => parseHm(a.end)!;
    const earlier = this.isToday() ? list.filter((a) => end(a) <= now && (a.status === 'done' || a.status === 'no_show')) : [];
    const ids = new Set(earlier.map((a) => a.id));
    const rest = list.filter((a) => !ids.has(a.id));
    const dividerAt = this.isToday() ? rest.findIndex((a) => parseHm(a.start)! > now) : -1;
    const upNext = new Set<number>();
    if (this.isToday()) for (const d of this.doctors()) {
      const u = list.find((a) => a.doctorId === d.id && a.status === 'confirmed' && parseHm(a.start)! >= now - 15);
      if (u) upNext.add(u.id);
    }
    const nDone = earlier.filter((a) => a.status === 'done').length;
    const parts = [nDone ? `${nDone} done` : '', earlier.length - nDone ? plural(earlier.length - nDone, 'no-show') : ''].filter(Boolean);
    return { earlier, rest, dividerAt: dividerAt < 0 ? rest.length : dividerAt, upNext, earlierLabel: parts.join(' · ') };
  });

  constructor() {
    // Load whenever the day changes or any write happens anywhere in the app.
    effect(() => {
      const d = this.date();
      this.events.version();
      untracked(() => void this.load(d));
    });
    // The server can't push; re-read the day every 60 s so other desks' changes show up.
    const id = setInterval(() => void this.load(this.date(), true), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(id));
    // Scroll the grid once per day so "now" sits a third from the top (DESIGN §5).
    effect(() => {
      const el = this.scroller()?.nativeElement;
      if (!el || !this.loaded() || this.scrolledFor === this.date()) return;
      this.scrolledFor = this.date();
      untracked(() => this.initialScroll(el));
    });
  }

  private async load(date: string, quiet = false): Promise<void> {
    const mySeq = ++this.seq;
    try {
      const list = await firstValueFrom(this.api.appointments(date));
      if (mySeq !== this.seq) return;
      this.appointments.set(list);
      this.loadError.set(null);
    } catch (e) {
      if (mySeq !== this.seq) return;
      if (!quiet) this.loadError.set(errorMessage(e));
    } finally {
      if (mySeq === this.seq) this.loaded.set(true);
    }
  }

  private initialScroll(el: HTMLElement): void {
    const { open, close } = this.hours();
    const head = el.querySelector<HTMLElement>('.grid-head');
    const visH = el.clientHeight - (head?.offsetHeight ?? 0);
    const yOf = (m: number) => ((m - open) / SLOT) * SLOT_PX;
    const now = this.clock.nowMin();
    let y = 0;
    if (this.isToday()) {
      const live = this.live();
      if (now >= close) y = live.length ? yOf(parseHm(live[live.length - 1].start)!) - 4 * SLOT_PX : 0;
      else if (now >= open) y = yOf(now) - visH / 3;
    }
    // Snap to a full hour so the top row starts on an hour label.
    el.scrollTop = Math.max(0, Math.floor(y / (4 * SLOT_PX)) * 4) * SLOT_PX;
  }

  protected retry(): void { this.loadError.set(null); void this.load(this.date()); }

  /* ------------ day navigation */
  protected shift(days: number): void { this.setDate(addDays(this.date(), days)); }
  protected goToday(): void { this.setDate(this.clock.today()); }
  protected setDate(d: string): void {
    if (!isDateStr(d) || d === this.date()) return;
    this.loaded.set(false);
    this.appointments.set([]);
    this.menu.set(null);
    this.date.set(d);
  }

  /* ------------ actions */
  protected newBooking(prefill: { doctorId?: string; start?: string } = {}): void {
    if (!this.canBook()) return;
    const date = this.date() < this.clock.today() ? this.clock.today() : this.date();
    this.booking.open({ prefill: { date, ...prefill } });
  }
  protected slotClick(doctorId: string, m: number, past: boolean): void {
    if (past || !this.canBook()) return;
    this.newBooking({ doctorId, start: `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}` });
  }
  /** Front desk edits the booking; a doctor (read-only) opens the patient's history instead. */
  protected open(a: AppointmentDto, ev?: Event): void {
    if (!this.canBook()) { void this.router.navigate(['/clients', a.clientId]); return; }
    this.booking.open({ appointment: a, opener: (ev?.currentTarget as HTMLElement) ?? null });
  }
  protected async main(a: AppointmentDto): Promise<void> {
    if (a.mainAction) await this.actions.changeStatus(a, a.mainAction.to);
  }
  protected async restore(a: AppointmentDto): Promise<void> { await this.actions.changeStatus(a, 'confirmed'); }

  protected toggleMenu(a: AppointmentDto, ev: MouseEvent): void {
    ev.stopPropagation();
    const anchor = ev.currentTarget as HTMLElement;
    if (this.menu()?.appt.id === a.id) { this.closeMenu(); return; }
    const r = anchor.getBoundingClientRect();
    const w = 236;
    const h = 52 + a.allowedTransitions.length * 42;
    const left = Math.max(8, Math.min(r.left, innerWidth - w - 8));
    const top = r.bottom + 4 + h > innerHeight ? Math.max(8, r.top - h - 4) : r.bottom + 4;
    this.menu.set({ appt: a, top, left, anchor });
  }
  protected closeMenu(returnFocus = true): void {
    const m = this.menu();
    this.menu.set(null);
    if (returnFocus) m?.anchor.focus();
  }
  protected async pick(to: Status): Promise<void> {
    const m = this.menu();
    if (!m) return;
    this.closeMenu();
    await this.actions.changeStatus(m.appt, to);
  }

  protected onDocClick(e: MouseEvent): void {
    if (this.menu() && !(e.target as HTMLElement).closest('.menu')) this.closeMenu(false);
  }

  /** n = new booking, t = today, [ ] = previous/next day; ignored while typing or with a dialog open. */
  protected onShortcut(e: KeyboardEvent): void {
    const t = e.target as HTMLElement;
    if (e.ctrlKey || e.metaKey || e.altKey || t.closest('input,textarea,select,[contenteditable],dialog[open]') || document.querySelector('dialog[open]')) return;
    if (e.key === 'n' && this.canBook()) { e.preventDefault(); this.newBooking(); }
    else if (e.key === 't') { e.preventDefault(); this.goToday(); }
    else if (e.key === '[') { e.preventDefault(); this.shift(-1); }
    else if (e.key === ']') { e.preventDefault(); this.shift(1); }
  }

  /* ------------ text helpers for the template */
  protected statusText(a: AppointmentDto): string { return STATUS_LABEL[a.status]; }
  protected iconOf(a: AppointmentDto) { return STATUS_ICON[a.status]; }
  protected range(a: AppointmentDto): string { return fmtRange(parseHm(a.start)!, parseHm(a.end)!); }
  protected time(hmStr: string): string { return fmtTime(parseHm(hmStr)!); }
  protected short(hmStr: string): string { return fmtTimeShort(parseHm(hmStr)!); }
  protected parts(hmStr: string) { return timeParts(parseHm(hmStr)!); }
  protected service(a: AppointmentDto): string { return this.meta.service(a.serviceId)?.name ?? ''; }
  protected doctorShort(a: AppointmentDto): string { return this.meta.doctor(a.doctorId)?.shortName ?? ''; }
  protected accessibleName(a: AppointmentDto): string {
    const p = [this.range(a), a.clientName, this.service(a), this.doctorShort(a), STATUS_LABEL[a.status]];
    if (a.status === 'checked_in' && a.arrivedAt) p.push('arrived ' + this.time(a.arrivedAt));
    if (a.notes) p.push('note: ' + a.notes);
    return p.join(', ');
  }
  protected emptyTitle(): string { return `No appointments on ${fmtWeekday(this.date())}, ${fmtMD(this.date())}`; }
}
