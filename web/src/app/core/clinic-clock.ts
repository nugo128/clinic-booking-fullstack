import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { dtStr } from '../domain/dates';

/**
 * The clinic's "now" as the server sees it (clinic time zone, or the demo's ?now= clock), advanced locally.
 * Synced from GET /api/meta; re-ticks every 30 s so the now-line and "has started" checks stay current.
 */
@Injectable({ providedIn: 'root' })
export class ClinicClock {
  private offsetMs = 0;
  private readonly tick = signal(0);

  constructor() {
    const id = setInterval(() => this.tick.update((n) => n + 1), 30_000);
    inject(DestroyRef).onDestroy(() => clearInterval(id));
  }

  /** Align with the server: its clinic-local today + minutes at this moment. */
  sync(today: string, nowMin: number): void {
    const [y, m, d] = today.split('-').map(Number);
    const serverNow = new Date(y, m - 1, d, Math.floor(nowMin / 60), nowMin % 60, new Date().getSeconds()).getTime();
    this.offsetMs = serverNow - Date.now();
    this.tick.update((n) => n + 1);
  }

  private readonly now = computed(() => {
    this.tick();
    return new Date(Date.now() + this.offsetMs);
  });

  readonly today = computed(() => {
    const d = this.now();
    return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
  });
  readonly nowMin = computed(() => { const d = this.now(); return d.getHours() * 60 + d.getMinutes(); });
  readonly stamp = computed(() => dtStr(this.today(), this.nowMin()));

  /** Force a re-read (e.g. after the tab was hidden for a while). */
  refresh(): void { this.tick.update((n) => n + 1); }
}
