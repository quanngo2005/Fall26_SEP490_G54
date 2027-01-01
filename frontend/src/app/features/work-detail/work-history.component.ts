import { Component, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, map, of, switchMap } from 'rxjs';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkActivity, WorkDetail } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { CustomerServicesComponent } from './customer-services.component';

/** What the bank has done for this customer, then the log of the work. Both reload whenever the work does. */
@Component({
  selector: 'app-work-history',
  imports: [CustomerServicesComponent],
  templateUrl: './work-history.component.html',
  styleUrls: ['./work-panel.scss', './work-history.component.scss'],
})
export class WorkHistoryComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);

  readonly work = input.required<WorkDetail>();
  /** Opens another work of the same customer. */
  readonly openWork = output<string>();

  protected readonly activities = signal<WorkActivity[] | 'loading' | 'error'>('loading');

  protected readonly log = computed(() => {
    const list = this.activities();
    return typeof list === 'string' ? [] : list;
  });

  constructor() {
    super();
    toObservable(this.work)
      .pipe(
        switchMap(({ id }) =>
          this.works.activities(id).pipe(
            map((list): WorkActivity[] | 'loading' | 'error' => list),
            catchError(() => of('error' as const)),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((list) => this.activities.set(list));
  }
}
