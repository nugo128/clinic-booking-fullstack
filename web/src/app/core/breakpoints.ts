import { Injectable, Signal, signal } from '@angular/core';

function watch(query: string): Signal<boolean> {
  const mq = typeof matchMedia === 'function' ? matchMedia(query) : null;
  const s = signal(mq?.matches ?? true);
  mq?.addEventListener('change', (e) => s.set(e.matches));
  return s.asReadonly();
}

/** Layout breakpoints shared with the CSS: 640 (phone vs. grid), 1100 (desktop master-detail). */
@Injectable({ providedIn: 'root' })
export class Breakpoints {
  readonly wide = watch('(min-width: 640px)');
  readonly desk = watch('(min-width: 1100px)');
  /** Client detail pane is wide enough for the history table. */
  readonly xl = watch('(min-width: 1400px)');
}
