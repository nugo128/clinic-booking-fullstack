// Calendar-date helpers on 'YYYY-MM-DD' strings and minutes from midnight.
// Pure: no time zone, no clock. Weekday maths uses UTC so the host zone never matters.

export const pad2 = (n: number): string => String(n).padStart(2, '0');

function ymd(s: string): [number, number, number] {
  const [y, m, d] = s.split('-').map(Number);
  return [y, m, d];
}

function fromUtc(t: Date): string {
  return String(t.getUTCFullYear()).padStart(4, '0') + '-' + pad2(t.getUTCMonth() + 1) + '-' + pad2(t.getUTCDate());
}

/** True for a real calendar date written as 'YYYY-MM-DD'. */
export function isDateStr(s: unknown): s is string {
  if (typeof s !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(s)) return false;
  const [y, m, d] = ymd(s);
  const t = new Date(Date.UTC(2000, 0, 1));
  t.setUTCFullYear(y, m - 1, d);
  return fromUtc(t) === s;
}

/** Add calendar days (month and year safe). */
export function addDays(s: string, n: number): string {
  const [y, m, d] = ymd(s);
  const t = new Date(Date.UTC(2000, 0, 1));
  t.setUTCFullYear(y, m - 1, d + n);
  return fromUtc(t);
}

/** Day of week, 0 = Sunday. */
export function weekdayIdx(s: string): number {
  const [y, m, d] = ymd(s);
  const t = new Date(Date.UTC(2000, 0, 1));
  t.setUTCFullYear(y, m - 1, d);
  return t.getUTCDay();
}

/** Local 'YYYY-MM-DDTHH:mm' for a date plus minutes; minutes outside 0–1439 roll the date. */
export function dtStr(date: string, min: number): string {
  let day = date;
  let m = min;
  while (m < 0) { m += 1440; day = addDays(day, -1); }
  while (m >= 1440) { m -= 1440; day = addDays(day, 1); }
  return day + 'T' + pad2(Math.floor(m / 60)) + ':' + pad2(m % 60);
}

/** Split 'YYYY-MM-DDTHH:mm' into date and minutes. */
export function splitDT(s: string): { date: string; min: number } {
  const [d, t] = s.split('T');
  const [hh, mm] = (t ?? '00:00').split(':').map(Number);
  return { date: d, min: hh * 60 + mm };
}

/** 'HH:mm' (24 h) to minutes, or null when malformed or out of range. */
export function parseHm(v: unknown): number | null {
  if (typeof v !== 'string') return null;
  const m = /^(\d{2}):(\d{2})$/.exec(v);
  if (!m) return null;
  const h = Number(m[1]);
  const mi = Number(m[2]);
  return h < 24 && mi < 60 ? h * 60 + mi : null;
}

/** Minutes to 'HH:mm'. */
export const hm = (min: number): string => pad2(Math.floor(min / 60)) + ':' + pad2(min % 60);
