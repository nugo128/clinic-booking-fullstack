// Default build: talks to the ASP.NET Core API (same origin in Docker via nginx; `ng serve` proxies /api).
export const environment = {
  mode: 'api' as 'api' | 'demo',
  apiBase: '/api'
};
