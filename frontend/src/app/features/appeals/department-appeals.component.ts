import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { catchError, EMPTY, finalize, forkJoin, of, Subject, switchMap, tap } from 'rxjs';
import { AppealListItem, AppealStatus, AppealType } from '../../core/appeal.models';
import { AppealService } from '../../core/appeal.service';
import { canSubmitWorkAppealsToHeadOffice, isQaOnlyReviewer } from '../../core/appeal-queue.guard';
import { AuthService } from '../../core/auth.service';
import { EmployeeJobPositionOption } from '../../core/employee.models';
import { EmployeeService } from '../../core/employee.service';
import { EvaluationPeriodOption } from '../../core/evaluation.models';
import { EvaluationService } from '../../core/evaluation.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import { AppDatePipe } from '../../shared/pipes';
import {
  SelectOption,
  StatusBadgeComponent,
  StatusBadgeTone,
  TablePaginationComponent,
  UiSelectComponent,
} from '../../shared/ui';
import {
  APPEAL_STATUS_TONE,
  APPEAL_TYPE_TONE,
  appealCode,
  appealErrorKey,
  appealSubject,
  OPEN_STATUSES,
  RESOLVED_STATUSES,
} from './appeal-display';

type DepartmentTab = 'NEEDS_ACTION' | 'RESOLVED' | 'ALL';

const TAB_STATUSES: Readonly<Record<DepartmentTab, readonly AppealStatus[]>> = {
  NEEDS_ACTION: OPEN_STATUSES,
  RESOLVED: RESOLVED_STATUSES,
  ALL: [],
};

