import { computed, Injectable, signal } from '@angular/core';
import { Role, UserDto } from './api-types';

const KEY = 'clinic-fullstack:session';

interface Stored { token: string; expiresAt: string; user: UserDto }

/**
 * Who is signed in. The token lives in sessionStorage (closing the tab signs out); no other dependencies,
 * so the API clients can read it without a DI cycle.
 */
@Injectable({ providedIn: 'root' })
export class Session {
  private readonly state = signal<Stored | null>(read());
  /** Shown on the login page after a forced sign-out ("Your session expired…"). */
  readonly notice = signal<string | null>(null);

  readonly user = computed(() => this.state()?.user ?? null);
  readonly token = computed(() => this.state()?.token ?? null);
  readonly role = computed<Role | null>(() => this.state()?.user.role ?? null);
  readonly isAuthenticated = computed(() => {
    const s = this.state();
    return !!s && Date.parse(s.expiresAt) > Date.now();
  });

  start(token: string, expiresAt: string, user: UserDto): void {
    const s: Stored = { token, expiresAt, user };
    this.state.set(s);
    this.notice.set(null);
    try { sessionStorage.setItem(KEY, JSON.stringify(s)); } catch { /* storage blocked: session lasts until reload */ }
  }

  end(notice: string | null = null): void {
    this.state.set(null);
    this.notice.set(notice);
    try { sessionStorage.removeItem(KEY); } catch { /* ignore */ }
  }

  /** A 401 from the API: drop the session and tell the user why. */
  expire(): void {
    if (this.state()) this.end('Your session expired. Sign in again.');
  }

  hasRole(...roles: Role[]): boolean {
    const r = this.role();
    return r !== null && roles.includes(r);
  }
}

function read(): Stored | null {
  try {
    const raw = sessionStorage.getItem(KEY);
    if (!raw) return null;
    const s = JSON.parse(raw) as Stored;
    return s && typeof s.token === 'string' && s.user && Date.parse(s.expiresAt) > Date.now() ? s : null;
  } catch {
    return null;
  }
}
