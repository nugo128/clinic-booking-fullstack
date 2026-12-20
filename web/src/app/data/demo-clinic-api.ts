import { DestroyRef, inject, Injectable } from '@angular/core';
import { defer, mergeMap, Observable, of, throwError, timer } from 'rxjs';
import { ApiError } from '../core/api-error';
import {
  AppointmentDto, AuditEntryDto, AuditQuery, AvailabilityDto, ChangeStatusRequest, ClientDetailDto, ClientSummaryDto,
  CreateAppointmentRequest, LoginRequest, LoginResponse, MetaDto, Paged, ReminderCountsDto, ReminderDto, ReminderFilter,
  UpdateAppointmentRequest, UserDto, WeekStatsDto
} from '../core/api-types';
import { ClinicApi } from '../core/clinic-api';
import { Session } from '../core/session';
import { demoClock, isClockPinned } from './demo-clock';
import { FakeBackend } from './fake-backend';
import { browserStore } from './fake-db';

/** Reminder job period, as in the API's ReminderDispatcher (Reminders:PollSeconds). */
export const DEMO_JOB_MS = 30_000;

/**
 * ClinicApi for the GitHub Pages demo: every call is answered by FakeBackend in the browser after a short,
 * realistic latency. No network requests are made.
 */
@Injectable()
export class DemoClinicApi extends ClinicApi {
  readonly mode = 'demo' as const;
  private readonly session = inject(Session);
  /** 4 % of simulated SMS sends fail like a real carrier would, except when the clock is pinned (?now=), so e2e runs are repeatable. */
  readonly backend = new FakeBackend({ now: demoClock(), store: browserStore, failureRate: isClockPinned() ? 0 : 0.04 });

  constructor() {
    super();
    const id = setInterval(() => this.backend.tick(), DEMO_JOB_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(id));
  }

  /** Runs `fn` like a request: async, 150–300 ms, errors as ApiError; a 401 (outside sign-in) ends the session. */
  private call<T>(fn: (token: string | null) => T, ms = 150 + Math.floor(Math.random() * 150), isLogin = false): Observable<T> {
    return timer(ms).pipe(mergeMap(() => defer(() => {
      try {
        return of(fn(this.session.token()));
      } catch (e) {
        if (ApiError.is(e) && e.status === 401 && !isLogin) this.session.expire();
        return throwError(() => e);
      }
    })));
  }

  login(req: LoginRequest): Observable<LoginResponse> { return this.call(() => this.backend.login(req), 350, true); }
  me(): Observable<UserDto> { return this.call((t) => this.backend.me(t)); }
  meta(): Observable<MetaDto> { return this.call((t) => this.backend.meta(t), 60); }
  appointments(date: string, doctorId?: string | null): Observable<AppointmentDto[]> { return this.call((t) => this.backend.listAppointments(t, date, doctorId)); }
  appointment(id: number): Observable<AppointmentDto> { return this.call((t) => this.backend.getAppointment(t, id)); }
  createAppointment(req: CreateAppointmentRequest): Observable<AppointmentDto> { return this.call((t) => this.backend.createAppointment(t, req)); }
  updateAppointment(id: number, req: UpdateAppointmentRequest): Observable<AppointmentDto> { return this.call((t) => this.backend.updateAppointment(t, id, req)); }
  changeStatus(id: number, req: ChangeStatusRequest): Observable<AppointmentDto> { return this.call((t) => this.backend.changeStatus(t, id, req)); }
  availability(doctorId: string, date: string, serviceId: string, excludeId?: number | null): Observable<AvailabilityDto> {
    return this.call((t) => this.backend.availability(t, doctorId, date, serviceId, excludeId), 80);
  }
  clients(q: string, page: number, pageSize: number): Observable<Paged<ClientSummaryDto>> { return this.call((t) => this.backend.listClients(t, q, page, pageSize), 100); }
  client(id: number): Observable<ClientDetailDto> { return this.call((t) => this.backend.getClient(t, id)); }
  reminders(status: ReminderFilter, page: number, pageSize: number): Observable<Paged<ReminderDto>> { return this.call((t) => this.backend.listReminders(t, status, page, pageSize)); }
  reminderCounts(): Observable<ReminderCountsDto> { return this.call((t) => this.backend.reminderCounts(t)); }
  /** The fake SMS provider takes a moment, like the real one (FakeSmsSender: 300–700 ms). */
  sendReminder(id: number): Observable<ReminderDto> { return this.call((t) => this.backend.sendReminder(t, id), 700); }
  weekStats(start: string): Observable<WeekStatsDto> { return this.call((t) => this.backend.weekStats(t, start)); }
  audit(query: AuditQuery): Observable<Paged<AuditEntryDto>> { return this.call((t) => this.backend.listAudit(t, query)); }
  resetDemo(): Observable<void> { return this.call((t) => this.backend.resetDemo(t)); }
}