@Component({
  selector: 'app-department-appeals',
  imports: [
    FormsModule,
    SidebarComponent,
    HeaderComponent,
    LayoutIconComponent,
    StatusBadgeComponent,
    TablePaginationComponent,
    UiSelectComponent,
    AppDatePipe,
  ],
  templateUrl: './department-appeals.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/modal.scss',
    './department-appeals.component.scss',
  ],
})
export class DepartmentAppealsComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(AppealService);
  private readonly auth = inject(AuthService);
  private readonly evaluations = inject(EvaluationService);
  private readonly employees = inject(EmployeeService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();

  protected readonly activeTab = signal<DepartmentTab>('NEEDS_ACTION');
  protected readonly searchQuery = signal('');
  protected readonly typeFilter = signal<AppealType | 'ALL'>('ALL');
  protected readonly periodFilter = signal('ALL');
  protected readonly positionFilter = signal('ALL');
  protected readonly page = signal(1);

  protected readonly items = signal<AppealListItem[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly pageSize = signal(0);
  protected readonly counts = signal({ needsAction: 0, resolved: 0, forwardedWork: 0 });
  protected readonly periods = signal<EvaluationPeriodOption[]>([]);
  protected readonly positions = signal<EmployeeJobPositionOption[]>([]);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);

  protected readonly showHoModal = signal(false);
  protected readonly hoNote = signal('');
  protected readonly hoSubmitting = signal(false);
  protected readonly notice = signal<string | null>(null);
  protected readonly errorKey = signal<string | null>(null);

  protected readonly canSubmitToHeadOffice = computed(() =>
    canSubmitWorkAppealsToHeadOffice(this.auth.currentUser()?.permissions),
  );

  protected readonly isQaOnly = computed(() =>
    isQaOnlyReviewer(this.auth.currentUser()?.permissions),
  );

  protected readonly filteredItems = computed(() => {
    const query = this.searchQuery().trim().toLowerCase();
    if (!query) return this.items();
    return this.items().filter((item) => {
      const text =
        `${appealCode(item.id)} ${item.employeeName} ${item.employeeCode} ${appealSubject(item)}`.toLowerCase();
      return text.includes(query);
    });
  });

  protected readonly typeOptions = computed<SelectOption<AppealType | 'ALL'>[]>(() =>
    this.isQaOnly()
      ? [{ value: 'RISK_EVENT', label: this.localization.appeals.type.RISK_EVENT }]
      : [
          { value: 'ALL', label: this.localization.appeals.allTypes },
          { value: 'WORK', label: this.localization.appeals.type.WORK },
          { value: 'RISK_EVENT', label: this.localization.appeals.type.RISK_EVENT },
        ],
  );

  protected readonly periodOptions = computed<SelectOption<string>[]>(() => [
    { value: 'ALL', label: this.localization.appeals.allPeriods },
    ...this.periods().map((p) => ({ value: p.id, label: p.code })),
  ]);

  protected readonly positionOptions = computed<SelectOption<string>[]>(() => [
    { value: 'ALL', label: this.localization.appeals.allPositions },
    ...this.positions().map((p) => ({ value: p.id, label: p.title })),
  ]);

  constructor() {
    super();
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          const base = { scope: 'TEAM' as const, ...this.baseFilter() };
          const periodOnly = this.periodFilter() !== 'ALL' ? { periodId: this.periodFilter() } : {};
          return forkJoin({
            list: this.api.list({
              ...base,
              status: TAB_STATUSES[this.activeTab()],
              page: this.page(),
            }),
            needsAction: this.api.list({ ...base, status: OPEN_STATUSES, pageSize: 1 }),
            resolved: this.api.list({ ...base, status: RESOLVED_STATUSES, pageSize: 1 }),
            forwardedWork: this.canSubmitToHeadOffice()
              ? this.api.list({
                  scope: 'TEAM',
                  ...periodOnly,
                  appealType: 'WORK',
                  status: ['FORWARDED_TO_BM'],
                  pageSize: 1,
                })
              : of({ items: [], totalCount: 0, page: 1, pageSize: 1 }),
          }).pipe(
            tap(({ list, needsAction, resolved, forwardedWork }) => {
              this.items.set(list.items);
              this.totalCount.set(list.totalCount);
              this.pageSize.set(list.pageSize);
              this.counts.set({
                needsAction: needsAction.totalCount,
                resolved: resolved.totalCount,
                forwardedWork: forwardedWork.totalCount,
              });
            }),
            catchError(() => {
              this.failed.set(true);
              return EMPTY;
            }),
            finalize(() => this.loading.set(false)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();
  }

  ngOnInit(): void {
    this.evaluations
      .periods()
      .pipe(
        catchError(() => of([])),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((periods) => this.periods.set(periods));
    this.employees
      .jobPositions()
      .pipe(
        catchError(() => of([])),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((positions) => this.positions.set(positions));
    this.reload.next();
  }

  protected retry(): void {
    this.reload.next();
  }

  protected setTab(tab: DepartmentTab): void {
    this.activeTab.set(tab);
    this.page.set(1);
    this.reload.next();
  }

  protected setType(type: AppealType | 'ALL'): void {
    this.typeFilter.set(type);
    this.page.set(1);
    this.reload.next();
  }

  protected setPeriod(periodId: string): void {
    this.periodFilter.set(periodId);
    this.page.set(1);
    this.reload.next();
  }

  protected setPosition(positionId: string): void {
    this.positionFilter.set(positionId);
    this.page.set(1);
    this.reload.next();
  }

  protected goToPage(page: number): void {
    this.page.set(page);
    this.reload.next();
  }

  protected viewDetail(item: AppealListItem): void {
    void this.router.navigate(['/appeals/department/detail'], { state: { appealId: item.id } });
  }

  protected openHeadOfficeModal(): void {
    this.hoNote.set('');
    this.errorKey.set(null);
    this.showHoModal.set(true);
  }

  protected closeHeadOfficeModal(): void {
    if (!this.hoSubmitting()) this.showHoModal.set(false);
  }

  protected confirmSubmitToHeadOffice(): void {
    if (this.hoSubmitting()) return;
    this.hoSubmitting.set(true);
    this.errorKey.set(null);
    const periodId = this.periodFilter() !== 'ALL' ? this.periodFilter() : null;
    const note = this.hoNote().trim() || null;
    this.api
      .submitWorkAppealsToHeadOffice({ periodId, note })
      .pipe(
        finalize(() => this.hoSubmitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (result) => {
          this.showHoModal.set(false);
          this.notice.set(
            this.i18n.translate('appeals.headOfficeSubmitted', { count: result.processedCount }),
          );
          this.reload.next();
        },
        error: (error: unknown) => this.errorKey.set(appealErrorKey(error)),
      });
  }

  protected statusLabel(status: AppealStatus): string {
    return this.localization.appeals.status[status];
  }

  protected statusTone(status: AppealStatus): StatusBadgeTone {
    return APPEAL_STATUS_TONE[status];
  }

  protected typeLabel(type: AppealType): string {
    return this.localization.appeals.type[type];
  }

  protected typeTone(type: AppealType): StatusBadgeTone {
    return APPEAL_TYPE_TONE[type];
  }

  protected subject(item: AppealListItem): string {
    return appealSubject(item);
  }

  protected code(item: AppealListItem): string {
    return appealCode(item.id);
  }

  protected errorText(): string {
    const key = this.errorKey();
    return key ? this.i18n.translate(key) : '';
  }

  protected showingText(): string {
    const total = this.totalCount();
    const from = total === 0 ? 0 : (this.page() - 1) * this.pageSize() + 1;
    return this.i18n.translate('appeals.showing', {
      from,
      to: from === 0 ? 0 : from + this.items().length - 1,
      total,
    });
  }

  private baseFilter(): {
    appealType?: AppealType;
    periodId?: string;
    jobPositionId?: string;
  } {
    const type = this.isQaOnly() ? 'RISK_EVENT' : this.typeFilter();
    const period = this.periodFilter();
    const position = this.positionFilter();
    return {
      ...(type !== 'ALL' ? { appealType: type } : {}),
      ...(period !== 'ALL' ? { periodId: period } : {}),
      ...(position !== 'ALL' ? { jobPositionId: position } : {}),
    };
  }
}
