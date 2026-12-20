// In-browser "database" for demo mode: seeded from the shared generator, persisted to localStorage.
import { Role } from '../core/api-types';
import { Status } from '../domain/constants';
import { generateSampleData } from '../domain/generator';

export interface DemoUser { id: string; email: string; displayName: string; role: Role; doctorId: string | null }

/** Demo-only accounts (README + login page). Password for all: Demo123! — never a real credential. */
export const DEMO_PASSWORD = 'Demo123!';
export const DEMO_USERS: readonly DemoUser[] = [
  { id: 'u-frontdesk', email: 'frontdesk@linden.demo', displayName: 'Front desk', role: 'FrontDesk', doctorId: null },
  { id: 'u-okafor', email: 'dr.okafor@linden.demo', displayName: 'Dr. Maya Okafor', role: 'Doctor', doctorId: 'd1' },
  { id: 'u-reyes', email: 'dr.reyes@linden.demo', displayName: 'Dr. Daniel Reyes', role: 'Doctor', doctorId: 'd2' },
  { id: 'u-lindqvist', email: 'dr.lindqvist@linden.demo', displayName: 'Dr. Hannah Lindqvist', role: 'Doctor', doctorId: 'd3' },
  { id: 'u-brooks', email: 'dr.brooks@linden.demo', displayName: 'Dr. Samuel Brooks', role: 'Doctor', doctorId: 'd4' },
  { id: 'u-admin', email: 'admin@linden.demo', displayName: 'Clinic admin', role: 'Admin', doctorId: null }
];

export interface DbClient { id: number; firstName: string; lastName: string; phone: string; email: string; birthYear: number | null; createdAt: string }
export interface DbAppointment {
  id: number; clientId: number; doctorId: string; serviceId: string; date: string; start: number; duration: number;
  priceCents: number; status: Status; notes: string; arrivedAt: number | null; version: number;
  createdAt: string; updatedAt: string; createdBy: string; updatedBy: string;
}
export interface DbReminder {
  id: number; appointmentId: number; status: 'pending' | 'sent' | 'failed';
  /** Next try (clinic-local 'YYYY-MM-DDTHH:mm'); moves forward on a transient failure. */
  scheduledAt: string; attempts: number;
  sentAt: string | null; attemptedAt: string | null; error: string | null; messageText: string | null;
}
export interface DbAudit {
  id: number; at: string; actorEmail: string; actorRole: Role | 'System'; action: string;
  entityType: string; entityId: string | null; summary: string;
  changes: Record<string, { from: string | null; to: string | null }> | null;
}
export interface Db {
  version: 1; anchorDate: string;
  clients: DbClient[]; appointments: DbAppointment[]; reminders: DbReminder[]; audit: DbAudit[];
  next: { client: number; appointment: number; reminder: number; audit: number };
}

export interface KeyValueStore { get(key: string): string | null; set(key: string, value: string): void; remove(key: string): void }

export const DB_KEY = 'clinic-fullstack-demo:v1';

/** localStorage wrapper that never throws (private mode, blocked storage). */
export const browserStore: KeyValueStore = {
  get: (k) => { try { return localStorage.getItem(k); } catch { return null; } },
  set: (k, v) => { try { localStorage.setItem(k, v); } catch { /* not saved */ } },
  remove: (k) => { try { localStorage.removeItem(k); } catch { /* ignore */ } }
};

export function seedDb(today: string, nowMin: number, atIso: string): Db {
  const g = generateSampleData(today, nowMin);
  const appointments: DbAppointment[] = g.appointments.map((a) => ({
    ...a, version: 1, createdBy: 'frontdesk@linden.demo', updatedBy: 'frontdesk@linden.demo'
  }));
  const reminders: DbReminder[] = g.reminders.map((r) => ({ ...r }));
  const audit: DbAudit[] = [{
    id: 1, at: atIso, actorEmail: 'system', actorRole: 'System', action: 'demo.seeded', entityType: 'demo', entityId: null,
    summary: `Sample data generated: ${g.clients.length} clients, ${appointments.length} appointments, ${reminders.length} reminders`, changes: null
  }];
  return {
    version: 1, anchorDate: today, clients: g.clients, appointments, reminders, audit,
    next: { client: g.clients.length + 1, appointment: appointments.length + 1, reminder: reminders.length + 1, audit: 2 }
  };
}

/** Saved data is reused only when it parses, has the right version and was seeded for today. */
export function loadDb(store: KeyValueStore, today: string): Db | null {
  const raw = store.get(DB_KEY);
  if (!raw) return null;
  try {
    const db = JSON.parse(raw) as Db;
    const ok = db && db.version === 1 && db.anchorDate === today && Array.isArray(db.clients) && Array.isArray(db.appointments) &&
      Array.isArray(db.reminders) && Array.isArray(db.audit) && db.next && typeof db.next.appointment === 'number';
    return ok ? db : null;
  } catch {
    return null;
  }
}
