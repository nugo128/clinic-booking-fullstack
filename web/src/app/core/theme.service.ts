import { Injectable, signal } from '@angular/core';

export type ThemeMode = 'system' | 'light' | 'dark';
const KEY = 'clinic-fullstack:theme';

/** System → Light → Dark, remembered; applied as :root[data-theme] (tokens use light-dark()). */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  readonly mode = signal<ThemeMode>(this.read());

  constructor() { this.apply(this.mode()); }

  cycle(): void {
    const next: ThemeMode = this.mode() === 'system' ? 'light' : this.mode() === 'light' ? 'dark' : 'system';
    this.mode.set(next);
    this.apply(next);
    try { localStorage.setItem(KEY, next); } catch { /* not remembered */ }
  }

  private apply(m: ThemeMode): void {
    if (m === 'system') document.documentElement.removeAttribute('data-theme');
    else document.documentElement.setAttribute('data-theme', m);
  }

  private read(): ThemeMode {
    try {
      const v = localStorage.getItem(KEY);
      return v === 'light' || v === 'dark' ? v : 'system';
    } catch {
      return 'system';
    }
  }
}
