// TS-only domain checks: generator shape and determinism, lanes, search, phone helpers.
import { clientMatches, formatPhone, normPhone } from './clients';
import { BLOCKING, DOC, hoursFor } from './constants';
import { generateSampleData } from './generator';
import { layoutLanes } from './lanes';
import { overlaps } from './rules';

describe('sample data generator', () => {
  const data = generateSampleData('2026-12-21', 630);

  it('is deterministic for the same now', () => {
    expect(generateSampleData('2026-12-21', 630)).toEqual(data);
  });

  it('has 120 clients with unique phones and exactly 2 invalid ones', () => {
    expect(data.clients.length).toBe(120);
    expect(new Set(data.clients.map((c) => c.phone)).size).toBe(120);
    expect(data.clients.filter((c) => normPhone(c.phone) === null).length).toBe(2);
    expect(data.clients[0]).toMatchObject({ id: 1, firstName: 'Jane', lastName: 'Ortiz', phone: '(415) 555-0123' });
  });

  it('keeps every appointment inside opening hours, offered by its doctor, and never double-booked', () => {
    for (const a of data.appointments) {
      const { open, close } = hoursFor(a.date);
      expect(a.start).toBeGreaterThanOrEqual(open);
      expect(a.start + a.duration).toBeLessThanOrEqual(close);
      expect(DOC[a.doctorId].serviceIds).toContain(a.serviceId);
    }
    const blocking = data.appointments.filter((a) => BLOCKING.has(a.status));
    for (const a of blocking) expect(blocking.some((b) => overlaps(a, b))).toBe(false);
  });

  it('shapes today around now: done/no-show before, checked in, confirmed later, one cancellation', () => {
    const today = data.appointments.filter((a) => a.date === '2026-12-21');
    expect(today.some((a) => a.status === 'no_show')).toBe(true);
    expect(today.some((a) => a.status === 'checked_in')).toBe(true);
    expect(today.filter((a) => a.status === 'cancelled').length).toBe(1);
    for (const a of today.filter((x) => x.start + x.duration <= 630)) expect(['done', 'no_show']).toContain(a.status);
    expect(data.appointments.length).toBeGreaterThan(400);
  });

  it('marks reminders for invalid phones as failed', () => {
    const byId = new Map(data.clients.map((c) => [c.id, c]));
    const apptById = new Map(data.appointments.map((a) => [a.id, a]));
    for (const r of data.reminders.filter((x) => x.status !== 'pending')) {
      const c = byId.get(apptById.get(r.appointmentId)!.clientId)!;
      if (normPhone(c.phone) === null) expect(r).toMatchObject({ status: 'failed', error: 'Invalid phone number' });
    }
  });
});

describe('lanes', () => {
  it('splits overlapping blocks and keeps separate clusters at full width', () => {
    const m = layoutLanes([
      { id: 1, start: 540, duration: 45 }, { id: 2, start: 555, duration: 30 }, { id: 3, start: 600, duration: 15 }
    ]);
    expect(m.get(1)).toEqual({ lane: 0, lanes: 2 });
    expect(m.get(2)).toEqual({ lane: 1, lanes: 2 });
    expect(m.get(3)).toEqual({ lane: 0, lanes: 1 });
  });
});

describe('client search and phones', () => {
  const zoe = { id: 2, firstName: 'Zoë', lastName: 'Chen', phone: '(628) 555-0142' };
  it('ignores case and accents and matches full names', () => {
    for (const q of ['zoe', 'ZOË', 'zoe chen', '  chen ']) expect(clientMatches(zoe, q)).toBe(true);
    expect(clientMatches(zoe, 'ortiz')).toBe(false);
  });
  it('matches 3+ phone digits only', () => {
    expect(clientMatches(zoe, '0142')).toBe(true);
    expect(clientMatches(zoe, '01')).toBe(false);
  });
  it('normalises and formats US phones', () => {
    expect(normPhone('+1 415 555 0199')).toBe('4155550199');
    expect(normPhone('555-0199')).toBeNull();
    expect(formatPhone('4155550199')).toBe('(415) 555-0199');
  });
});

// Cross-language parity: the C# SampleDataGenerator must reproduce this exact snapshot
// (api/tests/Clinic.Domain.Tests/SampleDataParityTests.cs reads the same file).
import snapshot from '../../../../shared/sample-data.2026-12-21T10-30.json';
import { sampleFingerprint } from './fingerprint';

describe('sample data parity snapshot', () => {
  it('matches shared/sample-data.2026-12-21T10-30.json', () => {
    expect(sampleFingerprint(generateSampleData('2026-12-21', 630))).toEqual(snapshot.lines);
  });
});
