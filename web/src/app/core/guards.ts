import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { Role } from './api-types';
import { Session } from './session';

/** Signed-in users only; everyone else goes to /login (remembering where they were going). */
export const authGuard: CanActivateFn = (_route, state) => {
  const session = inject(Session);
  if (session.isAuthenticated()) return true;
  return inject(Router).createUrlTree(['/login'], { queryParams: state.url && state.url !== '/' ? { returnUrl: state.url } : {} });
};

/** Route data `roles` limits a page to those roles; others land on Today. */
export const roleGuard: CanActivateFn = (route) => {
  const roles = (route.data['roles'] ?? []) as Role[];
  const session = inject(Session);
  if (!session.isAuthenticated()) return inject(Router).createUrlTree(['/login']);
  return roles.length === 0 || session.hasRole(...roles) ? true : inject(Router).createUrlTree(['/today']);
};

/** The login page is pointless when already signed in. */
export const guestGuard: CanActivateFn = () =>
  inject(Session).isAuthenticated() ? inject(Router).createUrlTree(['/today']) : true;
