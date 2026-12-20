// DTOs of the clinic API. Dates are 'YYYY-MM-DD', times 'HH:mm' (clinic-local wall time),
// reminder schedule fields 'YYYY-MM-DDTHH:mm' (clinic-local), audit `at` an ISO-8601 instant. Money in cents.
// Both ClinicApi implementations (HTTP and in-browser demo) return exactly these shapes.
import type { ReminderStatus, Status } from '../domain/constants';

export type { ReminderStatus, Status };
export type Role = 'FrontDesk' | 'Doctor' | 'Admin';

export interface UserDto { id: string; email: string; displayName: string; role: Role; doctorId: string | null }
export interface LoginRequest { email: string; password: string }
export interface LoginResponse { accessToken: string; expiresAt: string; user: UserDto }

export interface DoctorDto { id: string; name: string; shortName: string; specialty: string; serviceIds: string[] }
export interface ServiceDto { id: string; name: string; durationMin: number; priceCents: number }
export interface MetaDto {
  clinicName: string; timeZone: string;
  /** Clinic-local "now" when the response was built. */
  today: string; nowMin: number;
  doctors: DoctorDto[]; services: ServiceDto[];
}

export interface AppointmentDto {
  id: number; version: number;
  clientId: number; clientName: string; clientPhone: string;
  doctorId: string; serviceId: string;
  date: string; start: string; end: string; durationMin: number; priceCents: number;
  status: Status; notes: string; arrivedAt: string | null;
  /** Status changes this caller may make now (server-computed; overlaps are re-checked on the change). */
  allowedTransitions: Status[];
  mainAction: { to: Status; label: string } | null;
}

export interface NewClientRequest { firstName: string; lastName: string; phone: string }
export interface CreateAppointmentRequest {
  clientId: number | null; newClient: NewClientRequest | null;
  serviceId: string; doctorId: string; date: string; start: string; notes: string;
}
export interface UpdateAppointmentRequest { serviceId: string; doctorId: string; date: string; start: string; notes: string; version: number }
export interface ChangeStatusRequest { status: Status; version: number }

export interface SlotDto { start: string; busy: boolean; past: boolean }
export interface AvailabilityDto { date: string; doctorId: string; serviceId: string; open: string; close: string; slots: SlotDto[] }

export interface ClientSummaryDto {
  id: number; firstName: string; lastName: string; phone: string; email: string; birthYear: number | null;
  visits: number; lastVisit: string | null;
}
export interface ClientDetailDto {
  client: ClientSummaryDto;
  noShows: number; spendCents: number;
  lastVisit: { date: string; serviceName: string } | null;
  nextAppointment: AppointmentDto | null;
  upcoming: AppointmentDto[]; history: AppointmentDto[];
}

export interface ReminderDto {
  id: number; appointmentId: number;
  clientName: string; clientPhone: string;
  appointmentDate: string; appointmentStart: string; doctorShortName: string;
  status: ReminderStatus; scheduledAt: string; sentAt: string | null; attemptedAt: string | null;
  attempts: number; error: string | null; messageText: string;
  canSend: boolean; note: string | null;
}
export type ReminderFilter = 'pending' | 'failed' | 'sent' | 'all';
export interface ReminderCountsDto { pending: number; failed: number; sent: number; all: number }

export interface WeekStatsDto {
  from: string; to: string;
  bookings: number; cancellations: number; noShows: number; doneCount: number; noShowRate: number | null;
  revenueDoneCents: number; revenueProjectedCents: number;
  days: { date: string; count: number }[];
  hours: { hour: number; count: number }[];
  services: { id: string; name: string; doneCents: number; projectedCents: number }[];
}

export interface AuditEntryDto {
  id: number; at: string;
  actorEmail: string; actorRole: Role | 'System';
  action: string; entityType: string; entityId: string | null;
  summary: string;
  changes: Record<string, { from: string | null; to: string | null }> | null;
}
export interface AuditQuery { entityType?: string; entityId?: string; actor?: string; action?: string; page?: number; pageSize?: number }

export interface Paged<T> { items: T[]; page: number; pageSize: number; total: number }

/** RFC 9457 problem details as the API returns them. */
export interface ProblemDetails {
  type?: string; title: string; status: number; detail?: string; traceId?: string;
  /** Validation messages per DTO field (exact UI text). */
  errors?: Record<string, string[]>;
  /** Machine codes per field, parallel to `errors`. */
  codes?: Record<string, string[]>;
}
