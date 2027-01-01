import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import {
  catchError,
  debounceTime,
  forkJoin,
  map,
  merge,
  Observable,
  of,
  Subject,
  switchMap,
  tap,
} from 'rxjs';
import { CampaignCustomerService } from '../../core/campaign-customer.service';
import { CampaignService } from '../../core/campaign.service';
import { DepartmentMember } from '../../core/department.models';
import { DepartmentService } from '../../core/department.service';
import { EmployeeService } from '../../core/employee.service';
import { HandoverDetail } from '../../core/handover.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { PagedResult } from '../../core/paged-result.model';
import { RouteStateService } from '../../core/route-state.service';
import { WorkTypeDetail } from '../../core/work-type.models';
import { WorkTypeService } from '../../core/work-type.service';
import {
  WorkColumn,
  WorkDue,
  WorkFilter,
  WorkListItem,
  WorkLoad,
  WorkSource,
  WorkSummary,
  WorkTab,
} from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import { NavigationService } from '../../shared/layout/navigation.service';
import {
  SelectOption,
  TablePaginationComponent,
  UiSearchInputComponent,
  UiSelectComponent,
} from '../../shared/ui';
import {
  CreateWorkDialogComponent,
  WorkAssignee,
  WorkCreated,
} from '../work-detail/create-work-dialog.component';
import { HandoverDialogComponent } from '../work-board/handover-dialog.component';
import { businessClock } from '../work-board/work-board.utils';
import { WorkDetailDrawerComponent } from '../work-board/work-detail-drawer.component';
import { PeriodKey, periodKeys, periodRange, WorkActionEvent } from './my-work.utils';
import { BoardColumns, WorkCardsComponent } from './work-cards.component';
import { LoadPick, WorkLoadChartComponent } from './work-load-chart.component';
import { WorkRowsComponent } from './work-rows.component';

type TabKey = WorkTab | 'ALL';

interface Filters {
  keyword: string;
  tab: TabKey;
  column: WorkColumn | '';
  employeeId: string;
  source: WorkSource | '';
  campaignId: string;
  workTypeId: string;
  newCustomers: boolean;
  due: WorkDue | '';
  period: PeriodKey;
}

interface Chip {
  key: keyof Filters;
  name: string;
  value: string;
}

interface Notice {
  tone: 'success' | 'error';
  text: string;
}

const PAGE_SIZE = 10;
const CARD_COUNT = 6;
const MORE_CARDS = 100;
const SEARCH_DEBOUNCE_MS = 300;
const COLUMNS: readonly WorkColumn[] = ['NEW', 'DOING', 'REVIEW', 'CLOSED'];
const NO_CARDS: BoardColumns = { NEW: [], DOING: [], REVIEW: [], CLOSED: [] };

/**
 * M1: the works of the signed-in employee, or of the team for a manager, as a list or by column. Customers who are still
 * being invited are not works to do here; they belong to the customer screen (`customerStage`).
 */
