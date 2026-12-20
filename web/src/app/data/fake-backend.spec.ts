import { ApiError } from '../core/api-error';
import { CreateAppointmentRequest } from '../core/api-types';
import { FakeBackend } from './fake-backend';
import { DB_KEY, KeyValueStore } from './fake-db';

/** In-memory store + a controllable clock pinned to Monday 21 Dec 2026, 10:30 (the shared vectors' day). */
function setup(opts: { failureRate?: number; random?: () => number } = {}) {
  const data = new Map<string, string>();
  const store: KeyValueStore = { get: (k) => data.get(k) ?? null, set: (k, v) => void data.set(k, v), remove: (k) => void data.delete(k) };
  let now = new Date(2026, 11, 21, 10, 30);
  const be = new FakeBackend({ now: () => now, store, failureRate: opts.failureRate ?? 0, random: opts.random });
  const token = (email: string) => be.login({ email, password: 'Demo123!' }).accessToken;
  return { be, store, data, token, advance: (min: number) => { now = new Date(now.getTime() + min * 60_000); } };
}

function apiError(fn: () => unknown): ApiError {
  try { fn(); } catch (e) { if (e instanceof ApiError) return e; throw e; }
  throw new Error('expected an ApiError');
}

const booking = (over: Partial<CreateAppointmentRequest> = {}): CreateAppointmentRequest => ({
  clientId: 1, newClient: null, serviceId: 's6', doctorId: 'd3', date: '2026-12-23', start: '14:00', notes: '', ...over
});

/** First open slot (optionally before a time) — the sample clinic is busy, so tests ask instead of guessing. */
function freeSlot(be: FakeBackend, t: string, doctorId: string, date: string, serviceId: string, before = '99:99'): string {
  const s = be.availability(t, doctorId, date, serviceId).slots.find((x) => !x.busy && !x.past && x.start < before);
  if (!s) throw new Error(`no free slot for ${doctorId} on ${date}`);
  return s.start;
}

