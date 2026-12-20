import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, provideRouter, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiError, errorMessage } from './api-error';
import { UserDto } from './api-types';
import { authGuard, guestGuard, roleGuard } from './guards';
import { authInterceptor, errorInterceptor } from './http-interceptors';
import { Session } from './session';

const user = (role: UserDto['role']): UserDto => ({ id: 'u', email: 'x@linden.demo', displayName: 'X', role, doctorId: role === 'Doctor' ? 'd1' : null });
const inAnHour = () => new Date(Date.now() + 3_600_000).toISOString();

describe('Session', () => {
  beforeEach(() => { sessionStorage.clear(); TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] }); });

  it('starts, survives in sessionStorage and ends with a notice on expiry', () => {
    const s = TestBed.inject(Session);
    s.start('tok', inAnHour(), user('Admin'));
    expect(s.isAuthenticated()).toBe(true);
    expect(JSON.parse(sessionStorage.getItem('clinic-fullstack:session')!).token).toBe('tok');
    s.expire();
    expect(s.user()).toBeNull();
    expect(s.notice()).toBe('Your session expired. Sign in again.');
    expect(sessionStorage.getItem('clinic-fullstack:session')).toBeNull();
  });

  it('treats an expired token as signed out', () => {
    const s = TestBed.inject(Session);
    s.start('tok', new Date(Date.now() - 1000).toISOString(), user('Admin'));
    expect(s.isAuthenticated()).toBe(false);
  });
});

describe('guards', () => {
  let session: Session;
  let router: Router;
  const run = (guard: typeof authGuard, roles: string[] = [], url = '/stats') =>
    TestBed.runInInjectionContext(() => guard({ data: { roles } } as unknown as ActivatedRouteSnapshot, { url } as RouterStateSnapshot));

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideRouter([])] });
    session = TestBed.inject(Session);
    router = TestBed.inject(Router);
  });

  it('authGuard sends signed-out users to /login with a returnUrl', () => {
    const r = run(authGuard) as UrlTree;
    expect(router.serializeUrl(r)).toBe('/login?returnUrl=%2Fstats');
  });

  it('authGuard lets signed-in users through', () => {
    session.start('t', inAnHour(), user('FrontDesk'));
    expect(run(authGuard)).toBe(true);
  });

  it('roleGuard allows listed roles and sends others to Today', () => {
    session.start('t', inAnHour(), user('Doctor'));
    expect(router.serializeUrl(run(roleGuard, ['FrontDesk', 'Admin']) as UrlTree)).toBe('/today');
    session.start('t', inAnHour(), user('Admin'));
    expect(run(roleGuard, ['Admin'])).toBe(true);
  });

  it('guestGuard keeps signed-in users away from the login page', () => {
    expect(run(guestGuard)).toBe(true);
    session.start('t', inAnHour(), user('Admin'));
    expect(router.serializeUrl(run(guestGuard) as UrlTree)).toBe('/today');
  });
});

describe('HTTP interceptors', () => {
  let http: HttpClient;
  let ctrl: HttpTestingController;
  let session: Session;

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(withInterceptors([authInterceptor, errorInterceptor])), provideHttpClientTesting()]
    });
    http = TestBed.inject(HttpClient);
    ctrl = TestBed.inject(HttpTestingController);
    session = TestBed.inject(Session);
  });
  afterEach(() => ctrl.verify());

  it('adds the bearer token to API calls only', () => {
    session.start('abc', inAnHour(), user('FrontDesk'));
    http.get('/api/meta').subscribe();
    http.get('https://example.com/other').subscribe();
    expect(ctrl.expectOne('/api/meta').request.headers.get('Authorization')).toBe('Bearer abc');
    expect(ctrl.expectOne('https://example.com/other').request.headers.has('Authorization')).toBe(false);
  });

  it('maps ProblemDetails into ApiError with field errors', async () => {
    const p = firstValueFrom(http.post('/api/appointments', {}));
    ctrl.expectOne('/api/appointments').flush(
      { title: 'One or more validation errors occurred.', status: 400, errors: { start: ['This time has already passed.'] }, codes: { start: ['past'] } },
      { status: 400, statusText: 'Bad Request' });
    const e = await p.catch((x: unknown) => x) as ApiError;
    expect(e).toBeInstanceOf(ApiError);
    expect(e.fieldErrors()).toEqual([{ field: 'start', message: 'This time has already passed.' }]);
    expect(errorMessage(e)).toBe('This time has already passed.');
  });

  it('ends the session on 401 (but not for a failed sign-in)', async () => {
    session.start('abc', inAnHour(), user('FrontDesk'));
    const login = firstValueFrom(http.post('/api/auth/login', {})).catch(() => null);
    ctrl.expectOne('/api/auth/login').flush({ title: 'Unauthorized', status: 401 }, { status: 401, statusText: 'Unauthorized' });
    await login;
    expect(session.user()).not.toBeNull();
    const p = firstValueFrom(http.get('/api/meta')).catch(() => null);
    ctrl.expectOne('/api/meta').flush({ title: 'Unauthorized', status: 401 }, { status: 401, statusText: 'Unauthorized' });
    await p;
    expect(session.user()).toBeNull();
  });

  it('never shows server internals for 5xx', async () => {
    const p = firstValueFrom(http.get('/api/meta')).catch((x: unknown) => x);
    ctrl.expectOne('/api/meta').flush('stack trace…', { status: 500, statusText: 'Server Error' });
    expect(errorMessage(await p)).toBe('Something went wrong on our side. Try again in a moment.');
  });
});