@Component({
  selector: 'app-my-work',
  imports: [
    CreateWorkDialogComponent,
    HandoverDialogComponent,
    HeaderComponent,
    LayoutIconComponent,
    SidebarComponent,
    TablePaginationComponent,
    UiSearchInputComponent,
    UiSelectComponent,
    WorkCardsComponent,
    WorkDetailDrawerComponent,
    WorkLoadChartComponent,
    WorkRowsComponent,
  ],
  templateUrl: './my-work.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/drawer.scss',
    './my-work.component.scss',
  ],
})
export class MyWorkComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);
  private readonly employees = inject(EmployeeService);
  private readonly departments = inject(DepartmentService);
  private readonly workTypeApi = inject(WorkTypeService);
  private readonly campaigns = inject(CampaignService);
  private readonly campaignCustomers = inject(CampaignCustomerService);
  private readonly route = inject(ActivatedRoute);
  private readonly routeState = inject(RouteStateService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  private readonly reload = new Subject<void>();
  private readonly typed = new Subject<string>();

  /** The server's business day once the first counts arrive; until then the clock of the browser. */
  protected readonly today = signal(businessClock(new Date()).date);
  protected readonly pageSize = PAGE_SIZE;
  /** A manager sees the team, themself included; the employee filter narrows it. */
  protected readonly isTeam = inject(NavigationService).isManager;
  protected readonly me = signal<string | null>(null);
  protected readonly board = signal(false);
  protected readonly filters = signal<Filters>(this.noFilters());
  protected readonly page = signal(1);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly items = signal<readonly WorkListItem[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly cards = signal<BoardColumns>(NO_CARDS);
  protected readonly summary = signal<WorkSummary | null>(null);
  protected readonly loads = signal<readonly WorkLoad[]>([]);
  protected readonly members = signal<readonly DepartmentMember[]>([]);
  /** Whom the manager can give a work to. */
  protected readonly staff = computed(() => this.members().filter(({ id }) => id !== this.me()));
  protected readonly workTypes = signal<readonly WorkTypeDetail[]>([]);
  protected readonly campaignOptions = signal<readonly SelectOption[]>([]);

  protected readonly selectedId = signal<string | null>(null);
  protected readonly openSubmit = signal(false);
  protected readonly transferring = signal<WorkListItem | null>(null);
  protected readonly creating = signal(false);
  protected readonly self = signal<WorkAssignee | null>(null);
  protected readonly notice = signal<Notice | null>(null);

  protected readonly title = computed(() =>
    this.isTeam() ? this.localization.myWork.teamTitle : this.localization.myWork.title,
  );
  /** Open works always show, so the period only matters where ended or sent works are listed. */
  protected readonly usesPeriod = computed(
    () => this.isTeam() || this.board() || !['ACTION', 'WAITING'].includes(this.filters().tab),
  );
  protected readonly layout = computed(() => {
    const tab = this.filters().tab;
    if (this.isTeam()) return 'team';
    return tab === 'SUBMITTED'
      ? 'results'
      : tab === 'ACTION' || tab === 'CLOSED'
        ? 'groups'
        : 'plain';
  });
  protected readonly isEmpty = computed(() =>
    this.board() ? (this.summary()?.tabs.all ?? 0) === 0 : this.totalCount() === 0,
  );

  protected readonly tabOptions = computed<SelectOption<TabKey>[]>(() => {
    const names = this.localization.myWork.tabs;
    const tabs = this.summary()?.tabs;
    const counts: Record<TabKey, number | undefined> = {
      ACTION: tabs?.action,
      WAITING: tabs?.waiting,
      CLOSED: tabs?.closed,
      SUBMITTED: this.summary()?.output.submitted,
      ALL: tabs?.all,
    };
    return (['ACTION', 'WAITING', 'CLOSED', 'SUBMITTED', 'ALL'] as const).map((value) => ({
      value,
      label: counts[value] === undefined ? names[value] : `${names[value]} (${counts[value]})`,
    }));
  });
  protected readonly columnOptions = computed<SelectOption<WorkColumn | ''>[]>(() => [
    { value: '', label: this.localization.myWork.all },
    ...COLUMNS.map((value) => ({ value, label: this.localization.myWork.board[value] })),
  ]);
  protected readonly sourceOptions = computed<SelectOption<WorkSource | ''>[]>(() => {
    const names = this.localization.myWork.sources;
    const counts = this.board() ? this.summary()?.sources : undefined;
    return [
      { value: '', label: this.localization.myWork.all },
      { value: 'CAMPAIGN', label: withCount(names.CAMPAIGN, counts?.campaign) },
      { value: 'OTHER', label: withCount(names.OTHER, counts?.other) },
    ];
  });
  protected readonly dueOptions = computed<SelectOption<WorkDue | ''>[]>(() => [
    { value: '', label: this.localization.myWork.all },
    ...(['LATE', 'TODAY', 'WEEK', 'MONTH'] as const).map((value) => ({
      value,
      label: this.localization.myWork.dues[value],
    })),
  ]);
  protected readonly customerOptions = computed<SelectOption<boolean>[]>(() => [
    { value: false, label: this.localization.myWork.all },
    { value: true, label: this.localization.myWork.newCustomer },
  ]);
  protected readonly typeOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.myWork.all },
    ...this.workTypes().map((type) => ({ value: type.id, label: type.name })),
  ]);
  protected readonly campaignFilterOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.myWork.all },
    ...this.campaignOptions(),
  ]);
  protected readonly employeeOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.myWork.all },
    ...this.members().map((member) => ({ value: member.id, label: member.fullName })),
  ]);
  protected readonly periodOptions = computed<SelectOption[]>(() =>
    periodKeys(this.today()).map((value) => ({ value, label: this.periodName(value) })),
  );

  protected readonly chips = computed<Chip[]>(() => {
    const filters = this.filters();
    const names = this.localization.myWork.filters;
    const label = (options: readonly SelectOption<unknown>[], value: unknown): string =>
      options.find((option) => option.value === value)?.label ?? '';
    const chips: Chip[] = [
      {
        key: 'employeeId',
        name: names.employee,
        value: label(this.employeeOptions(), filters.employeeId),
      },
      { key: 'column', name: names.status, value: label(this.columnOptions(), filters.column) },
      { key: 'source', name: names.source, value: label(this.sourceOptions(), filters.source) },
      {
        key: 'campaignId',
        name: names.campaign,
        value: label(this.campaignFilterOptions(), filters.campaignId),
      },
      {
        key: 'workTypeId',
        name: names.workType,
        value: label(this.typeOptions(), filters.workTypeId),
      },
      {
        key: 'newCustomers',
        name: names.customer,
        value: label(this.customerOptions(), filters.newCustomers),
      },
      { key: 'due', name: names.due, value: label(this.dueOptions(), filters.due) },
    ];
    return chips.filter((chip) => !!filters[chip.key]);
  });

  protected readonly rangeText = computed(() => {
    const from = (this.page() - 1) * PAGE_SIZE + 1;
    return this.i18n.translate('myWork.page', {
      from,
      to: from + this.items().length - 1,
      total: this.totalCount(),
    });
  });

  protected readonly emptyText = computed(() => {
    const text = this.localization.myWork.empty;
    const tab = this.filters().tab;
    if (this.chips().length || this.filters().keyword) return text.filtered;
    if (this.isTeam() || this.board() || tab === 'ALL') return text.none;
    return tab === 'ACTION' || tab === 'WAITING' ? text[tab] : text.period;
  });

  constructor() {
    super();
    const searched = this.typed.pipe(
      debounceTime(SEARCH_DEBOUNCE_MS),
      tap((keyword) => this.patch({ keyword })),
    );
    merge(this.reload, searched)
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.failed.set(false);
        }),
        switchMap(() =>
          this.fetch().pipe(
            map(() => true),
            catchError(() => of(false)),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((ok) => {
        this.loading.set(false);
        this.failed.set(!ok);
      });
    this.start();
  }

  protected setView(board: boolean): void {
    if (this.board() === board) return;
    this.board.set(board);
    this.page.set(1);
    this.reload.next();
  }

  protected search(keyword: string): void {
    this.typed.next(keyword);
  }

  protected set(change: Partial<Filters>): void {
    this.patch('source' in change ? { ...change, campaignId: '' } : change);
    this.reload.next();
  }

  protected remove(key: keyof Filters): void {
    this.set({ [key]: this.noFilters()[key] });
  }

  protected clear(): void {
    const { tab, period } = this.filters();
    this.set({ ...this.noFilters(), tab, period });
  }

  protected pickLoad(pick: LoadPick): void {
    const { employeeId, column } = this.filters();
    const same = employeeId === pick.employeeId && column === (pick.column ?? '');
    this.set(
      same
        ? { employeeId: '', column: '' }
        : { employeeId: pick.employeeId, column: pick.column ?? '' },
    );
  }

  protected goTo(page: number): void {
    this.page.set(page);
    this.reload.next();
  }

  protected refresh(): void {
    this.reload.next();
  }

  protected loadMore(column: WorkColumn): void {
    this.works
      .list({ ...this.query(), column, pageSize: MORE_CARDS })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (page) => this.cards.update((cards) => ({ ...cards, [column]: page.items })),
        error: () => this.notice.set({ tone: 'error', text: this.localization.myWork.loadError }),
      });
  }

  protected act({ work, action }: WorkActionEvent): void {
    if (action === 'review') {
      void this.router.navigate(['/review-verify'], {
        state: { submissionId: work.latestSubmission?.id },
      });
    } else if (action === 'transfer') {
      this.transferring.set(work);
    } else {
      this.openSubmit.set(action !== 'view');
      this.selectedId.set(work.id);
    }
  }

  protected showWork(id: string): void {
    this.openSubmit.set(false);
    this.selectedId.set(id);
  }

  protected closeWork(): void {
    this.selectedId.set(null);
    this.openSubmit.set(false);
  }

  protected created({ message, again }: WorkCreated): void {
    if (!again) {
      this.creating.set(false);
      this.notice.set({ tone: 'success', text: message });
    }
    this.reload.next();
  }

  protected transferred(handover: HandoverDetail): void {
    this.transferring.set(null);
    this.notice.set({
      tone: 'success',
      text: this.i18n.translate('myWork.transferred', { code: handover.workCode }),
    });
    this.reload.next();
  }

  private start(): void {
    const query = this.route.snapshot.queryParamMap;
    this.selectedId.set(this.routeState.value('workId'));
    this.patch({
      keyword: query.get('keyword') ?? '',
      campaignId: query.get('campaignId') ?? '',
      source: query.get('campaignId') ? 'CAMPAIGN' : '',
    });
    this.optional(this.workTypeApi.list({ pageSize: 100 }), (page) =>
      this.workTypes.set(page.items),
    );
    this.optional(this.campaignChoices(), (options) => this.campaignOptions.set(options));
    this.employees
      .me()
      .pipe(
        switchMap((me) => {
          this.me.set(me.id);
          this.self.set(me);
          const code = query.get('employeeCode');
          const employee$: Observable<{ id: string } | null> =
            this.isTeam() && code ? this.employees.byCode(code) : of(null);
          if (this.isTeam()) {
            this.optional(this.departments.members(me.departmentId, { pageSize: 100 }), (page) =>
              this.members.set(page.items),
            );
          }
          return employee$.pipe(catchError(() => of(null)));
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (employee) => this.set({ employeeId: employee?.id ?? '' }),
        error: () => {
          this.loading.set(false);
          this.failed.set(true);
        },
      });
  }

  protected retry(): void {
    if (this.me()) this.reload.next();
    else this.start();
  }

  private fetch(): Observable<unknown> {
    const query = this.query();
    const summary$ = this.works.summary(query).pipe(
      tap((summary) => {
        this.summary.set(summary);
        this.today.set(summary.today);
      }),
    );
    const chart$ = this.isTeam()
      ? this.works
          .summary(this.baseQuery())
          .pipe(tap((summary) => this.loads.set(summary.openByAssignee)))
      : of(null);
    return forkJoin([
      summary$,
      chart$,
      this.board() ? this.fetchCards(query) : this.fetchList(query),
    ]);
  }

  private fetchList(query: WorkFilter): Observable<PagedResult<WorkListItem>> {
    const { tab, column } = this.filters();
    const view: WorkFilter = this.isTeam()
      ? { sort: 'URGENCY', ...(column ? { column } : {}) }
      : tab === 'ALL'
        ? {}
        : { tab };
    return this.works.list({ ...query, ...view, page: this.page(), pageSize: PAGE_SIZE }).pipe(
      tap((page) => {
        this.items.set(page.items);
        this.totalCount.set(page.totalCount);
      }),
    );
  }

  private fetchCards(query: WorkFilter): Observable<unknown> {
    return forkJoin(
      COLUMNS.map((column) => this.works.list({ ...query, column, pageSize: CARD_COUNT })),
    ).pipe(
      tap(([NEW, DOING, REVIEW, CLOSED]) =>
        this.cards.set({
          NEW: NEW.items,
          DOING: DOING.items,
          REVIEW: REVIEW.items,
          CLOSED: CLOSED.items,
        }),
      ),
    );
  }

  /** What the list and its counts always share. */
  private baseQuery(): WorkFilter {
    const { from, to } = periodRange(this.filters().period);
    return {
      includeCampaignCustomers: true,
      customerStage: this.isTeam() ? 'AGREED' : 'SETTLED',
      ...(this.isTeam() ? {} : { assigneeEmployeeId: this.me() ?? undefined }),
      completedFrom: from,
      completedTo: to,
    };
  }

  private query(): WorkFilter {
    const filters = this.filters();
    return {
      ...this.baseQuery(),
      keyword: filters.keyword.trim(),
      ...(filters.employeeId ? { assigneeEmployeeId: filters.employeeId } : {}),
      ...(filters.source ? { source: filters.source } : {}),
      ...(filters.campaignId ? { campaignId: filters.campaignId } : {}),
      ...(filters.workTypeId ? { workTypeId: filters.workTypeId } : {}),
      ...(filters.newCustomers ? { newCustomers: true } : {}),
      ...(filters.due && !this.board() && !this.isTeam() ? { due: filters.due } : {}),
    };
  }

  private campaignChoices(): Observable<SelectOption[]> {
    return this.isTeam()
      ? this.campaigns
          .list({ pageSize: 100 })
          .pipe(map((list) => list.campaigns.items.map((c) => ({ value: c.id, label: c.name }))))
      : this.campaignCustomers
          .myCampaigns()
          .pipe(map((list) => list.map((c) => ({ value: c.campaignId, label: c.campaignName }))));
  }

  private patch(change: Partial<Filters>): void {
    this.filters.update((filters) => ({ ...filters, ...change }));
    this.page.set(1);
  }

  private noFilters(): Filters {
    return {
      keyword: '',
      tab: 'ACTION',
      column: '',
      employeeId: '',
      source: '',
      campaignId: '',
      workTypeId: '',
      newCustomers: false,
      due: '',
      period: periodKeys(this.today())[0],
    };
  }

  protected periodName(key: PeriodKey): string {
    const year = key.slice(0, 4);
    return key[5] === 'Q'
      ? this.i18n.translate('myWork.quarter', { quarter: key[6], year })
      : this.i18n.translate('myWork.month', { month: key.slice(5), year });
  }

  /** The choices of a filter: the list still works when they cannot be loaded. */
  private optional<T>(source: Observable<T>, use: (value: T) => void): void {
    source
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: use, error: () => undefined });
  }
}

function withCount(name: string, count: number | undefined): string {
  return count === undefined ? name : `${name} (${count})`;
}
