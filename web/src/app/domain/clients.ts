// Client names, phone normalisation and search matching.

export interface ClientLike { id: number; firstName: string; lastName: string; phone: string }

export const clientName = (c: { firstName: string; lastName: string } | null | undefined): string =>
  c ? c.firstName + ' ' + c.lastName : 'Unknown client';

/** Lower-case, trimmed, accents removed (NFD), for search. */
export const normalize = (s: unknown): string =>
  String(s ?? '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();

export const digitsOnly = (s: unknown): string => String(s ?? '').replace(/\D/g, '');

/** The 10 digits of a US phone (a leading country code 1 is dropped), or null. */
export function normPhone(s: unknown): string | null {
  let d = digitsOnly(s);
  if (d.length === 11 && d[0] === '1') d = d.slice(1);
  return d.length === 10 ? d : null;
}

/** (415) 555-0142 */
export const formatPhone = (digits: string): string => '(' + digits.slice(0, 3) + ') ' + digits.slice(3, 6) + '-' + digits.slice(6);

/** Name match (first, last or "first last"; case and accents ignored) or 3+ phone digits. */
export function clientMatches(c: ClientLike, q: string): boolean {
  const nq = normalize(q).replace(/\s+/g, ' ');
  if (!nq) return true;
  const f = normalize(c.firstName);
  const l = normalize(c.lastName);
  if (f.includes(nq) || l.includes(nq) || (f + ' ' + l).includes(nq)) return true;
  const dq = digitsOnly(q);
  return dq.length >= 3 && digitsOnly(c.phone).includes(dq);
}

/** Sort by last name, then first name, ignoring case and accents. */
export const compareClients = (a: ClientLike, b: ClientLike): number =>
  a.lastName.localeCompare(b.lastName, 'en', { sensitivity: 'base' }) || a.firstName.localeCompare(b.firstName, 'en', { sensitivity: 'base' });
