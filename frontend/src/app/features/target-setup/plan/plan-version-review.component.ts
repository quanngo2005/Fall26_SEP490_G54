import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  linkedSignal,
  OnInit,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { fromEvent, map } from 'rxjs';
import { BusinessDateService } from '../../../core/business-date.service';
import { ApiResponse } from '../../../core/api-response.model';
import { PlanVersionDetail, VersionReason } from '../../../core/target-plan.models';
import { TargetOverviewService } from '../../../core/target-overview.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import { ActionIconComponent } from '../../../shared/ui';
import { AdjustGridComponent } from '../adjust/adjust-grid.component';
import { AdjustSheetComponent } from '../adjust/adjust-sheet.component';
import { ReasonBarComponent, ReasonOption } from '../adjust/reason-bar.component';
import { clockOf } from './progress/plan-forecast';
import { ProgressText } from './progress/progress-text';
import { TargetPlanStore } from './target-plan.store';
import { openDocument, VersionDocumentComponent } from './version-document.component';
import { VERSION_KIND_ICONS, VERSION_REASON_ICONS } from './version-reason';
import {
  changedKpis,
  ChangedPeriod,
  changedPeriods,
  periodCode,
  VersionSheet,
} from './version-sheet';

/** KPIs opened at first: more would push the reason out of sight. */
const OPEN_AT_FIRST = 3;

/**
 * Last step of a version of the published plan: what it does to the branch and to every department, why, and the document
 * behind it. The page sends it (`apply`) to the managers of the departments it changes; once sent, the same view shows
 * who has confirmed.
 */
@Component({
  selector: 'app-plan-version-review',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ActionIconComponent,
    AdjustGridComponent,
    AdjustSheetComponent,
    ReasonBarComponent,
    VersionDocumentComponent,
  ],
  templateUrl: './plan-version-review.component.html',
  styleUrls: [
    './plan-version-review.component.scss',
    './plan-segments.scss',
    './progress/progress-levels.scss',
    '../plan-buttons.scss',
  ],
})
export class PlanVersionReviewComponent extends ProgressText implements OnInit {
  protected readonly store = inject(TargetPlanStore);
  private readonly date = inject(BusinessDateService);
  private readonly api = inject(TargetPlanService);
  private readonly overview = inject(TargetOverviewService);
  private readonly reasonCard = viewChild<ElementRef<HTMLElement>>('reasonCard');

  /** The version took effect or now waits for the managers: the page reloads the plan. */
  readonly applied = output<PlanVersionDetail>();

