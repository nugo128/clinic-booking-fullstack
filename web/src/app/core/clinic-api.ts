// The HTTP service layer behind one interface. Two implementations:
//  - HttpClinicApi: the real ASP.NET Core API (see docs/ARCHITECTURE.md)
//  - DemoClinicApi: an in-browser fake back end for the GitHub Pages demo (same DTOs, same ProblemDetails)
// Components and stores only ever inject ClinicApi.
import { Observable } from 'rxjs';
import {
  AppointmentDto, AuditEntryDto, AuditQuery, AvailabilityDto, ChangeStatusRequest, ClientDetailDto, ClientSummaryDto,
  CreateAppointmentRequest, LoginRequest, LoginResponse, MetaDto, Paged, ReminderCountsDto, ReminderDto, ReminderFilter,
  UpdateAppointmentRequest, UserDto, WeekStatsDto
} from './api-types';

export abstract class ClinicApi {
  /** 'api' talks to the .NET back end; 'demo' runs entirely in the browser. */
  abstract readonly mode: 'api' | 'demo';

  abstract login(req: LoginRequest): Observable<LoginResponse>;
  abstract me(): Observable<UserDto>;
  abstract meta(): Observable<MetaDto>;

  abstract appointments(date: string, doctorId?: string | null): Observable<AppointmentDto[]>;
  abstract appointment(id: number): Observable<AppointmentDto>;
  abstract createAppointment(req: CreateAppointmentRequest): Observable<AppointmentDto>;
  abstract updateAppointment(id: number, req: UpdateAppointmentRequest): Observable<AppointmentDto>;
  abstract changeStatus(id: number, req: ChangeStatusRequest): Observable<AppointmentDto>;
  abstract availability(doctorId: string, date: string, serviceId: string, excludeId?: number | null): Observable<AvailabilityDto>;

  abstract clients(q: string, page: number, pageSize: number): Observable<Paged<ClientSummaryDto>>;
  abstract client(id: number): Observable<ClientDetailDto>;

  abstract reminders(status: ReminderFilter, page: number, pageSize: number): Observable<Paged<ReminderDto>>;
  abstract reminderCounts(): Observable<ReminderCountsDto>;
  abstract sendReminder(id: number): Observable<ReminderDto>;

  abstract weekStats(start: string): Observable<WeekStatsDto>;
  abstract audit(query: AuditQuery): Observable<Paged<AuditEntryDto>>;
  abstract resetDemo(): Observable<void>;
}
