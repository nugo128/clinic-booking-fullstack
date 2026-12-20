import { Injectable, signal } from '@angular/core';

/** Bumped after every successful write so open pages re-fetch (the server is the source of truth). */
@Injectable({ providedIn: 'root' })
export class DataEvents {
  readonly version = signal(0);
  changed(): void { this.version.update((v) => v + 1); }
}
