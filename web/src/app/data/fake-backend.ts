// The demo-mode "server": same endpoints, rules, roles, DTOs and ProblemDetails as the ASP.NET Core API,
// running in the browser over the localStorage DB. Pure TypeScript (no Angular), so it is unit-tested directly.
import { ApiError } from '../core/api-error';
import {
  AppointmentDto, AuditEntryDto, AuditQuery, AvailabilityDto, ChangeStatusRequest, ClientDetailDto, ClientSummaryDto,
  CreateAppointmentRequest, LoginRequest, LoginResponse, MetaDto, Paged, ProblemDetails, ReminderCountsDto, ReminderDto,
  ReminderFilter, Role, UpdateAppointmentRequest, UserDto, WeekStatsDto
} from '../core/api-types';
import { clientMatches, clientName, compareClients, digitsOnly, formatPhone, normPhone } from '../domain/clients';
import { DOC, DOCTORS, hoursFor, SERVICES, SLOT, Status, STATUS_LABEL, STATUSES, SVC } from '../domain/constants';
import { addDays, dtStr, hm, isDateStr, parseHm } from '../domain/dates';
import { fmtDateShort, fmtTime } from '../domain/format';
import { reminderScheduledAt, reminderText, retryDelayMinutes } from '../domain/reminders';
import {
  allowedTransitions, BookingDraft, canTransition, DOCTOR_TARGETS, findConflict, hasStarted, mainActionFor, RuleCtx, validateBooking
} from '../domain/rules';
import { computeStats } from '../domain/stats';
import { Db, DB_KEY, DbAppointment, DbAudit, DbReminder, DEMO_PASSWORD, DEMO_USERS, DemoUser, KeyValueStore, loadDb, seedDb } from './fake-db';

export interface FakeBackendOptions {
  /** Clinic-local wall clock. */
  now: () => Date;
  store: KeyValueStore;
  /** Random source for the fake SMS provider's transient failures. */
  random?: () => number;
  /** Share of sends that fail with "Carrier rejected message" (0.04 in the demo, 0 in tests). */
  failureRate?: number;
}

const TOKEN_PREFIX = 'demo.';
const TOKEN_MINUTES = 60;
const CONCURRENCY = "This appointment was changed by someone else. Reload and try again.";

export class FakeBackend {
  private db!: Db;
  private readonly random: () => number;
  private readonly failureRate: number;
  private failedLogins: number[] = [];
  private traceSeq = 0;

  constructor(private readonly opts: FakeBackendOptions) {
    this.random = opts.random ?? Math.random;
    this.failureRate = opts.failureRate ?? 0.04;
    this.ensureDb();
  }

  /* ------------------------------------------------------------ clock & storage */

  private clock(): { today: string; nowMin: number; stamp: string; iso: string } {
    const d = this.opts.now();
    const today = d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
    const nowMin = d.getHours() * 60 + d.getMinutes();
    return { today, nowMin, stamp: dtStr(today, nowMin), iso: d.toISOString() };
  }

  /** Reseed when the stored data belongs to another day (the sample clinic is always built around today). */
  private ensureDb(): void {
    const c = this.clock();
    if (this.db?.anchorDate === c.today) return;
    this.db = loadDb(this.opts.store, c.today) ?? seedDb(c.today, c.nowMin, c.iso);
    this.save();
  }

  private save(): void {
    this.opts.store.set(DB_KEY, JSON.stringify(this.db));
  }

  /* ------------------------------------------------------------ errors */

