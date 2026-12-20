// Weekly KPIs and chart series money in cents.
import { SERVICES, Status } from './constants';
import { addDays, weekdayIdx } from './dates';

export interface StatsAppointment { date: string; start: number; serviceId: string; priceCents: number; status: Status }

export interface WeekStats {
  from: string; to: string;
  bookings: number; cancellations: number;
  noShows: number; doneCount: number;
  /** no_show / (done + no_show); null when there is nothing to count ("—"). */
  noShowRate: number | null;
  revenueDoneCents: number; revenueProjectedCents: number;
  days: { date: string; count: number }[];
  hours: { hour: number; count: number }[];
  services: { id: string; name: string; doneCents: number; projectedCents: number }[];
}

/** Monday–Sunday week containing today ('this') or today − 7 ('last'). */
export function weekRange(today: string, which: 'this' | 'last'): { from: string; to: string } {
  const base = which === 'last' ? addDays(today, -7) : today;
  const mon = addDays(base, -((weekdayIdx(base) + 6) % 7));
  return { from: mon, to: addDays(mon, 6) };
}

export function computeStats(all: readonly StatsAppointment[], range: { from: string; to: string }): WeekStats {
  const week = all.filter((a) => a.date >= range.from && a.date <= range.to);
  const live = week.filter((a) => a.status !== 'cancelled');
  const done = week.filter((a) => a.status === 'done');
  const noShow = week.filter((a) => a.status === 'no_show');
  const projected = week.filter((a) => a.status === 'done' || a.status === 'checked_in' || a.status === 'confirmed');
  const sum = (xs: StatsAppointment[]) => xs.reduce((t, a) => t + a.priceCents, 0);
  const days = Array.from({ length: 7 }, (_, i) => {
    const date = addDays(range.from, i);
    return { date, count: live.filter((a) => a.date === date).length };
  });
  const hours = Array.from({ length: 10 }, (_, i) => {
    const hour = 8 + i;
    return { hour, count: live.filter((a) => Math.floor(a.start / 60) === hour).length };
  });
  const services = SERVICES.map((s) => ({
    id: s.id, name: s.name,
    doneCents: sum(done.filter((a) => a.serviceId === s.id)),
    projectedCents: sum(projected.filter((a) => a.serviceId === s.id))
  })).filter((x) => x.projectedCents > 0)
    .sort((a, b) => b.projectedCents - a.projectedCents || (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));
  const denom = done.length + noShow.length;
  return {
    from: range.from, to: range.to,
    bookings: live.length, cancellations: week.length - live.length,
    noShows: noShow.length, doneCount: done.length,
    noShowRate: denom ? noShow.length / denom : null,
    revenueDoneCents: sum(done), revenueProjectedCents: sum(projected),
    days, hours, services
  };
}