  /** Being sent: the button of the page waits. */
  readonly busy = signal(false);
  protected readonly uploading = signal(false);
  protected readonly reason = signal('');
  protected readonly note = signal('');
  protected readonly documentNumber = signal('');
  protected readonly documentDate = signal('');
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);
  /** Employees whose target is going to change, by the server's estimate; null while unknown. */
  protected readonly employees = signal<number | null>(null);

  protected readonly detail = computed(() => this.store.versionDetail()!);
  protected readonly editable = computed(() => this.detail().status === 'DRAFT');
  readonly hasChanges = computed(() => this.kpis().length > 0);

  private readonly kpis = computed(() => changedKpis(this.detail()));
  protected readonly periods = computed(() => changedPeriods(this.detail()));
  protected readonly period = linkedSignal<ChangedPeriod[], ChangedPeriod | null>({
    source: this.periods,
    computation: (periods, previous) =>
      periods.find((p) => previous?.value && periodCode(p) === periodCode(previous.value)) ??
      periods[0] ??
      null,
  });
  protected readonly sheet = computed(() => {
    const period = this.period();
    return period
      ? new VersionSheet(
          this.detail(),
          this.store.inEffect(),
          period,
          clockOf(this.detail().year, this.date.today()),
          {
            plan: this.localization.targetPlan,
            change: this.localization.targetChange,
            number: (v, unit) => this.num(v, unit),
            percent: (v) => this.percent(v),
            unit: (unit) => this.unitOf({ unit }),
          },
        )
      : null;
  });
  /** The KPIs on screen; the same text while only the document changes, so what was opened stays open. */
  private readonly shown = computed(
    () =>
      this.sheet()
        ?.kpis()
        .map((k) => k.kpiId)
        .join() ?? '',
  );
  protected readonly open = linkedSignal<string, ReadonlySet<string>>({
    source: this.shown,
    computation: (shown) => {
      const ids = shown.split(',');
      return new Set(ids.length > OPEN_AT_FIRST ? ids.slice(0, 1) : ids);
    },
  });
  /** The KPI the numbers at the top are about: the first new branch number, then the last one opened or closed. */
  private readonly picked = linkedSignal<string, string>({
    source: this.shown,
    computation: (shown) => {
      const sheet = this.sheet();
      const moved = sheet?.kpis().find((k) => {
        const f = sheet.figures(k, k.branch);
        return f.from !== f.to;
      });
      return moved?.kpiId ?? shown.split(',')[0];
    },
  });
  protected readonly rows = computed(() => this.sheet()?.rows(this.open()) ?? []);
  private readonly laptop = window.matchMedia('(max-width: 1580px)');
  private readonly narrow = toSignal(
    fromEvent<MediaQueryListEvent>(this.laptop, 'change').pipe(map((change) => change.matches)),
    { initialValue: this.laptop.matches },
  );
  protected readonly columns = computed(
    () => this.sheet()?.columns(this.periodText(this.period()!), this.narrow()) ?? [],
  );

  /** The branch number of the picked KPI, before and after. */
  protected readonly branch = computed(() => {
    const sheet = this.sheet();
    const kpi = sheet?.kpis().find((k) => k.kpiId === this.picked());
    if (!sheet || !kpi) {
      return null;
    }
    const f = sheet.figures(kpi, kpi.branch);
    return {
      name: sheet.kpis().length > 1 ? kpi.name : '',
      unit: this.unitOf(kpi),
      from: f.isNew ? '—' : this.num(f.from, kpi.unit),
      to: this.num(f.to, kpi.unit),
      actual: this.num(f.actual, kpi.unit),
      changed: f.from !== f.to || f.year.from !== f.year.to,
    };
  });
  protected readonly departments = computed(() => {
    const all = this.detail().departments;
    const changed = all.filter((d) => d.changed);
    return this.editable()
      ? { done: changed.length, total: all.length }
      : { done: changed.filter((d) => d.status === 'CONFIRMED').length, total: changed.length };
  });

  protected readonly kindIcons = VERSION_KIND_ICONS;
  protected readonly reasonIcons = VERSION_REASON_ICONS;
  protected readonly code = periodCode;
  protected readonly reasons = computed<ReasonOption[]>(() =>
    this.detail().reasons.map((id) => ({
      id,
      label: this.words.reasons[id],
      icon: VERSION_REASON_ICONS[id],
    })),
  );

  protected get words() {
    return this.localization.targetPlan.version;
  }

  ngOnInit(): void {
    if (this.hasChanges()) {
      this.api.versionImpact(this.detail().id).subscribe({
        next: (impact) =>
          this.employees.set(new Set(impact.employees.map((e) => e.employeeId)).size),
        error: (error: HttpErrorResponse) => this.fail(error),
      });
    }
  }

  /** "Quý 4", "Tháng 12", "Cả năm". */
  protected periodText(p: ChangedPeriod): string {
    return p.type === 'YEAR'
      ? this.text.wholeYear
      : (p.type === 'QUARTER' ? this.text.quarter : this.text.month).replace('{n}', `${p.index}`);
  }

  protected at(label: string): string {
    return label.replace('{period}', this.periodText(this.period()!).toLowerCase());
  }

  protected toggle(kpiId: string): void {
    const open = new Set(this.open());
    if (!open.delete(kpiId)) {
      open.add(kpiId);
    }
    this.open.set(open);
    this.picked.set(kpiId);
  }

  // ---------------------------------------------------------------- document

  protected saveFile(file: File): void {
    this.changeFile(this.api.saveVersionDocument(this.detail().id, file));
  }

  protected removeFile(): void {
    this.changeFile(this.api.deleteVersionDocument(this.detail().id));
  }

  private changeFile(request: ReturnType<TargetPlanService['saveVersionDocument']>): void {
    this.uploading.set(true);
    this.message.set(null);
    request.subscribe({
      next: (version) => {
        this.uploading.set(false);
        this.store.versionDetail.set(version);
      },
      error: (error: HttpErrorResponse) => this.fail(error),
    });
  }

  protected openFile(): void {
    this.api.versionDocument(this.detail().id).subscribe({
      next: (file) => openDocument(file, this.detail().document?.fileName ?? ''),
      error: () => this.message.set({ kind: 'error', text: this.words.document.openFailed }),
    });
  }

  // ---------------------------------------------------------------- sending

  apply(): void {
    if (this.busy()) {
      return;
    }
    const reasonType = this.reason() as VersionReason;
    const reason = this.note().trim();
    if (!reason || !this.detail().reasons.includes(reasonType)) {
      this.message.set({ kind: 'error', text: this.words.reasonRequired });
      this.reasonCard()?.nativeElement.scrollIntoView({ block: 'center', behavior: 'smooth' });
      return;
    }
    this.busy.set(true);
    this.message.set(null);
    this.api
      .applyVersion(this.detail().id, {
        reasonType,
        reason,
        documentNumber: this.documentNumber().trim() || null,
        documentDate: this.documentDate() || null,
      })
      .subscribe({
        next: (version) => {
          this.busy.set(false);
          this.store.notify(
            'ok',
            version.status === 'APPLIED' ? this.words.appliedDone : this.words.pendingDone,
          );
          this.applied.emit(version);
        },
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  protected remind(row: string): void {
    const { branchYearId } = this.detail();
    const departmentId = row.split('|')[1];
    if (!branchYearId || !departmentId) {
      return;
    }
    this.overview.remindDepartmentManager(branchYearId, departmentId).subscribe({
      next: () => this.store.notify('ok', this.words.reminded),
      error: (error: HttpErrorResponse) => this.fail(error),
    });
  }

  private fail(error: HttpErrorResponse): void {
    this.busy.set(false);
    this.uploading.set(false);
    const body = error.error as ApiResponse<unknown> | null;
    this.message.set({
      kind: 'error',
      text: body?.message || this.localization.targetPlan.loadFailed,
    });
  }
}
