import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  HostListener,
  inject,
  Injector,
  input,
  linkedSignal,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import {
  catchError,
  debounceTime,
  EMPTY,
  expand,
  forkJoin,
  map,
  Observable,
  of,
  Subject,
  switchMap,
  toArray,
} from 'rxjs';
import { CampaignDetail, CampaignObjective } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { EmployeeDetail } from '../../core/employee.models';
import { EmployeeService } from '../../core/employee.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkTypeDetail, WorkTypeKpiDetail } from '../../core/work-type.models';
import { WorkTypeService } from '../../core/work-type.service';
import { isMoneyUnit } from '../target-setup/plan/plan-engine';
import { fromInput, scaleOf } from '../target-setup/plan/plan-number';
import { fillTemplate, foldText, kpiUnit, serverMessage } from './campaign.utils';

const SEARCH_DEBOUNCE_MS = 250;
const DEPARTMENT_PAGE_SIZE = 100;
const MAX_MATCHES = 8;
/** `levelType` of a department: not the branch above it, nor a team inside it. */
const DEPARTMENT_LEVEL = 1;

type Person = Pick<EmployeeDetail, 'id' | 'fullName'>;
type FieldErrors = Partial<
  Record<
    'objective' | 'name' | 'startDate' | 'endDate' | 'workType' | 'target' | 'participants',
    string
  >
>;

@Component({
  selector: 'app-campaign-create-modal',
  imports: [FormsModule],
  templateUrl: './campaign-create-modal.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/modal.scss',
    './campaign-modal.scss',
    './campaign-create-modal.component.scss',
  ],
})
export class CampaignCreateModalComponent extends LocalizedComponent implements OnInit {
  private readonly campaigns = inject(CampaignService);
  private readonly employees = inject(EmployeeService);
  private readonly workTypeApi = inject(WorkTypeService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly employeeFilter = new Subject<void>();

  /** The plan to edit; null creates a new one. */
  readonly campaign = input<CampaignDetail | null>(null);
  readonly closed = output<void>();
  /** Emits the saved campaign, new or edited. */
  readonly created = output<CampaignDetail>();

  protected readonly objectives = signal<CampaignObjective[]>([]);
  protected readonly workTypes = signal<WorkTypeDetail[]>([]);
  protected readonly productKeyword = signal('');
  protected readonly foundProducts = computed(() => {
    const keyword = foldText(this.productKeyword());
    return this.workTypes().filter(({ name }) => foldText(name).includes(keyword));
  });
  /** The chosen product stays on the list while another one is searched for. */
  protected readonly shownProducts = computed(() => {
    const chosen = this.workType();
    const found = this.foundProducts();
    return chosen && !found.includes(chosen) ? [chosen, ...found] : found;
  });
  /** Each department with its active employees, to add a whole department at once. */
  protected readonly groups = signal<{ id: string; name: string; members: Person[] }[]>([]);
  /** Employees matching the keyword; null while there is no keyword. */
  protected readonly matches = signal<EmployeeDetail[] | null>(null);
  protected readonly employeesFailed = signal(false);
  protected readonly participants = linkedSignal<Person[]>(() =>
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
  private readonly tried = signal(false);
  protected readonly error = signal<string | null>(null);

  protected name = '';
  protected objectiveId = '';
  protected startDate = '';
  protected endDate = '';
  protected description = '';
  protected keyword = '';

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
        map((departments) => departments.filter((d) => d.levelType === DEPARTMENT_LEVEL)),
        switchMap((departments) =>
          departments.length
            ? forkJoin(
                departments.map(({ id, name }) =>
                  this.membersOf(id).pipe(map((members) => ({ id, name, members }))),
                ),
              )
            : of([]),
        ),
        catchError(() => this.employeesLoadFailed()),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((groups) => this.groups.set(groups.filter(({ members }) => members.length)));
    this.employeeFilter
      .pipe(
        debounceTime(SEARCH_DEBOUNCE_MS),
        switchMap(() => {
          const keyword = this.keyword.trim();
          this.employeesFailed.set(false);
          if (!keyword) return of(null);
          return this.employees
            .list({ keyword, status: 'ACTIVE', pageSize: MAX_MATCHES })
            .pipe(catchError(() => this.employeesLoadFailed()));
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((page) => this.matches.set(page?.items ?? null));
  }

  /** Every active employee of a department and its teams, page after page. */
  private membersOf(departmentId: string): Observable<Person[]> {
    const load = (page: number) =>
      this.employees.list({
        departmentId,
        includeSubDepartments: true,
        status: 'ACTIVE',
        page,
        pageSize: DEPARTMENT_PAGE_SIZE,
      });
    return load(1).pipe(
      expand((result) =>
        result.page * result.pageSize < result.totalCount ? load(result.page + 1) : EMPTY,
      ),
      toArray(),
      map((pages) => pages.flatMap(({ items }) => items)),
    );
  }

  private employeesLoadFailed(): Observable<never> {
    this.employeesFailed.set(true);
    return EMPTY;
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

  protected addParticipant(employee: EmployeeDetail): void {
    this.participants.update((current) => [...current, employee]);
    this.keyword = '';
    this.matches.set(null);
  }

  protected allSelected(members: Person[]): boolean {
    return members.every(({ id }) => this.isSelected(id));
  }

  /** Adds or removes a whole department; people of other departments stay. */
  protected toggleGroup(members: Person[]): void {
    const others = this.participants().filter(({ id }) => !members.some((item) => item.id === id));
    this.participants.set(this.allSelected(members) ? others : [...others, ...members]);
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

  /** What is missing in each field, once the form has been submitted. */
  protected errors(): FieldErrors {
    if (!this.tried()) return {};
    const text = this.localization.campaign.form.errors;
    const errors: FieldErrors = {};
    if (!this.objectiveId) errors.objective = text.objective;
    if (!this.name.trim()) errors.name = text.name;
    if (!this.startDate) errors.startDate = text.date;
    if (!this.endDate) errors.endDate = text.date;
    else if (this.endDate < this.startDate) errors.endDate = text.period;
    if (!this.workType()) errors.workType = text.product;
    if (this.targetInvalid()) errors.target = this.localization.campaign.form.targetInvalid;
    if (!this.participants().length) errors.participants = text.participants;
    return errors;
  }

  protected submit(): void {
    if (this.saving()) return;
    this.tried.set(true);
    if (Object.keys(this.errors()).length) {
      afterNextRender(() => this.scrollToFirstError(), { injector: this.injector });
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

  private scrollToFirstError(): void {
    this.host.nativeElement.querySelector('.field-error')?.scrollIntoView({ block: 'center' });
  }
}
