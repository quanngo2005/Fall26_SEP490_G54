import { Component, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, map, of, switchMap } from 'rxjs';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { ServiceHistory, WorkActivity, WorkDetail } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { StatusBadgeComponent } from '../../shared/ui';

const FIRST_SERVICES = 3;

type Loaded<T> = T | 'loading' | 'error';

/** What the bank has done for this customer, then the log of the work. Both reload whenever the work does. */
@Component({
  selector: 'app-work-history',
  imports: [StatusBadgeComponent],
  templateUrl: './work-history.component.html',
  styleUrls: ['./work-panel.scss', './work-history.component.scss'],
})
export class WorkHistoryComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);

  readonly work = input.required<WorkDetail>();
  /** Opens another work of the same customer. */
  readonly openWork = output<string>();

  protected readonly activities = signal<Loaded<WorkActivity[]>>('loading');
  protected readonly history = signal<Loaded<ServiceHistory>>('loading');
  protected readonly showAll = signal(false);

  protected readonly log = computed(() => {
    const list = this.activities();
    return typeof list === 'string' ? [] : list;
  });
  protected readonly used = computed(() => {
    const history = this.history();
    return typeof history === 'string'
      ? []
      : history.items.filter((item) => this.isUsed(item) && item.workId !== this.work().id);
  });
  protected readonly visible = computed(() =>
    this.showAll() ? this.used() : this.used().slice(0, FIRST_SERVICES),
  );
  protected readonly noCif = computed(() => {
    const history = this.history();
    return typeof history !== 'string' && history.unavailableReason === 'NO_CIF';
  });

  constructor() {
    super();
    const work = toObservable(this.work);
    work
      .pipe(
        switchMap(({ id }) =>
          this.works.activities(id).pipe(
            map((list): Loaded<WorkActivity[]> => list),
            catchError(() => of('error' as const)),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((list) => this.activities.set(list));
    work
      .pipe(
        switchMap(({ id }) =>
          this.works.serviceHistory(id).pipe(
            map((history): Loaded<ServiceHistory> => history),
            catchError(() => of('error' as const)),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((history) => this.history.set(history));
  }

  /** The list shows what the customer really uses, so works that ended without a sale stay out. */
  private isUsed(item: ServiceHistory['items'][number]): boolean {
    return (
      item.outcome === 'SUCCESS' ||
      (!item.outcome && (item.status === 'DONE' || item.status === 'VERIFIED'))
    );
  }
}
