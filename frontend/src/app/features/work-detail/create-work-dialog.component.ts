import { A11yModule } from '@angular/cdk/a11y';
import {
  Component,
  computed,
  DestroyRef,
  HostListener,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { catchError, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { DepartmentMember } from '../../core/department.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkTypeDetail } from '../../core/work-type.models';
import { CreateWorkRequest, WorkListItem, WorkLoad } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import {
  cleanPhone,
  CustomerChoice,
  groupCustomers,
  isPhone,
  isSameCustomer,
  KnownCustomer,
  plain,
} from './customer-choice.utils';
import { CustomerPickerComponent } from './customer-picker.component';
import { DueDateFieldComponent } from './due-date-field.component';
import { parseDay, showDay } from './due-date.utils';
import { isOpen } from './work-panel.utils';

const MIN_TITLE = 5;
const MAX_TITLE = 255;
const MAX_DESCRIPTION = 2000;
const RECENT_WORKS = 50;
const RECENT_TYPES = 2;

/** Whoever can do the work. */
export interface WorkAssignee {
  id: string;
  jobPositionId: string;
}

export interface WorkCreated {
  message: string;
  /** The dialog stays open for the next work. */
  again: boolean;
}

/** M5: an employee creates a work for themselves, a manager assigns one (`POST /works`). */
@Component({
  selector: 'app-create-work-dialog',
  imports: [A11yModule, CustomerPickerComponent, DueDateFieldComponent],
  templateUrl: './create-work-dialog.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/dialog.scss',
    './work-dialog.scss',
    './create-work.scss',
  ],
})
export class CreateWorkDialogComponent extends LocalizedComponent implements OnInit {
  private readonly works = inject(WorkService);
  private readonly destroyRef = inject(DestroyRef);

  readonly workTypes = input.required<readonly WorkTypeDetail[]>();
  /** Business day, `YYYY-MM-DD`. */
  readonly today = input.required<string>();
  /** The employee creating their own work; a manager picks one of `members` instead. */
  readonly self = input<WorkAssignee | null>(null);
  readonly members = input<readonly DepartmentMember[]>([]);
  readonly loads = input<readonly WorkLoad[]>([]);
  readonly closed = output<void>();
  readonly created = output<WorkCreated>();
  readonly openWork = output<string>();

  protected readonly maxTitle = MAX_TITLE;
  protected readonly maxDescription = MAX_DESCRIPTION;
  protected readonly customer = signal<CustomerChoice | null>(null);
  protected readonly memberId = signal('');
  protected readonly memberSearch = signal('');
  protected readonly typeId = signal('');
  protected readonly typeSearch = signal('');
  protected readonly due = signal('');
  protected readonly title = signal('');
  protected readonly description = signal('');
  protected readonly attempted = signal(false);
  protected readonly saving = signal(false);
  protected readonly errorText = signal<string | null>(null);
  protected readonly made = signal<string | null>(null);

  private readonly recent = signal<readonly WorkListItem[]>([]);
  /** Open works of the chosen customer. */
  private readonly existing = signal<readonly WorkListItem[]>([]);

  protected readonly team = computed(() => !this.self());
  protected readonly suggestions = computed(() =>
    groupCustomers(this.recent().filter((work) => work.customerCif || work.customerPhone)),
  );
  private readonly activeMembers = computed(() =>
    this.members().filter((member) => member.status === 'ACTIVE'),
  );
  protected readonly member = computed(
    () => this.activeMembers().find((member) => member.id === this.memberId()) ?? null,
  );
  /** Least busy first. */
  protected readonly people = computed(() => {
    const search = plain(this.memberSearch().trim());
    return this.activeMembers()
      .filter((member) => plain(`${member.fullName} ${member.employeeCode}`).includes(search))
      .sort((a, b) => this.loadOf(a.id).open - this.loadOf(b.id).open);
  });
  /** Work types the position of the assignee may do, the recently used ones first. */
  private readonly allowedTypes = computed(() => {
    const position = (this.self() ?? this.member())?.jobPositionId;
    const recent = this.recentTypes();
    const rank = (type: WorkTypeDetail): number =>
      recent.includes(type.id) ? recent.indexOf(type.id) : RECENT_TYPES;
    return this.workTypes()
      .filter(
        (type) =>
          type.status === 'ACTIVE' &&
          (!position || !type.positions || type.positions.some(({ id }) => id === position)),
      )
      .sort((a, b) => rank(a) - rank(b));
  });
  protected readonly recentTypes = computed(() =>
    [...new Set(this.recent().map((work) => work.workTypeId ?? ''))]
      .filter(Boolean)
      .slice(0, RECENT_TYPES),
  );
  protected readonly types = computed(() => {
    const search = plain(this.typeSearch().trim());
    return this.allowedTypes().filter((type) => plain(type.name).includes(search));
  });
  protected readonly type = computed(
    () => this.allowedTypes().find((type) => type.id === this.typeId()) ?? null,
  );
  /** Same customer, same type and still open: a campaign work blocks a second one. */
  protected readonly clash = computed(() => {
    const type = this.type();
    const same = type ? this.existing().filter((work) => work.workTypeId === type.id) : [];
    return same.find((work) => work.businessCampaignId) ?? same[0] ?? null;
  });
  protected readonly blocked = computed(() => !!this.clash()?.businessCampaignId);

  private readonly customerName = computed(() => {
    const choice = this.customer();
    if (choice?.kind === 'known') return choice.customer.name ?? '';
    return choice?.kind === 'new' ? choice.name.trim() : '';
  });
  protected readonly autoTitle = computed(() => {
    const type = this.type();
    return type
      ? [type.name, this.customerName()].filter(Boolean).join(' - ').slice(0, MAX_TITLE)
      : '';
  });
  protected readonly titleError = computed(() => {
    const length = this.title().trim().length;
    return this.attempted() && length > 0 && length < MIN_TITLE;
  });
  protected readonly dueError = computed(() => {
    const text = this.localization.workCreate.errors;
    const day = parseDay(this.due());
    if (!this.attempted() || (day && day >= this.today())) return null;
    if (!this.due().trim()) return text.due;
    return day
      ? this.i18n.translate('workCreate.errors.duePast', { date: showDay(this.today()) })
      : text.dueFormat;
  });
  private readonly customerReady = computed(() => {
    const choice = this.customer();
    if (choice?.kind !== 'new') return !!choice;
    const contact = choice.phone.trim() ? isPhone(cleanPhone(choice.phone)) : !!choice.cif.trim();
    return !!choice.name.trim() && contact && !choice.duplicate;
  });
  protected readonly submitLabel = computed(() => {
    const text = this.localization.workCreate;
    const member = this.member();
    if (!this.team()) return text.create;
    return member
      ? this.i18n.translate('workCreate.assignTo', { name: member.fullName })
      : text.assign;
  });

  constructor() {
    super();
    toObservable(this.customer)
      .pipe(
        map((choice) => (choice?.kind === 'known' ? choice.customer : null)),
        distinctUntilChanged(),
        switchMap((customer) => (customer ? this.openWorksOf(customer) : of([]))),
        takeUntilDestroyed(),
      )
      .subscribe((works) => this.existing.set(works));
  }

  ngOnInit(): void {
    this.works
      .list({
        includeCampaignCustomers: true,
        customerStage: 'AGREED',
        pageSize: RECENT_WORKS,
      })
      .pipe(
        map((page) => page.items),
        catchError(() => of([])),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((items) => this.recent.set(items));
  }

  @HostListener('document:keydown.escape')
  protected close(): void {
    if (!this.saving()) this.closed.emit();
  }

  protected loadOf(employeeId: string): { open: number; overdue: number } {
    return this.loads().find((load) => load.employeeId === employeeId) ?? { open: 0, overdue: 0 };
  }

  protected loadText(employeeId: string): string {
    return this.i18n.translate('workCreate.openWorks', { count: this.loadOf(employeeId).open });
  }

  protected lateText(employeeId: string): string {
    const late = this.loadOf(employeeId).overdue;
    return late ? this.i18n.translate('workCreate.overdue', { count: late }) : '';
  }

  protected typed(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  /** The employee who already works with the customer is the likely one. */
  protected chooseCustomer(choice: CustomerChoice | null): void {
    this.customer.set(choice);
    if (choice?.kind === 'known' && this.team() && !this.member()) {
      this.memberId.set(choice.customer.employeeId);
    }
  }

  protected typeNote(type: WorkTypeDetail): string {
    return this.recentTypes().includes(type.id) ? this.localization.workCreate.recentType : '';
  }

  protected hasWork(type: WorkTypeDetail): boolean {
    return this.existing().some((work) => work.workTypeId === type.id);
  }

  protected clashText(work: WorkListItem): string {
    return work.businessCampaignId
      ? this.i18n.translate('workCreate.clashCampaign', {
          name: this.customerName(),
          campaign: work.campaignCode ?? '',
        })
      : this.i18n.translate('workCreate.clash', {
          due: work.effectiveDeadline
            ? showDay(work.effectiveDeadline)
            : this.localization.workCreate.noDue,
        });
  }

  protected submit(again = false): void {
    this.attempted.set(true);
    const type = this.type();
    const day = parseDay(this.due());
    const assignee = this.self() ?? this.member();
    if (
      this.saving() ||
      this.blocked() ||
      !type ||
      !assignee ||
      !day ||
      this.dueError() ||
      this.titleError() ||
      !this.customerReady()
    ) {
      return;
    }
    const title = this.title().trim() || this.autoTitle();
    this.saving.set(true);
    this.errorText.set(null);
    this.works
      .create({
        title,
        workTypeId: type.id,
        assigneeEmployeeId: assignee.id,
        priority: 'Medium',
        plannedEndDate: day,
        ...(this.description().trim() ? { description: this.description().trim() } : {}),
        ...this.customerFields(),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (work) => {
          this.saving.set(false);
          const message = this.i18n.translate(
            this.team() ? 'workCreate.assignedToast' : 'workCreate.createdToast',
            {
              name: this.member()?.fullName ?? '',
              work: [work.code, type.name, this.customerName()].filter(Boolean).join(' · '),
              due: showDay(day),
            },
          );
          if (again) this.startNext(message);
          this.created.emit({ message, again });
        },
        error: (error: unknown) => {
          this.saving.set(false);
          const text = this.localization.workCreate.errors;
          const status = error instanceof HttpErrorResponse ? error.status : 0;
          this.errorText.set(
            status === 403 ? text.denied : status === 400 ? text.invalid : text.generic,
          );
        },
      });
  }

  /** The type and the due date stay for the next customer. */
  private startNext(message: string): void {
    this.made.set(message);
    this.customer.set(null);
    this.title.set('');
    this.description.set('');
    this.attempted.set(false);
  }

  private customerFields(): Partial<CreateWorkRequest> {
    const choice = this.customer();
    if (!choice || choice.kind === 'none') return {};
    const { name, cif, phone } =
      choice.kind === 'known'
        ? choice.customer
        : { name: choice.name.trim(), cif: choice.cif.trim(), phone: cleanPhone(choice.phone) };
    return {
      ...(name ? { customerName: name } : {}),
      ...(cif ? { customerCif: cif } : {}),
      ...(phone ? { customerPhone: phone } : {}),
    };
  }

  private openWorksOf(customer: KnownCustomer) {
    return this.works
      .list({
        keyword: customer.cif ?? customer.phone ?? customer.name ?? '',
        includeCampaignCustomers: true,
        sort: 'URGENCY',
        pageSize: 100,
      })
      .pipe(
        map((page) => page.items.filter((work) => isOpen(work) && isSameCustomer(work, customer))),
        catchError(() => of([])),
      );
  }
}
