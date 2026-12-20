// en-US display formatting written out by hand (no Intl) so the C# port produces byte-identical text.
import { pad2, weekdayIdx } from './dates';

const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

const parts = (s: string) => {
  const [y, m, d] = s.split('-').map(Number);
  return { y, m, d };
};

/** "Monday" */
export const fmtWeekday = (s: string): string => WEEKDAYS[weekdayIdx(s)];
/** "Mon" */
export const fmtWeekdayShort = (s: string): string => WEEKDAYS[weekdayIdx(s)].slice(0, 3);
/** "Dec 21" */
export const fmtMD = (s: string): string => { const p = parts(s); return MONTHS[p.m - 1].slice(0, 3) + ' ' + p.d; };
/** "Dec 21, 2026" */
export const fmtMDY = (s: string): string => fmtMD(s) + ', ' + parts(s).y;
/** "Mon, Dec 21" */
export const fmtDateShort = (s: string): string => fmtWeekdayShort(s) + ', ' + fmtMD(s);
/** "Monday, December 21, 2026" */
export const fmtDateLong = (s: string): string => { const p = parts(s); return fmtWeekday(s) + ', ' + MONTHS[p.m - 1] + ' ' + p.d + ', ' + p.y; };

export function timeParts(min: number): { h: number; m: number; ap: 'AM' | 'PM'; hm: string } {
  const h24 = Math.floor(min / 60) % 24;
  const m = min % 60;
  const ap = h24 < 12 ? 'AM' : 'PM';
  const h = h24 % 12 === 0 ? 12 : h24 % 12;
  return { h, m, ap, hm: h + ':' + pad2(m) };
}

/** "9:30 AM" */
export const fmtTime = (min: number): string => { const p = timeParts(min); return p.hm + ' ' + p.ap; };
/** "9:30" */
export const fmtTimeShort = (min: number): string => timeParts(min).hm;
/** "10 AM" */
export const fmtHour = (h: number): string => { const p = timeParts(h * 60); return p.h + ' ' + p.ap; };

/** "9:30–10:15 AM" or "11:30 AM–12:15 PM" (shares the meridiem when it can). */
export function fmtRange(a: number, b: number): string {
  const pa = timeParts(a);
  const pb = timeParts(b);
  return pa.ap === pb.ap ? pa.hm + '–' + pb.hm + ' ' + pb.ap : pa.hm + ' ' + pa.ap + '–' + pb.hm + ' ' + pb.ap;
}

/** Whole dollars from cents, "$1,005" (negative values never occur). */
export function fmtMoney(cents: number): string {
  const dollars = Math.round((cents || 0) / 100);
  return '$' + String(dollars).replace(/\B(?=(\d{3})+(?!\d))/g, ',');
}

/** "Dec 19, 9:31 AM" from 'YYYY-MM-DDTHH:mm'. */
export function fmtDTShort(s: string): string {
  const [d, t] = s.split('T');
  const [hh, mm] = t.split(':').map(Number);
  return fmtMD(d) + ', ' + fmtTime(hh * 60 + mm);
}

/** "1 visit" / "3 visits" */
export const plural = (n: number, one: string, many?: string): string => n + ' ' + (n === 1 ? one : (many ?? one + 's'));

/** "6.3%" */
export const fmtPct = (x: number): string => (Math.round(x * 1000) / 10).toFixed(1) + '%';
