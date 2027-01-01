import { Component, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, map, of, switchMap } from 'rxjs';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { ServiceHistory } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { StatusBadgeComponent } from '../../shared/ui';

const FIRST_SERVICES = 3;

/** The services the customer of a work already uses. */
@Component({
  selector: 'app-customer-services',
  imports: [StatusBadgeComponent],
  templateUrl: './customer-services.component.html',
  styleUrls: ['./work-panel.scss', './work-history.component.scss'],
})
export class CustomerServicesComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);

  /** Loaded again for every new value. */
  readonly work = input.required<{ readonly id: string }>();
  /** Opens another work of the same customer. */
  readonly openWork = output<string>();

  protected readonly history = signal<ServiceHistory | 'loading' | 'error'>('loading');
  protected readonly showAll = signal(false);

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
    toObservable(this.work)
      .pipe(
        switchMap(({ id }) =>
          this.works.serviceHistory(id).pipe(
            map((history): ServiceHistory | 'error' => history),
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
