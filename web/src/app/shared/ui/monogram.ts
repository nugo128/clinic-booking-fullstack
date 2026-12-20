import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** Two-letter doctor monogram (decorative; the name is always next to it). */
@Component({
  selector: 'app-monogram',
  template: `<span [class]="'mono doc-' + (doctorId() ?? '')" aria-hidden="true">{{ letters() }}</span>`,
  host: { style: 'display:contents' },
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Monogram {
  readonly name = input.required<string>();
  /** Doctor id → avatar colour (--doc-d1…d4). */
  readonly doctorId = input<string | null>(null);
  protected readonly letters = computed(() => {
    const parts = this.name().replace(/^Dr\.\s*/, '').split(/\s+/);
    return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
  });
}
