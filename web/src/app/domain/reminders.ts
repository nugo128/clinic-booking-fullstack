// SMS reminder policy: template text, schedule time and retry backoff.
import { CLINIC_PHONE, DOC, SVC } from './constants';
import { addDays, dtStr } from './dates';
import { fmtDateShort, fmtTime } from './format';

/** "Hi Jane, this is a reminder of your GP consultation with Dr. Okafor on Mon, Dec 21 at 9:30 AM. …" */
export function reminderText(firstName: string, serviceId: string, doctorId: string, date: string, start: number): string {
  const svc = SVC[serviceId];
  const doc = DOC[doctorId];
  return 'Hi ' + firstName + ', this is a reminder of your ' + (svc ? svc.smsName : 'appointment') + ' with ' +
    (doc ? 'Dr. ' + doc.lastName : 'your doctor') + ' on ' + fmtDateShort(date) + ' at ' + fmtTime(start) +
    '. Reply C to confirm or call ' + CLINIC_PHONE + '. Linden Street Clinic';
}

/** 24 hours before the visit, but never earlier than now ('YYYY-MM-DDTHH:mm', clinic-local). */
export function reminderScheduledAt(date: string, start: number, now: string): string {
  const at = dtStr(addDays(date, -1), start);
  return at > now ? at : now;
}

/** Minutes to wait after a transient failure: 1, 5, 15. The first try plus 3 retries; then the reminder fails. */
export const RETRY_DELAYS_MIN: readonly number[] = [1, 5, 15];
export const MAX_ATTEMPTS = RETRY_DELAYS_MIN.length + 1;

/** Delay before the next try after `attempts` failed tries, or null when it should be marked failed. */
export function retryDelayMinutes(attempts: number, permanent: boolean): number | null {
  if (permanent || attempts >= MAX_ATTEMPTS) return null;
  return RETRY_DELAYS_MIN[Math.max(0, attempts - 1)];
}
