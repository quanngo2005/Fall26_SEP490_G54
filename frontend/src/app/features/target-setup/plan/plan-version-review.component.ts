import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { ApiResponse } from '../../../core/api-response.model';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanVersionDetail, VersionImpact } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { TargetOverviewService } from '../../../core/target-overview.service';
import { TargetPlanStore } from './target-plan.store';

const percentNumber = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 1 });

/**
 * Last step of a version of the published plan (docs/plans/TARGET_LOCK_FLEX_PLAN.md, 8b/9d): the changes by
 * department and the estimate per employee, a reason, then apply (takes effect, or waits for the department
 * managers who already split the numbers to their staff). A version waiting for them lists who is left to confirm.
 */
@Component({
  selector: 'app-plan-version-review',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plan-version-review.component.html',
  styleUrls: ['../../../shared/ui/ui-controls.scss', './plan-version-review.component.scss'],
})
export class PlanVersionReviewComponent extends LocalizedComponent implements OnInit {
  protected readonly store = inject(TargetPlanStore);
  private readonly api = inject(TargetPlanService);
  private readonly overview = inject(TargetOverviewService);

  /** The version took effect or now waits for the managers: the page reloads the plan. */
  readonly applied = output<PlanVersionDetail>();

  protected readonly impact = signal<VersionImpact | null>(null);
  protected readonly reason = signal('');
  protected readonly busy = signal(false);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);

  protected readonly detail = this.store.versionDetail;
  protected readonly waiting = computed(() =>
    (this.detail()?.departments ?? []).filter((d) => d.status === 'WAITING_DM'),
  );

  ngOnInit(): void {
    if (this.store.isDraft()) {
      this.loadImpact();
    }
  }

  /** A number of the impact tables, in the unit of its KPI; a change in full, so a small one shows. */
  protected amount(kpiId: string, value: number, full = true): string {
    const kpi = this.store.kpis().find((k) => k.kpiId === kpiId);
    return kpi ? this.store[full ? 'raw' : 'format'](value, kpi.unit) : `${value}`;
  }

  /** "2026-Q4" and "2026-12" in words. */
  protected period(code: string): string {
    const [, year, quarter, month] = /^(\d{4})(?:-Q(\d)|-M?(\d{1,2}))?$/.exec(code) ?? [];
    const { quarterN, monthN } = this.localization.targetPlan.col;
    if (!quarter && !month) {
      return code;
    }
    return `${quarter ? quarterN.replace('{n}', quarter) : monthN.replace('{n}', `${+month}`)}/${year}`;
  }

  protected percent(value: number | null): string {
    return value === null ? '—' : `${percentNumber.format(value)}%`;
  }

  private loadImpact(): void {
    const id = this.detail()?.id;
    if (!id) {
      return;
    }
    this.busy.set(true);
    this.api.versionImpact(id).subscribe({
      next: (impact) => {
        this.impact.set(impact);
        this.busy.set(false);
      },
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  protected apply(): void {
    const id = this.detail()?.id;
    const reason = this.reason().trim();
    if (!id) {
      return;
    }
    const text = this.localization.targetPlan.version;
    if (!reason) {
      this.message.set({ kind: 'error', text: text.reasonRequired });
      return;
    }
    this.busy.set(true);
    this.api.applyVersion(id, reason).subscribe({
      next: (version) => {
        this.busy.set(false);
        this.store.notify('ok', version.status === 'APPLIED' ? text.appliedDone : text.pendingDone);
        this.applied.emit(version);
      },
      error: (e: HttpErrorResponse) => this.fail(e),
    });
  }

  protected remind(departmentId: string): void {
    const branchYearId = this.detail()?.branchYearId;
    if (!branchYearId) {
      return;
    }
    this.overview.remindDepartmentManager(branchYearId, departmentId).subscribe({
      next: () =>
        this.message.set({ kind: 'ok', text: this.localization.targetPlan.version.reminded }),
      error: (e: HttpErrorResponse) => this.fail(e),
    });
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
