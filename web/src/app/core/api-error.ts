import { ProblemDetails } from './api-types';

/** The one error type the UI sees, whichever ClinicApi implementation produced it. */
export class ApiError extends Error {
  constructor(readonly status: number, readonly problem: ProblemDetails) {
    super(problem.detail ?? problem.title);
    this.name = 'ApiError';
  }

  /** Field errors in display order: [{field, message}]. */
  fieldErrors(): { field: string; message: string }[] {
    const out: { field: string; message: string }[] = [];
    for (const [field, msgs] of Object.entries(this.problem.errors ?? {})) for (const message of msgs) out.push({ field, message });
    return out;
  }

  static is(e: unknown): e is ApiError {
    return e instanceof ApiError;
  }
}

/** Human message for any thrown value (never shows raw technical text for 5xx). */
export function errorMessage(e: unknown): string {
  if (ApiError.is(e)) {
    if (e.status >= 500 || e.status === 0) return 'Something went wrong on our side. Try again in a moment.';
    const first = e.fieldErrors()[0];
    return first ? first.message : e.message;
  }
  return 'Something went wrong. Try again in a moment.';
}
