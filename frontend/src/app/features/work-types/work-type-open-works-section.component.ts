import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import {
  Subject,
  catchError,
  distinctUntilChanged,
  merge,
  of,
  switchMap,
  takeUntil,
  map,
} from 'rxjs';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { OPEN_WORK_STATUSES, WorkListItem, WorkStatus } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { StatusBadgeComponent, StatusBadgeTone } from '../../shared/ui';

const OPEN_WORKS_PAGE_SIZE = 5;

/** Shows a compact paged list of open works belonging to the selected work type inside the detail drawer. */
@Component({
  selector: 'app-work-type-open-works-section',
  standalone: true,
  imports: [StatusBadgeComponent],
  templateUrl: './work-type-open-works-section.component.html',
  styleUrls: ['./work-type-open-works-section.component.scss'],
})
export class WorkTypeOpenWorksSectionComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly retryTrigger = new Subject<void>();
  private readonly resetMore = new Subject<void>();

  readonly workTypeId = input.required<string>();
  readonly openCount = input<number | null>(null);

  protected readonly items = signal<WorkListItem[]>([]);
  protected readonly totalCount = signal<number | null>(null);
  protected readonly page = signal(1);
  protected readonly loading = signal(false);
  protected readonly loadingMore = signal(false);
  protected readonly failed = signal(false);

  protected readonly remainingCount = computed(() =>
    Math.max(0, (this.totalCount() ?? 0) - this.items().length),
  );
  protected readonly displayCount = computed(() => this.totalCount() ?? this.openCount() ?? 0);

  private readonly source = computed(() => ({
    id: this.workTypeId(),
    count: this.openCount(),
  }));

  constructor() {
    super();
    const target$ = toObservable(this.source).pipe(
      distinctUntilChanged((a, b) => a.id === b.id && (a.count ?? 0) === (b.count ?? 0)),
    );

    merge(target$, this.retryTrigger.pipe(map(() => this.source())))
      .pipe(
        switchMap(({ id, count }) => {
          this.resetMore.next();
          this.loadingMore.set(false);
          this.items.set([]);
          this.page.set(1);
          this.failed.set(false);
          if (count === null || count <= 0) {
            this.totalCount.set(count === 0 ? 0 : null);
            this.loading.set(false);
            return of(null);
          }
          this.totalCount.set(count);
          this.loading.set(true);
          return this.works
            .list({
              workTypeId: id,
              status: OPEN_WORK_STATUSES,
              page: 1,
              pageSize: OPEN_WORKS_PAGE_SIZE,
            })
            .pipe(
              catchError(() => {
                this.failed.set(true);
                this.loading.set(false);
                return of(null);
              }),
            );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        if (!result) return;
        this.items.set(result.items);
        this.totalCount.set(result.totalCount);
        this.page.set(1);
        this.loading.set(false);
      });
  }

  protected retry(): void {
    this.retryTrigger.next();
  }

  protected loadMore(): void {
    if (this.loadingMore() || this.remainingCount() <= 0) return;
    const nextPage = this.page() + 1;
    const id = this.workTypeId();
    this.loadingMore.set(true);
    this.works
      .list({
        workTypeId: id,
        status: OPEN_WORK_STATUSES,
        page: nextPage,
        pageSize: OPEN_WORKS_PAGE_SIZE,
      })
      .pipe(takeUntil(this.resetMore), takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          const existing = new Set(this.items().map((item) => item.id));
          const merged = [
            ...this.items(),
            ...result.items.filter((item) => !existing.has(item.id)),
          ];
          this.items.set(merged);
          this.totalCount.set(result.totalCount);
          this.page.set(nextPage);
          this.loadingMore.set(false);
        },
        error: () => {
          this.failed.set(true);
          this.loadingMore.set(false);
        },
      });
  }

  protected workStatusLabel(status: WorkStatus): string {
    return this.localization.work.status[status] ?? status;
  }

  protected workStatusTone(status: WorkStatus): StatusBadgeTone {
    switch (status) {
      case 'OVERDUE':
      case 'REJECTED':
        return 'danger';
      case 'SUBMITTED':
      case 'HANDED_OVER':
        return 'warning';
      case 'IN_PROGRESS':
        return 'info';
      case 'DONE':
      case 'VERIFIED':
        return 'success';
      default:
        return 'neutral';
    }
  }

  protected loadMoreLabel(): string {
    return this.i18n.translate('workTypes.openWorksLoadMore', {
      remaining: this.remainingCount(),
    });
  }
}
