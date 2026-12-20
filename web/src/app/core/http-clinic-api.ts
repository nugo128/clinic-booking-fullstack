import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import {
  AppointmentDto, AuditEntryDto, AuditQuery, AvailabilityDto, ChangeStatusRequest, ClientDetailDto, ClientSummaryDto,
  CreateAppointmentRequest, LoginRequest, LoginResponse, MetaDto, Paged, ReminderCountsDto, ReminderDto, ReminderFilter,
  UpdateAppointmentRequest, UserDto, WeekStatsDto
} from './api-types';
import { ClinicApi } from './clinic-api';

/** ClinicApi over HTTP. Auth header and error mapping live in the interceptors (core/http-interceptors.ts). */
@Injectable()
export class HttpClinicApi extends ClinicApi {
  readonly mode = 'api' as const;
  private readonly http = inject(HttpClient);
  private readonly base = environment.apiBase;

  private params(o: Record<string, string | number | null | undefined>): HttpParams {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(o)) if (v !== null && v !== undefined && v !== '') p = p.set(k, String(v));
    return p;
  }

  login(req: LoginRequest): Observable<LoginResponse> { return this.http.post<LoginResponse>(`${this.base}/auth/login`, req); }
  me(): Observable<UserDto> { return this.http.get<UserDto>(`${this.base}/auth/me`); }
  meta(): Observable<MetaDto> { return this.http.get<MetaDto>(`${this.base}/meta`); }

  appointments(date: string, doctorId?: string | null): Observable<AppointmentDto[]> {
    return this.http.get<AppointmentDto[]>(`${this.base}/appointments`, { params: this.params({ date, doctorId }) });
  }
  appointment(id: number): Observable<AppointmentDto> { return this.http.get<AppointmentDto>(`${this.base}/appointments/${id}`); }
  createAppointment(req: CreateAppointmentRequest): Observable<AppointmentDto> { return this.http.post<AppointmentDto>(`${this.base}/appointments`, req); }
  updateAppointment(id: number, req: UpdateAppointmentRequest): Observable<AppointmentDto> { return this.http.put<AppointmentDto>(`${this.base}/appointments/${id}`, req); }
  changeStatus(id: number, req: ChangeStatusRequest): Observable<AppointmentDto> { return this.http.post<AppointmentDto>(`${this.base}/appointments/${id}/status`, req); }
  availability(doctorId: string, date: string, serviceId: string, excludeId?: number | null): Observable<AvailabilityDto> {
    return this.http.get<AvailabilityDto>(`${this.base}/availability`, { params: this.params({ doctorId, date, serviceId, excludeId }) });
  }

  clients(q: string, page: number, pageSize: number): Observable<Paged<ClientSummaryDto>> {
    return this.http.get<Paged<ClientSummaryDto>>(`${this.base}/clients`, { params: this.params({ q, page, pageSize }) });
  }
  client(id: number): Observable<ClientDetailDto> { return this.http.get<ClientDetailDto>(`${this.base}/clients/${id}`); }

  reminders(status: ReminderFilter, page: number, pageSize: number): Observable<Paged<ReminderDto>> {
    return this.http.get<Paged<ReminderDto>>(`${this.base}/reminders`, { params: this.params({ status, page, pageSize }) });
  }
  reminderCounts(): Observable<ReminderCountsDto> { return this.http.get<ReminderCountsDto>(`${this.base}/reminders/counts`); }
  sendReminder(id: number): Observable<ReminderDto> { return this.http.post<ReminderDto>(`${this.base}/reminders/${id}/send`, {}); }

  weekStats(start: string): Observable<WeekStatsDto> { return this.http.get<WeekStatsDto>(`${this.base}/stats/week`, { params: this.params({ start }) }); }
  audit(q: AuditQuery): Observable<Paged<AuditEntryDto>> {
    return this.http.get<Paged<AuditEntryDto>>(`${this.base}/audit`, { params: this.params({ ...q }) });
  }
  resetDemo(): Observable<void> { return this.http.post<unknown>(`${this.base}/admin/demo-reset`, {}).pipe(map(() => undefined)); }
}
