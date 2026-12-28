import { Signal, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { catchError, combineLatest, map, Observable, of, startWith, switchMap } from 'rxjs';
import { traceId } from '../sales-dashboard/sales-dashboard-display';

export type BlockLoad<T> =
  { kind: 'loading' } | { kind: 'ready'; data: T } | { kind: 'error'; trace: string | null };

/**
 * Loads one block on its own, so a failing block keeps its own error and retry while the rest of the page works.
 * A new key drops the answer still on its way; a null key waits.
 */
export function loadBlock<K, T>(
  key: Signal<K | null>,
  fetch: (key: K) => Observable<T>,
): { load: Signal<BlockLoad<T>>; retry: () => void } {
  const attempt = signal(0);
  const loading: BlockLoad<T> = { kind: 'loading' };
  const load = toSignal(
    combineLatest([toObservable(key), toObservable(attempt)]).pipe(
      switchMap(([value]) =>
        value === null
          ? of(loading)
          : fetch(value).pipe(
              map((data): BlockLoad<T> => ({ kind: 'ready', data })),
              catchError((error: unknown) =>
                of<BlockLoad<T>>({ kind: 'error', trace: traceId(error) }),
              ),
              startWith(loading),
            ),
      ),
    ),
    { initialValue: loading },
  );
  return { load, retry: () => attempt.update((count) => count + 1) };
}
