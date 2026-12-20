import { inject, Injectable } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ClinicApi } from './clinic-api';
import { MetaStore } from './meta-store';
import { Session } from './session';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly api = inject(ClinicApi);
  private readonly session = inject(Session);
  private readonly meta = inject(MetaStore);
  private readonly router = inject(Router);

  async login(email: string, password: string, returnUrl?: string | null): Promise<void> {
    const res = await firstValueFrom(this.api.login({ email, password }));
    this.session.start(res.accessToken, res.expiresAt, res.user);
    await this.meta.load(true);
    const target = returnUrl && returnUrl.startsWith('/') && !returnUrl.startsWith('/login') ? returnUrl : '/today';
    await this.router.navigateByUrl(target);
  }

  async logout(): Promise<void> {
    this.session.end();
    this.meta.clear();
    await this.router.navigateByUrl('/login');
  }
}
