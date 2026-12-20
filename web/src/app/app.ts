import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ThemeService } from './core/theme.service';
import { ToastHost } from './shared/ui/toast-host';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, ToastHost],
  template: `<router-outlet /><app-toast-host />`,
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class App {
  // Instantiated at start-up so the saved theme applies before the first paint of a page.
  protected readonly theme = inject(ThemeService);
}
