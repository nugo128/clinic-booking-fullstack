// One text line per generated row; used to prove the TS and C# generators agree (shared snapshot file).
import { SampleData } from './generator';

export function sampleFingerprint(d: SampleData): string[] {
  const n = (v: unknown) => (v === null || v === undefined ? '' : String(v));
  return [
    ...d.clients.map((c) => ['c', c.id, c.firstName, c.lastName, c.phone, c.email, c.birthYear, c.createdAt].map(n).join('|')),
    ...d.appointments.map((a) => ['a', a.id, a.clientId, a.doctorId, a.serviceId, a.date, a.start, a.duration, a.priceCents, a.status, a.arrivedAt, a.notes, a.createdAt].map(n).join('|')),
    ...d.reminders.map((r) => ['r', r.id, r.appointmentId, r.status, r.scheduledAt, r.attempts, r.sentAt, r.attemptedAt, r.error].map(n).join('|'))
  ];
}
