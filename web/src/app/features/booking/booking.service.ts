import { Injectable, signal } from '@angular/core';
import { AppointmentDto } from '../../core/api-types';

export interface BookingRequest {
  /** Edit this appointment; omit for a new booking. */
  appointment?: AppointmentDto;
  prefill?: { doctorId?: string; date?: string; start?: string; clientId?: number; clientName?: string; newClient?: boolean };
  /** Element to focus when the dialog closes. */
  opener?: HTMLElement | null;
}

/** Opens the single booking dialog that lives in the shell. */
@Injectable({ providedIn: 'root' })
export class BookingService {
  readonly request = signal<BookingRequest | null>(null);
  open(req: BookingRequest = {}): void {
    this.request.set({ ...req, opener: req.opener ?? (document.activeElement as HTMLElement | null) });
  }
  close(): void { this.request.set(null); }
}
