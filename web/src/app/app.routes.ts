import { Routes } from '@angular/router';
import { authGuard, guestGuard, roleGuard } from './core/guards';
import { Shell } from './features/shell/shell';

export const routes: Routes = [
  { path: 'login', canActivate: [guestGuard], title: 'Sign in · Linden Street Clinic', loadComponent: () => import('./features/login/login-page').then((m) => m.LoginPage) },
  {
    path: '', component: Shell, canActivate: [authGuard], canActivateChild: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'today' },
      { path: 'today', title: 'Today · Linden Street Clinic', loadComponent: () => import('./features/today/today-page').then((m) => m.TodayPage) },
      { path: 'clients', title: 'Clients · Linden Street Clinic', loadComponent: () => import('./features/clients/clients-page').then((m) => m.ClientsPage) },
      { path: 'clients/:id', title: 'Client · Linden Street Clinic', loadComponent: () => import('./features/clients/clients-page').then((m) => m.ClientsPage) },
      { path: 'reminders', title: 'Reminders · Linden Street Clinic', canActivate: [roleGuard], data: { roles: ['FrontDesk', 'Admin'] }, loadComponent: () => import('./features/reminders/reminders-page').then((m) => m.RemindersPage) },
      { path: 'stats', title: 'Stats · Linden Street Clinic', canActivate: [roleGuard], data: { roles: ['FrontDesk', 'Admin'] }, loadComponent: () => import('./features/stats/stats-page').then((m) => m.StatsPage) },
      { path: 'audit', title: 'Audit log · Linden Street Clinic', canActivate: [roleGuard], data: { roles: ['Admin'] }, loadComponent: () => import('./features/audit/audit-page').then((m) => m.AuditPage) }
    ]
  },
  { path: '**', redirectTo: 'today' }
];
