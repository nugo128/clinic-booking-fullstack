import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { DoctorDto, MetaDto, ServiceDto } from './api-types';
import { ClinicApi } from './clinic-api';
import { ClinicClock } from './clinic-clock';

/** Reference data (doctors, services) and the clinic clock, loaded once per session. */
@Injectable({ providedIn: 'root' })
export class MetaStore {
  private readonly api = inject(ClinicApi);
  private readonly clock = inject(ClinicClock);
  private readonly meta = signal<MetaDto | null>(null);
  private loading: Promise<MetaDto> | null = null;

  readonly loaded = computed(() => this.meta() !== null);
  readonly doctors = computed<DoctorDto[]>(() => this.meta()?.doctors ?? []);
  readonly services = computed<ServiceDto[]>(() => this.meta()?.services ?? []);
  readonly timeZone = computed(() => this.meta()?.timeZone ?? 'UTC');

  load(force = false): Promise<MetaDto> {
    if (this.meta() && !force) return Promise.resolve(this.meta()!);
    this.loading ??= firstValueFrom(this.api.meta()).then((m) => {
      this.meta.set(m);
      this.clock.sync(m.today, m.nowMin);
      return m;
    }).finally(() => { this.loading = null; });
    return this.loading;
  }

  clear(): void { this.meta.set(null); }

  doctor(id: string): DoctorDto | undefined { return this.doctors().find((d) => d.id === id); }
  service(id: string): ServiceDto | undefined { return this.services().find((s) => s.id === id); }
}
