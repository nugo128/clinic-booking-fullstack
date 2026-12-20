import { ChangeDetectionStrategy, Component, computed, effect, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Role } from '../../core/api-types';
import { AuthService } from '../../core/auth.service';
import { ClinicApi } from '../../core/clinic-api';
import { MetaStore } from '../../core/meta-store';
import { Session } from '../../core/session';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';
import { BookingDialog } from '../booking/booking-dialog';
import { Icon, IconName } from '../../shared/ui/icon';
import { ROLE_LABEL } from '../../shared/roles';

interface NavItem { path: string; label: string; icon: IconName; roles: Role[] }

const NAV: NavItem[] = [
  { path: '/today', label: 'Today', icon: 'calendar', roles: ['FrontDesk', 'Doctor', 'Admin'] },
  { path: '/clients', label: 'Clients', icon: 'users', roles: ['FrontDesk', 'Doctor', 'Admin'] },
  { path: '/reminders', label: 'Reminders', icon: 'message', roles: ['FrontDesk', 'Admin'] },
  { path: '/stats', label: 'Stats', icon: 'chart', roles: ['FrontDesk', 'Admin'] },
  { path: '/audit', label: 'Audit log', icon: 'shield', roles: ['Admin'] }
];

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Icon, BookingDialog],
  templateUrl: './shell.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Shell {
  protected readonly session = inject(Session);
  protected readonly theme = inject(ThemeService);
  protected readonly meta = inject(MetaStore);
  protected readonly demo = inject(ClinicApi).mode === 'demo';
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);

  protected readonly nav = computed(() => NAV.filter((n) => n.roles.includes(this.session.role() ?? 'FrontDesk')));
  protected readonly roleLabel = computed(() => ROLE_LABEL[this.session.role() ?? 'FrontDesk']);
  protected readonly initials = computed(() => {
    const n = (this.session.user()?.displayName ?? '').replace(/^Dr\.\s*/, '').split(/\s+/).filter(Boolean);
    return n.length > 1 ? (n[0][0] + n[n.length - 1][0]).toUpperCase() : (n[0] ?? '?').slice(0, 2).toUpperCase();
  });
  protected readonly themeIcon = computed<IconName>(() => ({ system: 'monitor', light: 'sun', dark: 'moon' } as const)[this.theme.mode()]);
  protected readonly themeLabel = computed(() => ({ system: 'System', light: 'Light', dark: 'Dark' })[this.theme.mode()]);

  constructor() {
    this.meta.load().catch(() => this.toast.error("Couldn't load clinic settings. Reload the page."));
    // A 401 anywhere ends the session; send the user to sign in again.
    effect(() => {
      if (!this.session.user()) void this.router.navigateByUrl('/login');
    });
  }

  protected signOut(): void { void this.auth.logout(); }
}
