import {
  Component,
  computed,
  DestroyRef,
  ElementRef,
  HostListener,
  inject,
  input,
  linkedSignal,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { catchError, debounceTime, EMPTY, Observable, startWith, Subject, switchMap } from 'rxjs';
import { CampaignDetail, CampaignObjective } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { EmployeeDepartmentOption, EmployeeDetail } from '../../core/employee.models';
import { EmployeeService } from '../../core/employee.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkTypeDetail, WorkTypeKpiDetail } from '../../core/work-type.models';
import { WorkTypeService } from '../../core/work-type.service';
import { isMoneyUnit } from '../target-setup/plan/plan-engine';
import { fromInput, scaleOf } from '../target-setup/plan/plan-number';
import { fillTemplate, kpiUnit, serverMessage } from './campaign.utils';

const SEARCH_DEBOUNCE_MS = 250;
const EMPLOYEE_PAGE_SIZE = 100;

@Component({
  selector: 'app-campaign-create-modal',
  imports: [FormsModule],
  templateUrl: './campaign-create-modal.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/modal.scss',
    './campaign-modal.scss',
  ],
})
export class CampaignCreateModalComponent extends LocalizedComponent implements OnInit {
  private readonly campaigns = inject(CampaignService);
  private readonly employees = inject(EmployeeService);
  private readonly workTypeApi = inject(WorkTypeService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly employeeFilter = new Subject<void>();

  /** The plan to edit; null creates a new one. */
  readonly campaign = input<CampaignDetail | null>(null);
  readonly closed = output<void>();
  /** Emits the saved campaign, new or edited. */
  readonly created = output<CampaignDetail>();

  protected readonly objectives = signal<CampaignObjective[]>([]);
  protected readonly workTypes = signal<WorkTypeDetail[]>([]);
  protected readonly departments = signal<EmployeeDepartmentOption[]>([]);
  protected readonly matches = signal<EmployeeDetail[]>([]);
  protected readonly matchTotal = signal(0);
  protected readonly employeesFailed = signal(false);
  protected readonly participants = linkedSignal<Pick<EmployeeDetail, 'id' | 'fullName'>[]>(() =>
    (this.campaign()?.participants ?? []).map((p) => ({ id: p.employeeId, fullName: p.fullName })),
  );
  protected readonly workType = linkedSignal<WorkTypeDetail | null>(() => {
    const current = this.campaign()?.workTypes[0]?.workTypeId;
    return this.workTypes().find(({ id }) => id === current) ?? null;
  });
  protected readonly targetText = linkedSignal(() => {
    const { targetValue = null, targetUnit = null } = this.campaign() ?? {};
    return targetValue === null
      ? ''
      : this.i18n.formatNumber(targetValue / scaleOf(targetUnit ?? '', 'ty'));
  });
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected name = '';
  protected objectiveId = '';
  protected startDate = '';
  protected endDate = '';
  protected description = '';
  protected keyword = '';
  protected departmentId = '';

  protected readonly kpi = computed(() => this.kpiOf(this.workType()));
  protected readonly isMoney = computed(() => isMoneyUnit(this.kpi()?.unit ?? ''));
  /** The target in the KPI's unit: money is typed in tỷ and kept in VND; null when empty, undefined when unreadable. */
  protected readonly target = computed(() =>
    fromInput(this.targetText(), this.kpi()?.unit ?? '', 'ty'),
  );
  protected readonly targetInvalid = computed(() => {
    const target = this.target();
    // The API keeps the stored target when none is sent, even in another KPI's unit, so a plan that has one needs a value.
    const cleared = target === null && !!this.kpi() && this.campaign()?.targetValue != null;
    return target === undefined || target === 0 || cleared;
  });
  protected readonly allSelected = computed(
    () => this.matches().length > 0 && this.matches().every(({ id }) => this.isSelected(id)),
  );
  protected readonly fill = fillTemplate;

  constructor() {
    super();
    this.campaigns
      .objectives()
      .pipe(
        catchError(() => this.loadFailed()),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((objectives) => this.objectives.set(objectives));
    this.workTypeApi
      .list({ pageSize: 100 })
      .pipe(
        catchError(() => this.loadFailed()),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((page) =>
        this.workTypes.set(page.items.filter((workType) => workType.status === 'ACTIVE')),
      );
    this.employees
      .departments()
      .pipe(
        catchError(() => this.loadFailed()),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((departments) => this.departments.set(departments));
    this.employeeFilter
      .pipe(
        debounceTime(SEARCH_DEBOUNCE_MS),
        startWith(undefined),
        switchMap(() => {
          this.employeesFailed.set(false);
          return this.employees
            .list({
              keyword: this.keyword.trim(),
              departmentId: this.departmentId,
              includeSubDepartments: true,
              status: 'ACTIVE',
              pageSize: EMPLOYEE_PAGE_SIZE,
            })
            .pipe(
              catchError(() => {
                this.employeesFailed.set(true);
                return EMPTY;
              }),
            );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((page) => {
        this.matches.set(page.items);
        this.matchTotal.set(page.totalCount);
      });
  }

  ngOnInit(): void {
    const plan = this.campaign();
    if (!plan) return;
    this.name = plan.name;
    this.objectiveId = plan.businessObjective.id;
    this.startDate = plan.startDate;
    this.endDate = plan.endDate;
    this.description = plan.description ?? '';
  }

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    this.close();
  }

  protected close(): void {
    if (!this.saving()) this.closed.emit();
  }

  private loadFailed(): Observable<never> {
    this.error.set(this.localization.campaign.loadFailed);
    return EMPTY;
  }

  protected onEmployeeFilter(): void {
    this.employeeFilter.next();
  }

  protected toggleParticipant(employee: EmployeeDetail): void {
    if (this.isSelected(employee.id)) this.removeParticipant(employee.id);
    else this.participants.update((current) => [...current, employee]);
  }

  /** Adds or removes everyone in the shown list; people picked from other departments stay. */
  protected toggleAll(): void {
    const shown = this.matches();
    const others = this.participants().filter(({ id }) => !shown.some((item) => item.id === id));
    this.participants.set(this.allSelected() ? others : [...others, ...shown]);
  }

  protected removeParticipant(id: string): void {
    this.participants.update((current) => current.filter((employee) => employee.id !== id));
  }

  protected isSelected(employeeId: string): boolean {
    return this.participants().some((employee) => employee.id === employeeId);
  }

  protected selectWorkType(workType: WorkTypeDetail): void {
    this.workType.set(workType);
    this.targetText.set('');
  }

  /** The KPI the server measures the campaign by, when its results can be summed. */
  protected kpiOf(workType: WorkTypeDetail | null): WorkTypeKpiDetail | null {
    const today = new Date().toLocaleDateString('en-CA');
    const [kpi] = (workType?.kpis ?? [])
      .filter((k) => k.effectiveFrom <= today && (!k.effectiveTo || k.effectiveTo >= today))
      .sort(
        (a, b) =>
          Number(b.isRequired) - Number(a.isRequired) ||
          a.effectiveFrom.localeCompare(b.effectiveFrom),
      );
    return kpi?.aggregationType === 'SUM' ? kpi : null;
  }

  protected measuredIn(workType: WorkTypeDetail): string {
    const text = this.localization.campaign.form;
    const kpi = this.kpiOf(workType);
    return kpi ? fillTemplate(text.measuredIn, { unit: this.unit(kpi) }) : text.noKpi;
  }

  protected unit(kpi: WorkTypeKpiDetail): string {
    return kpiUnit(this.i18n, kpi.unit);
  }

  protected targetPlaceholder(): string {
    const text = this.localization.campaign.form;
    if (!this.workType()) return text.targetPickFirst;
    if (!this.kpi()) return text.targetUnavailable;
    return fillTemplate(text.targetExample, { value: this.isMoney() ? 45 : 60 });
  }

  protected submit(): void {
    if (this.saving()) return;
    if (!this.isValid()) {
      this.error.set(this.localization.campaign.form.invalid);
      this.scrollBodyToTop();
      return;
    }
    this.saving.set(true);
    this.error.set(null);
    const payload = {
      name: this.name.trim(),
      description: this.description.trim() || null,
      startDate: this.startDate,
      endDate: this.endDate,
      workTypeIds: [this.workType()!.id],
      participantEmployeeIds: this.participants().map((employee) => employee.id),
      targetValue: this.target() ?? null,
    };
    const plan = this.campaign();
    (plan
      ? this.campaigns.update(plan.id, payload)
      : this.campaigns.create({ businessObjectiveId: this.objectiveId, ...payload })
    )
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (campaign) => this.created.emit(campaign),
        error: (error: unknown) => {
          this.saving.set(false);
          this.error.set(serverMessage(error) ?? this.localization.campaign.genericError);
          this.scrollBodyToTop();
        },
      });
  }

  private scrollBodyToTop(): void {
    this.host.nativeElement.querySelector<HTMLElement>('.modal-body')?.scrollTo({
      top: 0,
      behavior: 'smooth',
    });
  }

  private isValid(): boolean {
    return (
      !!this.name.trim() &&
      !!this.objectiveId &&
      !!this.startDate &&
      !!this.endDate &&
      this.endDate >= this.startDate &&
      !!this.workType() &&
      !this.targetInvalid() &&
      this.participants().length > 0
    );
  }
}
