import { Injectable, signal } from '@angular/core';

export interface Toast { id: number; message: string; error: boolean; action?: { label: string; run: () => void } }

/** Bottom toast (one at a time). 8 s, paused while hovered or focused. */
@Injectable({ providedIn: 'root' })
export class ToastService {
  readonly current = signal<Toast | null>(null);
  private seq = 0;
  private timer: ReturnType<typeof setTimeout> | null = null;
  private remaining = 0;
  private startedAt = 0;

  show(message: string, opts: { error?: boolean; action?: Toast['action']; ms?: number } = {}): void {
    this.current.set({ id: ++this.seq, message, error: !!opts.error, action: opts.action });
    this.remaining = opts.ms ?? (opts.action ? 8000 : 5000);
    this.resume();
  }

  error(message: string): void { this.show(message, { error: true }); }

  dismiss(): void {
    this.clearTimer();
    this.current.set(null);
  }

  pause(): void {
    if (!this.timer) return;
    this.clearTimer();
    this.remaining -= Date.now() - this.startedAt;
  }

  resume(): void {
    this.clearTimer();
    this.startedAt = Date.now();
    this.timer = setTimeout(() => this.dismiss(), Math.max(1500, this.remaining));
  }

  private clearTimer(): void {
    if (this.timer) clearTimeout(this.timer);
    this.timer = null;
  }
}
