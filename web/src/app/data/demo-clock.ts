// Demo-mode wall clock. `?now=YYYY-MM-DDTHH:mm` pins the start time (the clock keeps running from there),
// like the API's Clinic:FixedNow; used by the e2e tests and screenshots.
export function parseNowParam(search: string): Date | null {
  const v = new URLSearchParams(search).get('now');
  const m = v ? /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})$/.exec(v) : null;
  if (!m) return null;
  const d = new Date(+m[1], +m[2] - 1, +m[3], +m[4], +m[5], 0, 0);
  return d.getMonth() === +m[2] - 1 && d.getDate() === +m[3] && +m[4] < 24 && +m[5] < 60 ? d : null;
}

const KEY = 'clinic-fullstack:now';

/**
 * Read once at module load: the router rewrites the URL to '#/…' on start-up and drops '?now='.
 * Kept for the tab's lifetime (sessionStorage) so a reload stays on the same pinned day.
 */
const INITIAL_SEARCH = (() => {
  if (typeof location === 'undefined') return '';
  try {
    if (parseNowParam(location.search)) sessionStorage.setItem(KEY, location.search);
    return sessionStorage.getItem(KEY) ?? location.search;
  } catch {
    return location.search;
  }
})();

/** True when the clock is pinned with ?now= (tests, screenshots): the demo then behaves deterministically. */
export function isClockPinned(search: string = INITIAL_SEARCH): boolean {
  return parseNowParam(search) !== null;
}

export function demoClock(search: string = INITIAL_SEARCH): () => Date {
  const pinned = parseNowParam(search);
  if (!pinned) return () => new Date();
  const offset = pinned.getTime() - Date.now();
  return () => new Date(Date.now() + offset);
}
