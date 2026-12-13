import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { ApiResponse } from '../../../core/api-response.model';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import {
  PlanVersionDetail,
  VersionCellInput,
  VersionImpact,
  VersionKpi,
  VersionRow,
  VersionValue,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { TargetOverviewService } from '../../../core/target-overview.service';

/** A column of the editor: the year, a quarter (1-4) or a month (1-12). */
export interface EditorColumn {
  type: VersionCellInput['periodType'];
  index: number;
}

/** The number of a row at a column. */
export function versionValue(row: VersionRow, column: EditorColumn): VersionValue {
  switch (column.type) {
    case 'YEAR':
      return row.year;
    case 'QUARTER':
      return row.quarters[column.index - 1];
    default:
      return row.months[column.index - 1];
  }
}

/** Typed text as a number: Vietnamese grouping ("." thousands, "," decimals); null when not a number >= 0. */
export function parseAmount(text: string): number | null {
  const value = Number(text.trim().replace(/\./g, '').replace(',', '.'));
  return text.trim() !== '' && Number.isFinite(value) && value >= 0 ? value : null;
}

/**
 * BM edits a version of a published plan (docs/plans/TARGET_LOCK_FLEX_PLAN.md, 8b/9d): the year with its quarters,
 * then a quarter with its months. Closed periods are read-only; the server keeps every total equal to its closed
 * parts plus the edited ones. "Preview" lists the changes by department and the estimate per employee; applying
 * needs a reason and either takes effect or waits for the department managers.
 */
@Component({
  selector: 'app-plan-version-editor',
  templateUrl: './plan-version-editor.component.html',
  styleUrls: ['../../../shared/ui/ui-controls.scss', './plan-version-editor.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanVersionEditorComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(TargetPlanService);
  private readonly overview = inject(TargetOverviewService);

  readonly versionId = input.required<string>();
  readonly closed = output<void>();

  protected readonly version = signal<PlanVersionDetail | null>(null);
  protected readonly quarter = signal<number | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);
  protected readonly impact = signal<VersionImpact | null>(null);
  protected readonly reason = signal('');

  protected readonly isDraft = computed(() => this.version()?.status === 'DRAFT');

  protected readonly columns = computed<EditorColumn[]>(() => {
    const q = this.quarter();
    return q === null
      ? [
          { type: 'YEAR', index: 1 },
          ...[1, 2, 3, 4].map((i) => ({ type: 'QUARTER' as const, index: i })),
        ]
      : [
          { type: 'QUARTER', index: q },
          ...[1, 2, 3].map((m) => ({ type: 'MONTH' as const, index: (q - 1) * 3 + m })),
        ];
  });

  protected readonly departmentNames = computed(
    () => new Map((this.version()?.departments ?? []).map((d) => [d.departmentId, d.name])),
  );

  protected readonly waiting = computed(() =>
    (this.version()?.departments ?? []).filter((d) => d.status === 'WAITING_DM'),
  );

  ngOnInit(): void {
    this.busy.set(true);
    this.api.getVersion(this.versionId()).subscribe({
      next: (v) => this.loaded(v),
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  protected value(row: VersionRow, column: EditorColumn): VersionValue {
    return versionValue(row, column);
  }

  /** The branch row of a SUM KPI split by department follows the departments. */
  protected canEdit(kpi: VersionKpi, row: VersionRow, column: EditorColumn): boolean {
    const branchFollows =
      row.departmentId === null && kpi.aggregationType === 'SUM' && kpi.departments.length > 0;
    return this.isDraft() && !branchFollows && versionValue(row, column).editable;
  }

  protected columnLabel(column: EditorColumn): string {
    const text = this.localization.targetPlan.progress;
    if (column.type === 'YEAR') {
      return text.yearCol.replace('{year}', '' + (this.version()?.year ?? ''));
    }
    return (column.type === 'QUARTER' ? text.quarterCol : text.monthCol).replace(
      '{n}',
      '' + column.index,
    );
  }

  protected openQuarter(column: EditorColumn): void {
    if (column.type === 'QUARTER' && this.quarter() === null) {
      this.quarter.set(column.index);
    }
  }

  protected edit(kpi: VersionKpi, row: VersionRow, column: EditorColumn, text: string): void {
    const value = parseAmount(text);
    if (value === null || value === versionValue(row, column).value) {
      return;
    }
    this.busy.set(true);
    this.api
      .saveVersionCells(this.versionId(), [
        {
          kpiId: kpi.kpiId,
          departmentId: row.departmentId,
          periodType: column.type,
          index: column.index,
          value,
        },
      ])
      .subscribe({
        next: (v) => this.loaded(v),
        error: (e: HttpErrorResponse) => this.fail(e),
      });
  }

  protected preview(): void {
    this.busy.set(true);
    this.api.versionImpact(this.versionId()).subscribe({
      next: (impact) => {
        this.impact.set(impact);
        this.busy.set(false);
      },
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  protected apply(): void {
    const reason = this.reason().trim();
    if (!reason) {
      this.message.set({
        kind: 'error',
        text: this.localization.targetPlan.version.reasonRequired,
      });
      return;
    }
    this.busy.set(true);
    this.api.applyVersion(this.versionId(), reason).subscribe({
      next: (v) => {
        this.loaded(v);
        this.impact.set(null);
        const text = this.localization.targetPlan.version;
        this.message.set({
          kind: 'ok',
          text: v.status === 'APPLIED' ? text.appliedDone : text.pendingDone,
        });
      },
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  protected discard(): void {
    if (!window.confirm(this.localization.targetPlan.version.discardConfirm)) {
      return;
    }
    this.api.deleteVersion(this.versionId()).subscribe({
      next: () => this.closed.emit(),
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  protected remind(departmentId: string): void {
    const branchYearId = this.version()?.branchYearId;
    if (!branchYearId) {
      return;
    }
    this.overview.remindDepartmentManager(branchYearId, departmentId).subscribe({
      next: () =>
        this.message.set({ kind: 'ok', text: this.localization.targetPlan.version.reminded }),
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  private loaded(version: PlanVersionDetail): void {
    this.version.set(version);
    this.busy.set(false);
  }

  private fail(error: HttpErrorResponse): void {
    this.busy.set(false);
    const body = error.error as ApiResponse<unknown> | null;
    this.message.set({
      kind: 'error',
      text: body?.message || this.localization.targetPlan.loadFailed,
    });
  }
}
