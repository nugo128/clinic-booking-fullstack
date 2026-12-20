// Booking rules: validation with the exact user-facing messages, overlaps, status transitions.
// Pure: time arrives as ctx.today / ctx.nowMin. Mirrored 1:1 by api/src/Clinic.Domain/BookingRules.cs and
// checked against the same vectors in shared/rule-cases.json.
import { clientName, digitsOnly, normPhone } from './clients';
import { BLOCKING, DOC, hoursFor, NAME_MAX, NOTES_MAX, SLOT, Status, SVC } from './constants';
import { isDateStr, parseHm } from './dates';
import { fmtRange, fmtTime, fmtWeekday } from './format';

export interface RuleAppointment {
  id: number; clientId: number; doctorId: string; date: string; start: number; duration: number; status: Status;
}
export interface RuleClient { id: number; firstName: string; lastName: string; phone: string }
export interface RuleCtx { appointments: readonly RuleAppointment[]; clients: readonly RuleClient[]; today: string; nowMin: number }

export interface BookingDraft {
  id?: number | null;
  clientId?: number | null;
  newClient?: { firstName?: string | null; lastName?: string | null; phone?: string | null } | null;
  serviceId?: string | null;
  doctorId?: string | null;
  date?: string | null;
  /** 'HH:mm' */
  start?: string | null;
  notes?: string | null;
}

/** field = API/DTO property name; code = stable machine code; message = exact UI text. */
export interface RuleError { field: string; code: string; message: string }

export const isBlocking = (s: Status): boolean => BLOCKING.has(s);
export const apptEnd = (a: { start: number; duration: number }): number => a.start + a.duration;

/** Same doctor and date, both blocking, different ids, intersecting ranges (back-to-back is fine). */
export function overlaps(a: RuleAppointment, b: RuleAppointment): boolean {
  return a.doctorId === b.doctorId && a.date === b.date && isBlocking(a.status) && isBlocking(b.status) &&
    a.id !== b.id && a.start < b.start + b.duration && b.start < a.start + a.duration;
}

export const hasStarted = (a: { date: string; start: number }, today: string, nowMin: number): boolean =>
  a.date < today || (a.date === today && a.start <= nowMin);

export function findConflict(candidate: RuleAppointment, all: readonly RuleAppointment[]): RuleAppointment | null {
  for (const b of all) if (overlaps(candidate, b)) return b;
  return null;
}

/** Statuses whose doctor/date/time may change (cancelled too, so Restore can follow a move). */
const MOVABLE: ReadonlySet<Status> = new Set<Status>(['confirmed', 'cancelled']);
const NEW_ID = -1;

export function validateBooking(draft: BookingDraft, ctx: RuleCtx): RuleError[] {
  const errors: RuleError[] = [];
  const add = (field: string, code: string, message: string) => errors.push({ field, code, message });
  const original = draft.id != null ? ctx.appointments.find((a) => a.id === draft.id) ?? null : null;
  const isEdit = original !== null;

  if (!isEdit || draft.clientId != null || draft.newClient) {
    if (draft.newClient) {
      const first = (draft.newClient.firstName ?? '').trim();
      const last = (draft.newClient.lastName ?? '').trim();
      const phone = (draft.newClient.phone ?? '').trim();
      if (!first) add('firstName', 'required', 'Enter first name.');
      else if (first.length > NAME_MAX) add('firstName', 'too_long', 'Keep the first name under ' + NAME_MAX + ' characters.');
      if (!last) add('lastName', 'required', 'Enter last name.');
      else if (last.length > NAME_MAX) add('lastName', 'too_long', 'Keep the last name under ' + NAME_MAX + ' characters.');
      if (!phone) add('phone', 'required', 'Enter a phone number.');
      else {
        const digits = normPhone(phone);
        if (!digits) add('phone', 'invalid', 'Enter a valid 10-digit phone number.');
        else {
          const dup = ctx.clients.find((c) => digitsOnly(c.phone) === digits);
          if (dup) add('phone', 'duplicate', 'A client with this phone already exists: ' + clientName(dup) + '.');
        }
      }
    } else if (draft.clientId == null || !ctx.clients.some((c) => c.id === draft.clientId)) {
      add('clientId', 'required', 'Choose a client.');
    }
  }

  const svc = draft.serviceId ? SVC[draft.serviceId] ?? null : null;
  const doc = draft.doctorId ? DOC[draft.doctorId] ?? null : null;
  const date = isDateStr(draft.date) ? draft.date : null;
  const startRaw = parseHm(draft.start);
  const start = startRaw !== null && startRaw % SLOT === 0 ? startRaw : null;
  if (!svc) add('serviceId', 'required', 'Choose a service.');
  if (!doc) add('doctorId', 'required', 'Choose a doctor.');
  if (!date) add('date', 'required', 'Choose a date.');
  if (start === null) add('start', 'required', 'Choose a time.');

  if (svc && doc && !doc.serviceIds.includes(svc.id)) add('serviceId', 'not_offered', doc.name + " doesn't offer " + svc.name + '.');

  if (date && start !== null) {
    const { open, close } = hoursFor(date);
    const dur = svc ? svc.durationMin : SLOT;
    let timeOk = true;
    if (start < open) {
      add('start', 'outside_hours', 'Outside working hours (' + fmtTime(open) + '–' + fmtTime(close) + ' on ' + fmtWeekday(date) + ').');
      timeOk = false;
    } else if (start + dur > close) {
      add('start', 'after_close', 'Ends after closing time (' + fmtTime(close) + ').');
      timeOk = false;
    }
    const changedWhen = !original || original.date !== date || original.start !== start;
    const moved = original !== null && (changedWhen || (doc !== null && original.doctorId !== doc.id));
    if (original && moved && !MOVABLE.has(original.status)) {
      const field = original.date !== date ? 'date' : original.start !== start ? 'start' : 'doctorId';
      add(field, 'not_movable', 'Only confirmed appointments can be moved.');
      timeOk = false;
    }
    if (timeOk && changedWhen && (date < ctx.today || (date === ctx.today && start < ctx.nowMin))) {
      add('start', 'past', 'This time has already passed.');
      timeOk = false;
    }
    const status: Status = original ? original.status : 'confirmed';
    if (timeOk && svc && doc && isBlocking(status)) {
      const cand: RuleAppointment = { id: original ? original.id : NEW_ID, clientId: 0, doctorId: doc.id, date, start, duration: svc.durationMin, status };
      const hit = findConflict(cand, ctx.appointments);
      if (hit) {
        const who = ctx.clients.find((c) => c.id === hit.clientId);
        add('start', 'overlap', doc.name + ' is already booked ' + fmtRange(hit.start, apptEnd(hit)) + ' with ' + clientName(who) + '.');
      }
    }
  }
  if (draft.notes && draft.notes.length > NOTES_MAX) add('notes', 'too_long', 'Keep notes under ' + NOTES_MAX + ' characters.');
  return errors;
}

