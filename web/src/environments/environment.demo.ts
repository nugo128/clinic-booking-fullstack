// GitHub Pages build (`ng build -c demo`): no server, the in-browser fake back end answers every call.
export const environment = {
  mode: 'demo' as 'api' | 'demo',
  apiBase: '/api'
};
