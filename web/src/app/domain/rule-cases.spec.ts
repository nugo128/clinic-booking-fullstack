// Runs every vector in shared/rule-cases.json against the TypeScript domain.
// The C# domain runs the same file in api/tests/Clinic.Domain.Tests, so the two can't drift apart.
import cases from '../../../../shared/rule-cases.json';
import { hoursFor, Status } from './constants';
import { addDays } from './dates';
import { fmtDateLong, fmtDateShort, fmtMoney, fmtRange, fmtTime } from './format';
import { reminderScheduledAt, reminderText, retryDelayMinutes } from './reminders';
import { allowedTransitions, BookingDraft, canTransition, mainActionFor, overlaps, RuleAppointment, RuleCtx, validateBooking } from './rules';
import { computeStats, StatsAppointment, weekRange } from './stats';

const ctx: RuleCtx = cases.context as unknown as RuleCtx;
const appt = (id: number): RuleAppointment => {
  const a = ctx.appointments.find((x) => x.id === id);
  if (!a) throw new Error('No appointment ' + id + ' in the shared context');
  return a;
};

describe('shared rule vectors: validateBooking', () => {
  for (const c of cases.validate) {
    it(c.name, () => {
      expect(validateBooking(c.draft as BookingDraft, ctx)).toEqual(c.errors);
    });
  }
});

describe('shared rule vectors: status transitions', () => {
  for (const c of cases.transitions) {
    it(c.name, () => {
      const r = canTransition(appt(c.appointmentId), c.to as Status, ctx);
      expect({ ok: r.ok, code: r.code, message: r.message }).toEqual({ ok: c.ok, code: c.code, message: c.message });
    });
  }
  for (const c of cases.allowedTransitions) {
    it(`allowed targets for #${c.appointmentId} as ${c.role}`, () => {
      expect(allowedTransitions(appt(c.appointmentId), ctx, c.role as 'FrontDesk' | 'Doctor' | 'Admin')).toEqual(c.expected);
    });
  }
  for (const c of cases.mainAction) {
    it(`main action for #${c.appointmentId}`, () => {
      expect(mainActionFor(appt(c.appointmentId), ctx.today)).toEqual(c.expected);
    });
  }
});

describe('shared rule vectors: overlaps and hours', () => {
  for (const c of cases.overlaps) {
    it(c.name, () => {
      expect(overlaps(c.a as RuleAppointment, c.b as RuleAppointment)).toBe(c.expected);
      expect(overlaps(c.b as RuleAppointment, c.a as RuleAppointment)).toBe(c.expected);
    });
  }
  for (const c of cases.hours) {
    it(`opening hours on ${c.date}`, () => expect(hoursFor(c.date)).toEqual({ open: c.open, close: c.close }));
  }
});

describe('shared rule vectors: formatting', () => {
  it('time ranges', () => { for (const [a, b, s] of cases.format.range) expect(fmtRange(a as number, b as number)).toBe(s); });
  it('times', () => { for (const [m, s] of cases.format.time) expect(fmtTime(m as number)).toBe(s); });
  it('short dates', () => { for (const [d, s] of cases.format.dateShort) expect(fmtDateShort(d)).toBe(s); });
  it('long dates', () => { for (const [d, s] of cases.format.dateLong) expect(fmtDateLong(d)).toBe(s); });
  it('date arithmetic', () => { for (const [d, n, s] of cases.format.addDays) expect(addDays(d as string, n as number)).toBe(s); });
  it('money', () => { for (const [c, s] of cases.format.money) expect(fmtMoney(c as number)).toBe(s); });
});

describe('shared rule vectors: reminders', () => {
  for (const c of cases.reminders.text) {
    it(`text for ${c.firstName}`, () => expect(reminderText(c.firstName, c.serviceId, c.doctorId, c.date, c.start)).toBe(c.expected));
  }
  for (const c of cases.reminders.schedule) {
    it(`schedule for ${c.date} ${c.start}`, () => expect(reminderScheduledAt(c.date, c.start, c.now)).toBe(c.expected));
  }
  for (const c of cases.reminders.retry) {
    it(`retry after ${c.attempts} attempt(s), permanent=${c.permanent}`, () => expect(retryDelayMinutes(c.attempts, c.permanent)).toBe(c.expected));
  }
});

describe('shared rule vectors: stats', () => {
  for (const w of cases.stats.weeks) {
    it(`${w.which} week from ${w.today}`, () => expect(weekRange(w.today, w.which as 'this' | 'last')).toEqual({ from: w.from, to: w.to }));
  }
  for (const c of cases.stats.cases) {
    it(`week ${c.from}`, () => {
      const s = computeStats(cases.stats.appointments as StatsAppointment[], { from: c.from, to: c.to });
      const e = c.expected;
      expect({
        bookings: s.bookings, cancellations: s.cancellations, noShows: s.noShows, doneCount: s.doneCount, noShowRate: s.noShowRate,
        revenueDoneCents: s.revenueDoneCents, revenueProjectedCents: s.revenueProjectedCents,
        days: s.days.map((d) => d.count), hours: s.hours.map((h) => h.count),
        services: s.services.map(({ id, doneCents, projectedCents }) => ({ id, doneCents, projectedCents }))
      }).toEqual(e);
    });
  }
});