  private problem(status: number, title: string, detail?: string, extra: Partial<ProblemDetails> = {}): ApiError {
    this.traceSeq += 1;
    return new ApiError(status, { type: extra.type ?? `https://httpstatuses.io/${status}`, title, status, detail, traceId: `demo-${Date.now().toString(36)}-${this.traceSeq}`, ...extra });
  }
  private unauthorized(): ApiError { return this.problem(401, 'Unauthorized', 'Sign in to continue.'); }
  private forbidden(): ApiError { return this.problem(403, 'Forbidden', "You don't have permission to do that."); }
  private notFound(what: string, id: number | string): ApiError { return this.problem(404, 'Not Found', `${what} ${id} not found.`); }
  private conflict(): ApiError { return this.problem(409, 'Conflict', CONCURRENCY, { type: '/problems/concurrency' }); }
  private validation(errors: { field: string; code: string; message: string }[]): ApiError {
    const e: Record<string, string[]> = {};
    const codes: Record<string, string[]> = {};
    for (const x of errors) { (e[x.field] ??= []).push(x.message); (codes[x.field] ??= []).push(x.code); }
    return this.problem(400, 'One or more validation errors occurred.', errors[0]?.message, { type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1', errors: e, codes });
  }

  /* ------------------------------------------------------------ auth */

  login(req: LoginRequest): LoginResponse {
    this.ensureDb();
    const now = Date.now();
    this.failedLogins = this.failedLogins.filter((t) => now - t < 60_000);
    if (this.failedLogins.length >= 5) throw this.problem(429, 'Too Many Requests', 'Too many sign-in attempts. Wait a minute and try again.');
    const email = String(req?.email ?? '').trim().toLowerCase();
    const user = DEMO_USERS.find((u) => u.email === email);
    if (!user || req.password !== DEMO_PASSWORD) {
      this.failedLogins.push(now);
      this.audit(null, 'auth.login_failed', 'user', null, `Failed sign-in for ${email || '(empty email)'}`, null);
      throw this.problem(401, 'Unauthorized', 'Email or password is incorrect.');
    }
    const exp = this.opts.now().getTime() + TOKEN_MINUTES * 60_000;
    const token = TOKEN_PREFIX + btoa(JSON.stringify({ sub: user.id, exp }));
    this.audit(user, 'auth.login', 'user', user.id, `${user.displayName} signed in`, null);
    return { accessToken: token, expiresAt: new Date(exp).toISOString(), user: toUserDto(user) };
  }

  /** Unsigned demo token (the real API issues a signed JWT); expiry is still enforced. */
  private auth(token: string | null, ...roles: Role[]): DemoUser {
    this.ensureDb();
    if (!token?.startsWith(TOKEN_PREFIX)) throw this.unauthorized();
    let claims: { sub?: string; exp?: number };
    try { claims = JSON.parse(atob(token.slice(TOKEN_PREFIX.length))) as { sub?: string; exp?: number }; } catch { throw this.unauthorized(); }
    const user = DEMO_USERS.find((u) => u.id === claims.sub);
    if (!user || typeof claims.exp !== 'number' || claims.exp <= this.opts.now().getTime()) throw this.unauthorized();
    if (roles.length && !roles.includes(user.role)) throw this.forbidden();
    return user;
  }

  me(token: string | null): UserDto { return toUserDto(this.auth(token)); }

  meta(token: string | null): MetaDto {
    this.auth(token);
    const c = this.clock();
    return {
      clinicName: 'Linden Street Clinic',
      timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC',
      today: c.today, nowMin: c.nowMin,
      doctors: DOCTORS.map((d) => ({ id: d.id, name: d.name, shortName: d.shortName, specialty: d.specialty, serviceIds: [...d.serviceIds] })),
      services: SERVICES.map((s) => ({ id: s.id, name: s.name, durationMin: s.durationMin, priceCents: s.priceCents }))
    };
  }

  /* ------------------------------------------------------------ appointments */

  private ruleCtx(): RuleCtx {
    const c = this.clock();
    return { appointments: this.db.appointments, clients: this.db.clients, today: c.today, nowMin: c.nowMin };
  }

  private toDto(a: DbAppointment, role: Role): AppointmentDto {
    const client = this.db.clients.find((x) => x.id === a.clientId);
    const ctx = this.ruleCtx();
    const allowed = allowedTransitions(a, ctx, role);
    const main = mainActionFor(a, ctx.today);
    return {
      id: a.id, version: a.version, clientId: a.clientId, clientName: clientName(client), clientPhone: client?.phone ?? '',
      doctorId: a.doctorId, serviceId: a.serviceId, date: a.date, start: hm(a.start), end: hm(a.start + a.duration),
      durationMin: a.duration, priceCents: a.priceCents, status: a.status, notes: a.notes,
      arrivedAt: a.arrivedAt === null ? null : hm(a.arrivedAt),
      allowedTransitions: allowed,
      mainAction: main && allowed.includes(main.to) ? main : null
    };
  }

  private findAppt(user: DemoUser, id: number): DbAppointment {
    const a = this.db.appointments.find((x) => x.id === id);
    // A doctor can't even learn that another doctor's appointment exists.
    if (!a || (user.role === 'Doctor' && a.doctorId !== user.doctorId)) throw this.notFound('Appointment', id);
    return a;
  }

  listAppointments(token: string | null, date: string, doctorId?: string | null): AppointmentDto[] {
    const user = this.auth(token);
    if (!date) throw this.validation([{ field: 'date', code: 'required', message: 'Choose a date.' }]);
    if (!isDateStr(date)) throw this.validation([{ field: 'date', code: 'invalid', message: 'Use the format YYYY-MM-DD.' }]);
    const doc = user.role === 'Doctor' ? user.doctorId : doctorId || null;
    return this.db.appointments
      .filter((a) => a.date === date && (!doc || a.doctorId === doc))
      .sort((a, b) => a.start - b.start || (a.doctorId < b.doctorId ? -1 : a.doctorId > b.doctorId ? 1 : 0))
      .map((a) => this.toDto(a, user.role));
  }

  getAppointment(token: string | null, id: number): AppointmentDto {
    const user = this.auth(token);
    return this.toDto(this.findAppt(user, id), user.role);
  }

  createAppointment(token: string | null, req: CreateAppointmentRequest): AppointmentDto {
    const user = this.auth(token, 'FrontDesk', 'Admin');
    const draft: BookingDraft = {
      clientId: req.newClient ? null : req.clientId, newClient: req.newClient ?? null,
      serviceId: req.serviceId, doctorId: req.doctorId, date: req.date, start: req.start, notes: req.notes ?? ''
    };
    const errors = validateBooking(draft, this.ruleCtx());
    if (errors.length) throw this.validation(errors);
    const c = this.clock();
    let clientId = req.clientId as number;
    if (req.newClient) {
      const nc = req.newClient;
      const client = {
        id: this.db.next.client++, firstName: nc.firstName.trim(), lastName: nc.lastName.trim(),
        phone: formatPhone(normPhone(nc.phone)!), email: '', birthYear: null, createdAt: c.today
      };
      this.db.clients.push(client);
      clientId = client.id;
      this.audit(user, 'client.created', 'client', String(client.id), `Added client ${clientName(client)}`, null);
    }
    const svc = SVC[req.serviceId];
    const start = parseHm(req.start)!;
    const a: DbAppointment = {
      id: this.db.next.appointment++, clientId, doctorId: req.doctorId, serviceId: svc.id, date: req.date, start,
      duration: svc.durationMin, priceCents: svc.priceCents, status: 'confirmed', notes: (req.notes ?? '').trim(),
      arrivedAt: null, version: 1, createdAt: c.stamp, updatedAt: c.stamp, createdBy: user.email, updatedBy: user.email
    };
    this.db.appointments.push(a);
    this.db.reminders.push({
      id: this.db.next.reminder++, appointmentId: a.id, status: 'pending', scheduledAt: reminderScheduledAt(a.date, a.start, c.stamp),
      attempts: 0, sentAt: null, attemptedAt: null, error: null, messageText: null
    });
    const who = clientName(this.db.clients.find((x) => x.id === clientId));
    this.audit(user, 'appointment.created', 'appointment', String(a.id),
      `Booked ${who} · ${fmtDateShort(a.date)}, ${fmtTime(a.start)} with ${DOC[a.doctorId].shortName}`, null);
    this.save();
    return this.toDto(a, user.role);
  }

  updateAppointment(token: string | null, id: number, req: UpdateAppointmentRequest): AppointmentDto {
    const user = this.auth(token, 'FrontDesk', 'Admin');
    const a = this.findAppt(user, id);
    if (req.version !== a.version) throw this.conflict();
    const errors = validateBooking({ id, serviceId: req.serviceId, doctorId: req.doctorId, date: req.date, start: req.start, notes: req.notes ?? '' }, this.ruleCtx());
    if (errors.length) throw this.validation(errors);
    const c = this.clock();
    const start = parseHm(req.start)!;
    const svc = SVC[req.serviceId];
    const changes: Record<string, { from: string | null; to: string | null }> = {};
    const diff = (k: string, from: string, to: string) => { if (from !== to) changes[k] = { from, to }; };
    diff('doctor', DOC[a.doctorId].shortName, DOC[req.doctorId].shortName);
    diff('service', SVC[a.serviceId].name, svc.name);
    diff('date', a.date, req.date);
    diff('start', hm(a.start), req.start);
    diff('notes', a.notes, (req.notes ?? '').trim());
    const moved = a.date !== req.date || a.start !== start;
    Object.assign(a, {
      doctorId: req.doctorId, serviceId: svc.id, duration: svc.durationMin, priceCents: svc.priceCents, date: req.date, start,
      notes: (req.notes ?? '').trim(), version: a.version + 1, updatedAt: c.stamp, updatedBy: user.email
    });
    if (moved) {
      for (const r of this.db.reminders) {
        if (r.appointmentId === a.id && r.status === 'pending') { r.scheduledAt = reminderScheduledAt(a.date, a.start, c.stamp); r.attempts = 0; r.error = null; }
      }
    }
    if (Object.keys(changes).length) {
      const who = clientName(this.db.clients.find((x) => x.id === a.clientId));
      this.audit(user, 'appointment.updated', 'appointment', String(a.id), moved ? `Moved ${who} to ${fmtDateShort(a.date)}, ${fmtTime(a.start)}` : `Updated ${who}'s appointment`, changes);
    }
    this.save();
    return this.toDto(a, user.role);
  }

  changeStatus(token: string | null, id: number, req: ChangeStatusRequest): AppointmentDto {
    const user = this.auth(token, 'FrontDesk', 'Admin', 'Doctor');
    const a = this.findAppt(user, id);
    if (!STATUSES.includes(req.status)) throw this.validation([{ field: 'status', code: 'required', message: 'Choose a status.' }]);
    if (user.role === 'Doctor' && !DOCTOR_TARGETS.has(req.status)) throw this.forbidden();
    if (req.version !== a.version) throw this.conflict();
    const r = canTransition(a, req.status, this.ruleCtx());
    if (!r.ok) throw this.validation([{ field: 'status', code: r.code!, message: r.message! }]);
    const c = this.clock();
    const from = a.status;
    a.status = req.status;
    if (req.status === 'checked_in' && from !== 'done') a.arrivedAt = c.nowMin;
    if (req.status === 'confirmed' || req.status === 'no_show' || req.status === 'cancelled') a.arrivedAt = null;
    a.version += 1; a.updatedAt = c.stamp; a.updatedBy = user.email;
    const who = clientName(this.db.clients.find((x) => x.id === a.clientId));
    this.audit(user, 'appointment.status_changed', 'appointment', String(a.id), `${who}: ${STATUS_LABEL[from]} → ${STATUS_LABEL[req.status]}`,
      { status: { from: STATUS_LABEL[from], to: STATUS_LABEL[req.status] } });
    this.save();
    return this.toDto(a, user.role);
  }

  availability(token: string | null, doctorId: string, date: string, serviceId: string, excludeId?: number | null): AvailabilityDto {
    this.auth(token, 'FrontDesk', 'Admin');
    const errs: { field: string; code: string; message: string }[] = [];
    if (!DOC[doctorId]) errs.push({ field: 'doctorId', code: 'required', message: 'Choose a doctor.' });
    if (!isDateStr(date)) errs.push({ field: 'date', code: 'required', message: 'Choose a date.' });
    if (!SVC[serviceId]) errs.push({ field: 'serviceId', code: 'required', message: 'Choose a service.' });
    if (errs.length) throw this.validation(errs);
    const { open, close } = hoursFor(date);
    const ctx = this.ruleCtx();
    const dur = SVC[serviceId].durationMin;
    const slots = [];
    for (let m = open; m + dur <= close; m += SLOT) {
      const cand = { id: excludeId ?? -1, clientId: 0, doctorId, date, start: m, duration: dur, status: 'confirmed' as Status };
      slots.push({ start: hm(m), busy: !!findConflict(cand, ctx.appointments), past: date < ctx.today || (date === ctx.today && m < ctx.nowMin) });
    }
    return { date, doctorId, serviceId, open: hm(open), close: hm(close), slots };
  }

  /* ------------------------------------------------------------ clients */

  private clientSummary(id: number): ClientSummaryDto {
    const c = this.db.clients.find((x) => x.id === id)!;
    const done = this.db.appointments.filter((a) => a.clientId === id && a.status === 'done');
    const last = done.reduce<DbAppointment | null>((m, a) => (!m || a.date > m.date || (a.date === m.date && a.start > m.start) ? a : m), null);
    return { id: c.id, firstName: c.firstName, lastName: c.lastName, phone: c.phone, email: c.email, birthYear: c.birthYear, visits: done.length, lastVisit: last?.date ?? null };
  }

  /** Clients a user may see: all for front desk and admin; for a doctor, only people with a visit booked with them. */
  private visibleClients(user: DemoUser): Set<number> | null {
    return user.role === 'Doctor' ? new Set(this.db.appointments.filter((a) => a.doctorId === user.doctorId).map((a) => a.clientId)) : null;
  }

  listClients(token: string | null, q: string, page: number, pageSize: number): Paged<ClientSummaryDto> {
    const user = this.auth(token);
    const visible = this.visibleClients(user);
    const rows = this.db.clients.filter((c) => (!visible || visible.has(c.id)) && clientMatches(c, q ?? '')).sort(compareClients);
    return paged(rows.map((c) => c.id), page, pageSize, (id) => this.clientSummary(id));
  }

  getClient(token: string | null, id: number): ClientDetailDto {
    const user = this.auth(token);
    const visible = this.visibleClients(user);
    if (!this.db.clients.some((c) => c.id === id) || (visible && !visible.has(id))) throw this.notFound('Client', id);
    const { today, nowMin } = this.clock();
    // A doctor sees the client's profile but only the visits with them.
    const mine = this.db.appointments.filter((a) => a.clientId === id && (user.role !== 'Doctor' || a.doctorId === user.doctorId));
    const isUpcoming = (a: DbAppointment) => (a.status === 'confirmed' || a.status === 'checked_in') &&
      (a.date > today || (a.date === today && (a.status === 'checked_in' || a.start + a.duration > nowMin)));
    const upcoming = mine.filter(isUpcoming).sort((a, b) => a.date.localeCompare(b.date) || a.start - b.start);
    const history = mine.filter((a) => !isUpcoming(a) && hasStarted(a, today, nowMin)).sort((a, b) => b.date.localeCompare(a.date) || b.start - a.start);
    const done = mine.filter((a) => a.status === 'done');
    const last = history.find((a) => a.status === 'done') ?? null;
    return {
      client: this.clientSummary(id),
      noShows: mine.filter((a) => a.status === 'no_show').length,
      spendCents: done.reduce((t, a) => t + a.priceCents, 0),
      lastVisit: last ? { date: last.date, serviceName: SVC[last.serviceId].name } : null,
      nextAppointment: upcoming[0] ? this.toDto(upcoming[0], user.role) : null,
      upcoming: upcoming.map((a) => this.toDto(a, user.role)),
      history: history.map((a) => this.toDto(a, user.role))
    };
  }

  /* ------------------------------------------------------------ reminders */

  private reminderRows(): { r: DbReminder; a: DbAppointment }[] {
    const byId = new Map(this.db.appointments.map((a) => [a.id, a]));
    const rows: { r: DbReminder; a: DbAppointment }[] = [];
    for (const r of this.db.reminders) {
      const a = byId.get(r.appointmentId);
      if (!a || (r.status === 'pending' && a.status === 'cancelled')) continue;
      rows.push({ r, a });
    }
    return rows;
  }

  private grouped(): Record<ReminderFilter, { r: DbReminder; a: DbAppointment }[]> {
    const rows = this.reminderRows();
    const newest = (x: { r: DbReminder }) => x.r.sentAt ?? x.r.attemptedAt ?? x.r.scheduledAt;
    const byNewest = (x: { r: DbReminder }, y: { r: DbReminder }) => newest(y).localeCompare(newest(x)) || y.r.id - x.r.id;
    const pending = rows.filter((x) => x.r.status === 'pending').sort((x, y) => x.r.scheduledAt.localeCompare(y.r.scheduledAt) || x.r.id - y.r.id);
    const failed = rows.filter((x) => x.r.status === 'failed').sort(byNewest);
    const sent = rows.filter((x) => x.r.status === 'sent').sort(byNewest);
    return { pending, failed, sent, all: [...failed, ...pending, ...sent] };
  }

  private reminderDto(r: DbReminder, a: DbAppointment): ReminderDto {
    const c = this.db.clients.find((x) => x.id === a.clientId)!;
    const now = this.clock().stamp;
    const ahead = dtStr(a.date, a.start) > now;
    const canSend = (r.status === 'pending' || r.status === 'failed') && a.status !== 'cancelled' && ahead;
    const note = canSend || r.status === 'sent' ? null : a.status === 'cancelled' ? 'Visit cancelled, nothing to send' : 'Visit already started, too late to send';
    return {
      id: r.id, appointmentId: a.id, clientName: clientName(c), clientPhone: c.phone,
      appointmentDate: a.date, appointmentStart: hm(a.start), doctorShortName: DOC[a.doctorId].shortName,
      status: r.status, scheduledAt: r.scheduledAt, sentAt: r.sentAt, attemptedAt: r.attemptedAt, attempts: r.attempts, error: r.error,
      messageText: r.messageText ?? reminderText(c.firstName, a.serviceId, a.doctorId, a.date, a.start),
      canSend, note
    };
  }

  listReminders(token: string | null, status: ReminderFilter, page: number, pageSize: number): Paged<ReminderDto> {
    this.auth(token, 'FrontDesk', 'Admin');
    const rows = this.grouped()[status] ?? this.grouped().pending;
    return paged(rows, page, pageSize, (x) => this.reminderDto(x.r, x.a));
  }

  reminderCounts(token: string | null): ReminderCountsDto {
    this.auth(token, 'FrontDesk', 'Admin');
    const g = this.grouped();
    return { pending: g.pending.length, failed: g.failed.length, sent: g.sent.length, all: g.all.length };
  }

  /** "Send now" / "Retry": goes through the same sender as the background job, result is final. */
  sendReminder(token: string | null, id: number): ReminderDto {
    const user = this.auth(token, 'FrontDesk', 'Admin');
    const r = this.db.reminders.find((x) => x.id === id);
    const a = r && this.db.appointments.find((x) => x.id === r.appointmentId);
    if (!r || !a) throw this.notFound('Reminder', id);
    const dto = this.reminderDto(r, a);
    if (!dto.canSend) throw this.validation([{ field: 'reminder', code: 'cannot_send', message: dto.note ?? 'This reminder was already sent.' }]);
    this.deliver(r, a, user, true);
    this.save();
    return this.reminderDto(r, a);
  }

  /** One run of the reminder job: send every due reminder of a confirmed, still-upcoming visit. */
  tick(): number {
    this.ensureDb();
    const now = this.clock().stamp;
    let sent = 0;
    for (const r of this.db.reminders) {
      if (r.status !== 'pending' || r.scheduledAt > now) continue;
      const a = this.db.appointments.find((x) => x.id === r.appointmentId);
      if (!a || a.status !== 'confirmed' || dtStr(a.date, a.start) <= now) continue;
      this.deliver(r, a, null, false);
      sent += 1;
    }
    if (sent) this.save();
    return sent;
  }

  private deliver(r: DbReminder, a: DbAppointment, user: DemoUser | null, manual: boolean): void {
    const c = this.db.clients.find((x) => x.id === a.clientId)!;
    const { stamp } = this.clock();
    const text = reminderText(c.firstName, a.serviceId, a.doctorId, a.date, a.start);
    r.attempts += 1;
    r.attemptedAt = stamp;
    const permanent = digitsOnly(c.phone).length < 10;
    const transient = !permanent && this.random() < this.failureRate;
    const who = clientName(c);
    if (!permanent && !transient) {
      Object.assign(r, { status: 'sent', sentAt: stamp, error: null, messageText: text });
      this.audit(user, manual ? 'reminder.sent_manually' : 'reminder.sent', 'reminder', String(r.id), `Reminder sent to ${who}`, null);
      return;
    }
    const error = permanent ? 'Invalid phone number' : 'Carrier rejected message';
    const delay = manual ? null : retryDelayMinutes(r.attempts, permanent);
    r.error = error;
    r.messageText = text;
    if (delay === null) {
      r.status = 'failed';
      this.audit(user, 'reminder.failed', 'reminder', String(r.id), `Reminder to ${who} failed: ${error}`, null);
    } else {
      const next = new Date(this.opts.now().getTime() + delay * 60_000);
      r.scheduledAt = dtStr(localDate(next), next.getHours() * 60 + next.getMinutes());
      this.audit(user, 'reminder.retry_scheduled', 'reminder', String(r.id), `Reminder to ${who} failed (${error}); retry in ${delay} min`, null);
    }
  }

  /* ------------------------------------------------------------ stats, audit, admin */

  weekStats(token: string | null, start: string): WeekStatsDto {
    this.auth(token, 'FrontDesk', 'Admin');
    if (!isDateStr(start)) throw this.validation([{ field: 'start', code: 'required', message: 'Choose a week.' }]);
    return computeStats(this.db.appointments, { from: start, to: addDays(start, 6) });
  }

  listAudit(token: string | null, q: AuditQuery): Paged<AuditEntryDto> {
    this.auth(token, 'Admin');
    const actor = (q.actor ?? '').trim().toLowerCase();
    const rows = this.db.audit
      .filter((e) => (!q.entityType || e.entityType === q.entityType) && (!q.entityId || e.entityId === q.entityId) &&
        (!q.action || e.action.startsWith(q.action)) && (!actor || e.actorEmail.toLowerCase().includes(actor)))
      .sort((a, b) => b.id - a.id);
    return paged(rows, q.page ?? 1, q.pageSize ?? 50, (e) => ({ ...e }));
  }

  resetDemo(token: string | null): void {
    const user = this.auth(token, 'Admin');
    const c = this.clock();
    this.db = seedDb(c.today, c.nowMin, c.iso);
    this.audit(user, 'demo.reset', 'demo', null, 'Demo data reset', null);
    this.save();
  }

  private audit(user: DemoUser | null, action: string, entityType: string, entityId: string | null, summary: string, changes: DbAudit['changes']): void {
    this.db.audit.push({
      id: this.db.next.audit++, at: this.clock().iso,
      actorEmail: user?.email ?? 'system', actorRole: user?.role ?? 'System',
      action, entityType, entityId, summary, changes
    });
    this.save();
  }
}

function toUserDto(u: DemoUser): UserDto {
  return { id: u.id, email: u.email, displayName: u.displayName, role: u.role, doctorId: u.doctorId };
}

function localDate(d: Date): string {
  return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
}

function paged<T, R>(rows: T[], page: number, pageSize: number, map: (x: T) => R): Paged<R> {
  const size = Math.min(Math.max(1, Math.floor(pageSize) || 50), 200);
  const p = Math.max(1, Math.floor(page) || 1);
  return { items: rows.slice((p - 1) * size, p * size).map(map), page: p, pageSize: size, total: rows.length };
}
