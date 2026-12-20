import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { errorMessage } from '../../core/api-error';
import { AuthService } from '../../core/auth.service';
import { ClinicApi } from '../../core/clinic-api';
import { Session } from '../../core/session';
import { ThemeService } from '../../core/theme.service';
import { Icon, IconName } from '../../shared/ui/icon';

interface DemoAccount { email: string; role: string; who: string; can: string; icon: IconName }

/** Demo-only accounts; the password is printed on purpose (sample data, no real users). */
const ACCOUNTS: DemoAccount[] = [
  { email: 'frontdesk@linden.demo', role: 'Front desk', who: 'Books, moves and checks in patients', can: 'Schedule, clients, reminders, stats', icon: 'user' },
  { email: 'dr.okafor@linden.demo', role: 'Doctor', who: 'Dr. Maya Okafor, Family medicine', can: 'Own schedule only; check-in, done, no-show', icon: 'stethoscope' },
  { email: 'admin@linden.demo', role: 'Admin', who: 'Clinic manager', can: 'Everything, plus the audit log and data reset', icon: 'shield' }
];

@Component({
  selector: 'app-login-page',
  imports: [ReactiveFormsModule, Icon],
  templateUrl: './login-page.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class LoginPage {
  readonly returnUrl = input<string | null>(null);
  protected readonly session = inject(Session);
  protected readonly demo = inject(ClinicApi).mode === 'demo';
  protected readonly theme = inject(ThemeService);
  private readonly auth = inject(AuthService);
  protected readonly accounts = ACCOUNTS;
  protected readonly password = 'Demo123!';
  protected readonly busy = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly form = inject(NonNullableFormBuilder).group({ email: '', password: '' });

  protected async signIn(email = this.form.controls.email.value, password = this.form.controls.password.value, key = 'form'): Promise<void> {
    if (this.busy()) return;
    this.error.set(null);
    if (!email.trim() || !password) { this.error.set('Enter your email and password.'); return; }
    this.busy.set(key);
    try {
      await this.auth.login(email, password, this.returnUrl());
    } catch (e) {
      this.error.set(errorMessage(e));
      this.busy.set(null);
    }
  }
}