describe('FakeBackend (demo-mode server)', () => {
  it('signs in demo users and rejects wrong passwords with 401, then rate-limits with 429', () => {
    const { be } = setup();
    expect(be.login({ email: 'FrontDesk@linden.demo ', password: 'Demo123!' }).user.role).toBe('FrontDesk');
    for (let i = 0; i < 5; i++) expect(apiError(() => be.login({ email: 'frontdesk@linden.demo', password: 'nope' })).status).toBe(401);
    expect(apiError(() => be.login({ email: 'frontdesk@linden.demo', password: 'Demo123!' })).status).toBe(429);
  });

  it('requires a valid token', () => {
    const { be } = setup();
    expect(apiError(() => be.meta(null)).status).toBe(401);
    expect(apiError(() => be.meta('demo.garbage')).status).toBe(401);
  });

  it('expires tokens after 60 minutes', () => {
    const { be, token, advance } = setup();
    const t = token('frontdesk@linden.demo');
    advance(61);
    expect(apiError(() => be.me(t)).status).toBe(401);
  });

  it('enforces roles: doctors cannot book, only admins read the audit log', () => {
    const { be, token } = setup();
    const doc = token('dr.okafor@linden.demo');
    expect(apiError(() => be.createAppointment(doc, booking())).status).toBe(403);
    expect(apiError(() => be.listAudit(token('frontdesk@linden.demo'), {})).status).toBe(403);
    expect(be.listAudit(token('admin@linden.demo'), {}).total).toBeGreaterThan(0);
  });

  it("limits a doctor to their own appointments, server-side", () => {
    const { be, token } = setup();
    const doc = token('dr.okafor@linden.demo');
    const all = be.listAppointments(doc, '2026-12-21', 'd2');
    expect(all.length).toBeGreaterThan(0);
    expect(all.every((a) => a.doctorId === 'd1')).toBe(true);
    const other = be.listAppointments(token('frontdesk@linden.demo'), '2026-12-21', 'd2')[0];
    expect(apiError(() => be.getAppointment(doc, other.id)).status).toBe(404);
  });

  it('shows a doctor only their own patients', () => {
    const { be, token } = setup();
    const all = be.listClients(token('frontdesk@linden.demo'), '', 1, 200);
    const doc = token('dr.okafor@linden.demo');
    const mine = be.listClients(doc, '', 1, 200);
    expect(mine.total).toBeGreaterThan(0);
    expect(mine.total).toBeLessThan(all.total);
    const stranger = all.items.find((c) => !mine.items.some((m) => m.id === c.id))!;
    expect(apiError(() => be.getClient(doc, stranger.id)).status).toBe(404);
  });

  it('creates a booking with a pending reminder and an audit entry', () => {
    const { be, token } = setup();
    const t = token('frontdesk@linden.demo');
    const a = be.createAppointment(t, booking());
    expect(a).toMatchObject({ clientName: 'Jane Ortiz', start: '14:00', end: '14:30', status: 'confirmed', version: 1, priceCents: 12000 });
    expect(a.allowedTransitions).toEqual(['cancelled']);
    const pending = be.listReminders(t, 'pending', 1, 500).items.find((r) => r.appointmentId === a.id)!;
    expect(pending.scheduledAt).toBe('2026-12-22T14:00');
    expect(be.listAudit(token('admin@linden.demo'), { action: 'appointment.' }).items[0].summary).toBe('Booked Jane Ortiz · Wed, Dec 23, 2:00 PM with Dr. Lindqvist');
  });

  it('rejects an overlap with the exact rule message as ValidationProblemDetails', () => {
    const { be, token } = setup();
    const t = token('frontdesk@linden.demo');
    be.createAppointment(t, booking());
    const e = apiError(() => be.createAppointment(t, booking({ clientId: 2, start: '14:15' })));
    expect(e.status).toBe(400);
    expect(e.problem.errors).toEqual({ start: ['Dr. Hannah Lindqvist is already booked 2:00–2:30 PM with Jane Ortiz.'] });
    expect(e.problem.codes).toEqual({ start: ['overlap'] });
    expect(e.problem.traceId).toBeTruthy();
  });

  it('creates a new client on the booking path and rejects duplicates by phone', () => {
    const { be, token } = setup();
    const t = token('frontdesk@linden.demo');
    const a = be.createAppointment(t, booking({ clientId: null, newClient: { firstName: ' Mark ', lastName: 'Twain', phone: '1-415-555-0198' } }));
    expect(a.clientName).toBe('Mark Twain');
    expect(a.clientPhone).toBe('(415) 555-0198');
    const e = apiError(() => be.createAppointment(t, booking({ clientId: null, newClient: { firstName: 'X', lastName: 'Y', phone: '4155550198' }, start: '16:00' })));
    expect(e.problem.errors).toEqual({ phone: ['A client with this phone already exists: Mark Twain.'] });
  });

  it('uses optimistic concurrency: a stale version gets 409', () => {
    const { be, token } = setup();
    const t = token('frontdesk@linden.demo');
    const a = be.createAppointment(t, booking());
    be.updateAppointment(t, a.id, { serviceId: 's6', doctorId: 'd3', date: a.date, start: '15:00', notes: 'moved', version: 1 });
    const e = apiError(() => be.changeStatus(t, a.id, { status: 'cancelled', version: 1 }));
    expect(e.status).toBe(409);
    expect(e.problem.type).toBe('/problems/concurrency');
  });

  it('moves the pending reminder with the appointment and records the diff', () => {
    const { be, token } = setup();
    const t = token('frontdesk@linden.demo');
    const a = be.createAppointment(t, booking());
    const to = freeSlot(be, t, 'd3', '2026-12-24', 's6');
    be.updateAppointment(t, a.id, { serviceId: 's6', doctorId: 'd3', date: '2026-12-24', start: to, notes: '', version: 1 });
    const r = be.listReminders(t, 'pending', 1, 500).items.find((x) => x.appointmentId === a.id)!;
    expect(r.scheduledAt).toBe('2026-12-23T' + to);
    const entry = be.listAudit(token('admin@linden.demo'), { action: 'appointment.updated' }).items[0];
    expect(entry.changes).toEqual({ date: { from: '2026-12-23', to: '2026-12-24' }, start: { from: '14:00', to } });
  });

  it('hides a cancelled visit’s pending reminder and shows it again on restore', () => {
    const { be, token } = setup();
    const t = token('frontdesk@linden.demo');
    const a = be.createAppointment(t, booking());
    const c = be.changeStatus(t, a.id, { status: 'cancelled', version: 1 });
    expect(be.listReminders(t, 'all', 1, 500).items.some((r) => r.appointmentId === a.id)).toBe(false);
    be.changeStatus(t, a.id, { status: 'confirmed', version: c.version });
    expect(be.listReminders(t, 'pending', 1, 500).items.some((r) => r.appointmentId === a.id)).toBe(true);
  });

  it('applies status rules server-side and restricts doctors to in-room statuses', () => {
    const { be, token } = setup();
    const fd = token('frontdesk@linden.demo');
    const future = be.createAppointment(fd, booking({ doctorId: 'd1', serviceId: 's1' }));
    const e = apiError(() => be.changeStatus(fd, future.id, { status: 'checked_in', version: 1 }));
    expect(e.problem.errors).toEqual({ status: ["Only today's appointments can be checked in."] });
    const doc = token('dr.okafor@linden.demo');
    expect(apiError(() => be.changeStatus(doc, future.id, { status: 'cancelled', version: 1 })).status).toBe(403);
  });

  it('runs the reminder job: sends due reminders and fails invalid phones permanently', () => {
    const { be, token, advance } = setup();
    const t = token('frontdesk@linden.demo');
    // Tomorrow before 10:30: "24 h before" has passed, so the reminder is due at once.
    const a = be.createAppointment(t, booking({ date: '2026-12-22', start: freeSlot(be, t, 'd3', '2026-12-22', 's6', '10:30') }));
    expect(be.tick()).toBeGreaterThanOrEqual(1); // due now: 24 h before is already past
    const sent = be.listReminders(t, 'sent', 1, 500).items.find((r) => r.appointmentId === a.id)!;
    expect(sent).toMatchObject({ status: 'sent', sentAt: '2026-12-21T10:30', attempts: 1 });
    // Client 5 has an 8-digit phone.
    const bad = be.createAppointment(t, booking({ clientId: 5, doctorId: 'd1', serviceId: 's1', date: '2026-12-22', start: freeSlot(be, t, 'd1', '2026-12-22', 's1', '10:30') }));
    advance(1);
    be.tick();
    const failed = be.listReminders(t, 'failed', 1, 500).items.find((r) => r.appointmentId === bad.id)!;
    expect(failed).toMatchObject({ status: 'failed', error: 'Invalid phone number', attempts: 1, canSend: true });
  });

  it('retries transient failures after 1, 5 and 15 minutes, then gives up', () => {
    const { be, token, advance } = setup({ failureRate: 1, random: () => 0 });
    const t = token('frontdesk@linden.demo');
    const a = be.createAppointment(t, booking({ doctorId: 'd4', serviceId: 's1', date: '2026-12-22', start: freeSlot(be, t, 'd4', '2026-12-22', 's1', '10:30') }));
    const find = () => be.listReminders(t, 'all', 1, 500).items.find((r) => r.appointmentId === a.id)!;
    be.tick();
    expect(find()).toMatchObject({ status: 'pending', attempts: 1, scheduledAt: '2026-12-21T10:31', error: 'Carrier rejected message' });
    for (const wait of [1, 5, 15]) { advance(wait); be.tick(); }
    expect(find()).toMatchObject({ status: 'failed', attempts: 4 });
  });

  it('resets demo data for admins only', () => {
    const { be, token } = setup();
    expect(apiError(() => be.resetDemo(token('frontdesk@linden.demo'))).status).toBe(403);
    const admin = token('admin@linden.demo');
    be.createAppointment(admin, booking());
    be.resetDemo(admin);
    expect(be.listAudit(admin, {}).items.map((e) => e.action)).toEqual(['demo.reset', 'demo.seeded']);
  });

  it('persists to storage and reseeds when the saved day is not today', () => {
    const { be, data, token } = setup();
    be.createAppointment(token('frontdesk@linden.demo'), booking());
    const saved = JSON.parse(data.get(DB_KEY)!);
    expect(saved.anchorDate).toBe('2026-12-21');
    data.set(DB_KEY, JSON.stringify({ ...saved, anchorDate: '2026-12-20' }));
    const again = new FakeBackend({ now: () => new Date(2026, 11, 21, 10, 30), store: { get: (k) => data.get(k) ?? null, set: (k, v) => void data.set(k, v), remove: () => undefined } });
    const t = again.login({ email: 'admin@linden.demo', password: 'Demo123!' }).accessToken;
    expect(again.listAudit(t, { action: 'appointment.' }).total).toBe(0);
  });
});
