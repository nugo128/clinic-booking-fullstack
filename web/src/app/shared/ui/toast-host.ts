import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ToastService } from '../../core/toast.service';
import { Icon } from './icon';

/** Polite region for normal toasts, assertive for errors (both always in the DOM so screen readers pick them up). */
@Component({
  selector: 'app-toast-host',
  imports: [Icon],
  template: `
    <div class="toasts" role="status" aria-live="polite">
      @if (toast.current(); as t) {
        @if (!t.error) {
          <div class="toast" (mouseenter)="toast.pause()" (mouseleave)="toast.resume()" (focusin)="toast.pause()" (focusout)="toast.resume()">
            <span class="msg">{{ t.message }}</span>
            @if (t.action; as a) { <button type="button" (click)="a.run(); toast.dismiss()">{{ a.label }}</button> }
            <button type="button" class="x" aria-label="Dismiss" (click)="toast.dismiss()"><app-icon name="x" /></button>
          </div>
        }
      }
    </div>
    <div class="toasts" role="alert">
      @if (toast.current(); as t) {
        @if (t.error) {
          <div class="toast error" (mouseenter)="toast.pause()" (mouseleave)="toast.resume()">
            <span class="ico-err"><app-icon name="alert" /></span>
            <span class="msg">{{ t.message }}</span>
            <button type="button" class="x" aria-label="Dismiss" (click)="toast.dismiss()"><app-icon name="x" /></button>
          </div>
        }
      }
    </div>`,
  host: { style: 'display:contents' },
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ToastHost {
  protected readonly toast = inject(ToastService);
}
