import { HttpInterceptorFn, HttpResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { tap } from 'rxjs';
import { environment } from '../../environments/environment';

const STORAGE_KEY = 'g54.businessDate';

/** Today as the API counts it: a demo is pinned to a day, production runs on the day of the computer. */
@Injectable({ providedIn: 'root' })
export class BusinessDateService {
  private readonly day = signal<string | null>(localStorage.getItem(STORAGE_KEY));
  /** The pinned day (yyyy-MM-dd) of the last answer; kept over a reload, so a screen starts on the right day. */
  readonly pinned = this.day.asReadonly();

  today(): Date {
    const day = this.pinned();
    return day ? new Date(`${day}T00:00:00`) : new Date();
  }

  /** What the API just sent: its pinned day, or nothing on the system clock. */
  pin(day: string | null): void {
    if (day === this.day()) {
      return;
    }
    this.day.set(day);
    if (day) {
      localStorage.setItem(STORAGE_KEY, day);
    } else {
      localStorage.removeItem(STORAGE_KEY);
    }
  }
}

export const businessDateInterceptor: HttpInterceptorFn = (request, next) => {
  const date = inject(BusinessDateService);
  return request.url.startsWith(environment.apiUrl)
    ? next(request).pipe(
        tap((event) => {
          if (event instanceof HttpResponse) {
            date.pin(event.headers.get('X-Business-Date'));
          }
        }),
      )
    : next(request);
};
