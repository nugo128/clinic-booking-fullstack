import { ChangeDetectionStrategy, Component, computed, effect, ElementRef, inject, signal, untracked, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { debounceTime, distinctUntilChanged, firstValueFrom, merge, startWith } from 'rxjs';
import { ApiError, errorMessage } from '../../core/api-error';
import { AppointmentDto, ClientSummaryDto, SlotDto } from '../../core/api-types';
import { ClinicApi } from '../../core/clinic-api';
import { ClinicClock } from '../../core/clinic-clock';
import { DataEvents } from '../../core/data-events';
import { MetaStore } from '../../core/meta-store';
import { ToastService } from '../../core/toast.service';
import { NOTES_MAX, STATUS_LABEL } from '../../domain/constants';
import { parseHm } from '../../domain/dates';
import { fmtDateShort, fmtMoney, fmtTime } from '../../domain/format';
import { Icon } from '../../shared/ui/icon';
import { StatusPill } from '../../shared/ui/status-pill';
import { AppointmentActions } from './appointment-actions';
import { BookingService } from './booking.service';

/** API field → form control id (stable ids used by the e2e tests). */
export const FIELD_IDS: Record<string, string> = {
  clientId: 'bk-client', firstName: 'bk-first', lastName: 'bk-last', phone: 'bk-phone', serviceId: 'bk-service',
  doctorId: 'bk-doctor', date: 'bk-date', start: 'bk-time', notes: 'bk-notes'
};
const FIELD_ORDER = ['clientId', 'firstName', 'lastName', 'phone', 'serviceId', 'doctorId', 'date', 'start', 'notes'];

@Component({
  selector: 'app-booking-dialog',
  imports: [ReactiveFormsModule, Icon, StatusPill],
  templateUrl: './booking-dialog.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class BookingDialog {
  private readonly api = inject(ClinicApi);
  private readonly booking = inject(BookingService);
  private readonly actions = inject(AppointmentActions);
  private readonly events = inject(DataEvents);
  private readonly toast = inject(ToastService);
  private readonly clock = inject(ClinicClock);
  protected readonly meta = inject(MetaStore);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  private readonly summaryEl = viewChild<ElementRef<HTMLElement>>('summary');

  protected readonly form = inject(NonNullableFormBuilder).group({
    clientMode: 'existing' as 'existing' | 'new',
    clientFilter: '',
    clientId: '',
    firstName: '', lastName: '', phone: '',
    serviceId: '', doctorId: '', date: '', start: '', notes: ''
  });

  protected readonly editing = signal<AppointmentDto | null>(null);
  protected readonly errors = signal<{ field: string; message: string }[]>([]);
  protected readonly formError = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly clientOptions = signal<ClientSummaryDto[]>([]);
  protected readonly clientTotal = signal(0);
  protected readonly slots = signal<SlotDto[]>([]);
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly notesMax = NOTES_MAX;

  private readonly value = toSignal(this.form.valueChanges.pipe(startWith(this.form.getRawValue())), { initialValue: this.form.getRawValue() });
  protected readonly mode = computed(() => this.value().clientMode ?? 'existing');
  protected readonly notesLength = computed(() => (this.value().notes ?? '').length);
  protected readonly title = computed(() => (this.editing() ? 'Edit booking' : 'New booking'));
  /** Only confirmed (or cancelled, for Restore) appointments can change doctor, date or time. */
  protected readonly locked = computed(() => {
    const e = this.editing();
    return !!e && e.status !== 'confirmed' && e.status !== 'cancelled';
  });
  protected readonly minDate = computed(() => (this.editing() ? null : this.clock.today()));
  protected readonly errorFor = computed(() => {
    const m = new Map<string, string>();
    for (const e of this.errors()) if (!m.has(e.field)) m.set(e.field, e.message);
    return m;
  });

  constructor() {
    effect(() => {
      const req = this.booking.request();
      untracked(() => (req ? this.openWith(req.appointment ?? null, req.prefill ?? {}) : this.closeDialog()));
    });
    // Client search hits the API (name, accent/case-insensitive, or 3+ phone digits).
    this.form.controls.clientFilter.valueChanges.pipe(debounceTime(150), distinctUntilChanged()).subscribe((q) => void this.searchClients(q));
    // Time options come from GET /availability whenever doctor, date or service changes.
    merge(this.form.controls.doctorId.valueChanges, this.form.controls.date.valueChanges, this.form.controls.serviceId.valueChanges)
      .pipe(debounceTime(50)).subscribe(() => void this.loadSlots());
  }

  private async openWith(a: AppointmentDto | null, prefill: NonNullable<ReturnType<BookingService['request']>>['prefill'] & object): Promise<void> {
    this.editing.set(a);
    this.errors.set([]);
    this.formError.set(null);
    this.saving.set(false);
    this.slots.set([]);
    const today = this.clock.today();
    this.form.reset({
      clientMode: prefill.newClient ? 'new' : 'existing',
      clientFilter: '',
      clientId: a ? String(a.clientId) : prefill.clientId ? String(prefill.clientId) : '',
      firstName: '', lastName: '', phone: '',
      serviceId: a?.serviceId ?? '',
      doctorId: a?.doctorId ?? prefill.doctorId ?? '',
      date: a?.date ?? prefill.date ?? today,
      start: a?.start ?? prefill.start ?? '',
      notes: a?.notes ?? ''
    }, { emitEvent: true });
    const el = this.dialog().nativeElement;
    if (!el.open) el.showModal();
    await this.searchClients('');
    if (a && !this.clientOptions().some((c) => c.id === a.clientId)) {
      this.clientOptions.update((l) => [{ id: a.clientId, firstName: a.clientName, lastName: '', phone: a.clientPhone, email: '', birthYear: null, visits: 0, lastVisit: null }, ...l]);
    }
    await this.loadSlots();
    requestAnimationFrame(() => (el.querySelector<HTMLElement>(a ? '#bk-service' : prefill.newClient ? '#bk-first' : '#bk-client-filter'))?.focus());
  }

  private closeDialog(): void {
    const el = this.dialog().nativeElement;
    if (el.open) el.close();
  }

  protected close(): void {
    const opener = this.booking.request()?.opener;
    this.booking.close();
    queueMicrotask(() => opener?.isConnected && opener.focus());
  }

  /** Native Escape: close through our state so focus returns to the opener. */
  protected onCancel(e: Event): void { e.preventDefault(); this.close(); }

  /** Backdrop click closes only when nothing was changed. */
  protected onBackdrop(e: MouseEvent): void {
    if (e.target === this.dialog().nativeElement && !this.form.dirty) this.close();
  }

  private async searchClients(q: string): Promise<void> {
    try {
      const page = await firstValueFrom(this.api.clients(q, 1, 50));
      this.clientOptions.set(page.items);
      this.clientTotal.set(page.total);
    } catch { /* the list just stays as it was */ }
  }

  private async loadSlots(): Promise<void> {
    const { doctorId, date, serviceId } = this.form.getRawValue();
    if (!doctorId || !date || !serviceId) { this.slots.set([]); return; }
    try {
      const av = await firstValueFrom(this.api.availability(doctorId, date, serviceId, this.editing()?.id ?? null));
      this.slots.set(av.slots);
    } catch {
      this.slots.set([]);
    }
  }

  protected slotLabel(s: SlotDto): string {
    return fmtTime(parseHm(s.start)!) + (s.busy ? ' — busy' : s.past ? ' — past' : '');
  }
  /** Keep the current time selectable even when it isn't on the list (e.g. an old booking outside new hours). */
  protected readonly startMissing = computed(() => {
    const st = this.value().start;
    return !!st && !this.slots().some((s) => s.start === st);
  });
  protected fmtStart(v: string): string { const m = parseHm(v); return m === null ? v : fmtTime(m); }
  protected serviceLabel(id: string): string {
    const s = this.meta.service(id);
    return s ? `${s.name} · ${s.durationMin} min · ${fmtMoney(s.priceCents)}` : id;
  }

  protected async save(): Promise<void> {
    if (this.saving()) return;
    this.saving.set(true);
    this.errors.set([]);
    this.formError.set(null);
    const v = this.form.getRawValue();
    const e = this.editing();
    try {
      let result: AppointmentDto;
      if (e) {
        result = await firstValueFrom(this.api.updateAppointment(e.id, { serviceId: v.serviceId, doctorId: v.doctorId, date: v.date, start: v.start, notes: v.notes, version: e.version }));
        this.toast.show('Appointment updated');
      } else {
        result = await firstValueFrom(this.api.createAppointment({
          clientId: v.clientMode === 'existing' && v.clientId ? Number(v.clientId) : null,
          newClient: v.clientMode === 'new' ? { firstName: v.firstName, lastName: v.lastName, phone: v.phone } : null,
          serviceId: v.serviceId, doctorId: v.doctorId, date: v.date, start: v.start, notes: v.notes
        }));
        this.toast.show(`Booked ${result.clientName} · ${fmtDateShort(result.date)}, ${fmtTime(parseHm(result.start)!)}`);
      }
      this.events.changed();
      this.close();
    } catch (err) {
      this.showError(err);
    } finally {
      this.saving.set(false);
    }
  }

  private showError(err: unknown): void {
    if (ApiError.is(err) && err.status === 400 && err.problem.errors) {
      const list = err.fieldErrors().sort((a, b) => FIELD_ORDER.indexOf(a.field) - FIELD_ORDER.indexOf(b.field));
      this.errors.set(list);
      requestAnimationFrame(() => {
        const first = list.find((x) => FIELD_IDS[x.field]);
        const target = first ? document.getElementById(FIELD_IDS[first.field]) : this.summaryEl()?.nativeElement;
        target?.focus();
      });
    } else {
      this.formError.set(errorMessage(err));
      if (ApiError.is(err) && err.status === 409) this.events.changed();
      requestAnimationFrame(() => this.summaryEl()?.nativeElement.focus());
    }
  }

  protected focusField(field: string, ev: Event): void {
    ev.preventDefault();
    document.getElementById(FIELD_IDS[field] ?? '')?.focus();
  }

  protected async setStatus(to: 'cancelled' | 'confirmed'): Promise<void> {
    const e = this.editing();
    if (!e) return;
    const updated = await this.actions.changeStatus(e, to);
    if (updated) this.close();
  }

  protected fieldId(f: string): string { return FIELD_IDS[f] ?? f; }
}