/** Allowed status changes; anything else is rejected. */
export const TRANSITIONS: Readonly<Record<Status, readonly Status[]>> = {
  confirmed: ['checked_in', 'done', 'no_show', 'cancelled'],
  checked_in: ['done', 'confirmed'],
  done: ['checked_in'],
  no_show: ['confirmed', 'checked_in'],
  cancelled: ['confirmed']
};

export type TransitionCode = 'not_allowed' | 'not_today' | 'not_started' | 'started' | 'overlap';
export interface TransitionResult { ok: boolean; code: TransitionCode | null; message: string | null }

export function canTransition(appt: RuleAppointment, to: Status, ctx: RuleCtx, checkOverlap = true): TransitionResult {
  const fail = (code: TransitionCode, message: string): TransitionResult => ({ ok: false, code, message });
  const from = appt.status;
  if (!TRANSITIONS[from]?.includes(to)) return fail('not_allowed', "That status change isn't allowed right now.");
  const isToday = appt.date === ctx.today;
  const started = hasStarted(appt, ctx.today, ctx.nowMin);
  if (from === 'confirmed' && to === 'checked_in' && !isToday) return fail('not_today', "Only today's appointments can be checked in.");
  if (from === 'confirmed' && (to === 'done' || to === 'no_show') && !started) return fail('not_started', "This appointment hasn't started yet.");
  if (from === 'no_show' && to === 'checked_in' && !isToday) return fail('not_today', "Only today's appointments can be checked in.");
  if (from === 'cancelled' && to === 'confirmed' && started) return fail('started', "Can't restore: this time has already passed.");
  if (checkOverlap && isBlocking(to) && !isBlocking(from)) {
    if (findConflict({ ...appt, status: to }, ctx.appointments)) {
      return fail('overlap', "Can't change status: " + (DOC[appt.doctorId]?.shortName ?? 'the doctor') + ' is already booked then.');
    }
  }
  return { ok: true, code: null, message: null };
}

/** Doctors may only record what happened in the room. */
export const DOCTOR_TARGETS: ReadonlySet<Status> = new Set<Status>(['checked_in', 'done', 'no_show']);

/** Targets allowed right now (overlaps ignored; the server re-checks them on the actual change). */
export function allowedTransitions(appt: RuleAppointment, ctx: RuleCtx, role: 'FrontDesk' | 'Doctor' | 'Admin' = 'FrontDesk'): Status[] {
  return TRANSITIONS[appt.status].filter((to) =>
    (role !== 'Doctor' || DOCTOR_TARGETS.has(to)) && canTransition(appt, to, ctx, false).ok);
}

export interface MainAction { to: Status; label: string }

/** One-click action: Check in (confirmed, today) or Done (checked in). */
export function mainActionFor(appt: { status: Status; date: string }, today: string): MainAction | null {
  if (appt.status === 'confirmed' && appt.date === today) return { to: 'checked_in', label: 'Check in' };
  if (appt.status === 'checked_in') return { to: 'done', label: 'Done' };
  return null;
}
