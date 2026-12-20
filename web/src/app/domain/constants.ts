// Clinic reference data: doctors, services, statuses, slot size, opening hours.
import { weekdayIdx } from './dates';

export type Status = 'confirmed' | 'checked_in' | 'done' | 'no_show' | 'cancelled';
export type ReminderStatus = 'pending' | 'sending' | 'sent' | 'failed';

export interface Doctor { id: string; name: string; shortName: string; lastName: string; specialty: string; serviceIds: string[] }
export interface Service { id: string; name: string; smsName: string; durationMin: number; priceCents: number }

export const DOCTORS: readonly Doctor[] = [
  { id: 'd1', name: 'Dr. Maya Okafor', shortName: 'Dr. Okafor', lastName: 'Okafor', specialty: 'Family medicine', serviceIds: ['s1', 's2', 's3', 's5'] },
  { id: 'd2', name: 'Dr. Daniel Reyes', shortName: 'Dr. Reyes', lastName: 'Reyes', specialty: 'Pediatrics', serviceIds: ['s1', 's2', 's4', 's5'] },
  { id: 'd3', name: 'Dr. Hannah Lindqvist', shortName: 'Dr. Lindqvist', lastName: 'Lindqvist', specialty: 'Dermatology', serviceIds: ['s2', 's6', 's7'] },
  { id: 'd4', name: 'Dr. Samuel Brooks', shortName: 'Dr. Brooks', lastName: 'Brooks', specialty: 'Sports medicine', serviceIds: ['s1', 's2', 's8'] }
];

export const SERVICES: readonly Service[] = [
  { id: 's1', name: 'GP consultation', smsName: 'GP consultation', durationMin: 30, priceCents: 8500 },
  { id: 's2', name: 'Follow-up visit', smsName: 'follow-up visit', durationMin: 15, priceCents: 4500 },
  { id: 's3', name: 'Annual physical', smsName: 'annual physical', durationMin: 60, priceCents: 18000 },
  { id: 's4', name: 'Child wellness check', smsName: 'child wellness check', durationMin: 30, priceCents: 9500 },
  { id: 's5', name: 'Vaccination', smsName: 'vaccination', durationMin: 15, priceCents: 4000 },
  { id: 's6', name: 'Skin check', smsName: 'skin check', durationMin: 30, priceCents: 12000 },
  { id: 's7', name: 'Mole removal', smsName: 'mole removal', durationMin: 45, priceCents: 26000 },
  { id: 's8', name: 'Physio session', smsName: 'physio session', durationMin: 45, priceCents: 11000 }
];

export const DOC: Readonly<Record<string, Doctor>> = Object.fromEntries(DOCTORS.map((d) => [d.id, d]));
export const SVC: Readonly<Record<string, Service>> = Object.fromEntries(SERVICES.map((s) => [s.id, s]));

export const STATUSES: readonly Status[] = ['confirmed', 'checked_in', 'done', 'no_show', 'cancelled'];
export const STATUS_LABEL: Readonly<Record<Status, string>> = { confirmed: 'Confirmed', checked_in: 'Checked in', done: 'Done', no_show: 'No-show', cancelled: 'Cancelled' };
export const REMINDER_LABEL: Readonly<Record<ReminderStatus, string>> = { pending: 'Pending', sending: 'Sending', sent: 'Sent', failed: 'Failed' };

/** Confirmed, checked-in and done occupy their slot; no-show and cancelled free it. */
export const BLOCKING: ReadonlySet<Status> = new Set<Status>(['confirmed', 'checked_in', 'done']);
export const SLOT = 15;
export const NAME_MAX = 60;
export const NOTES_MAX = 300;
export const CLINIC_PHONE = '(415) 555-0100';

/** Opening hours: Mon–Fri 08:00–18:00, Sat–Sun 09:00–14:00 (minutes from midnight). */
export function hoursFor(date: string): { open: number; close: number } {
  const wd = weekdayIdx(date);
  return wd === 0 || wd === 6 ? { open: 9 * 60, close: 14 * 60 } : { open: 8 * 60, close: 18 * 60 };
}
