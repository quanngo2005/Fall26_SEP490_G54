import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  output,
  signal,
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ActionIconComponent } from '../../../shared/ui';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { EmployeePlanStore } from './employee-plan.store';

type Step = 'year' | 'quarter';

/**
 * Step 3 of the DM allocation: the checks that block publishing (years add up to the department, quarters match each
 * year), each employee's state, then publishing to the employees. After publishing, numbers changed on screen are
 * sent again with a required reason and the changed employees move to "reconfirm".
 */
@Component({
  selector: 'app-employee-plan-review',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActionIconComponent],
  templateUrl: './employee-plan-review.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../target-setup/plan/target-plan-page.component.part3.scss',
    './employee-plan-review.component.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeePlanReviewComponent extends LocalizedComponent {
  protected readonly store = inject(EmployeePlanStore);

  readonly goStep = output<Step>();
  /** "Open to fix": the step and the KPI code to search for. */
  readonly goKpi = output<{ step: Step; code: string }>();

  protected readonly confirming = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly reason = signal('');
  protected readonly reasonError = signal(false);
  protected readonly showMatched = signal(false);

  /** KPIs that block sending (year off or missing, quarters off), first; then the matched ones. */
  protected readonly kpiRows = computed(() => {
    this.store.version();
    const open = [];
    const matched = [];
    for (const k of this.store.kpis()) {
      const yearOk = this.store.yearDone(k);
      const quarterOk = this.store.quarterDone(k);
      if (yearOk && quarterOk) {
        matched.push(k.code);
        continue;
      }
      const gap = this.store.gap(k);
      open.push({
        kpi: k,
        gap,
        none: this.store.assigned(k).length === 0,
        easier: this.store.easier(k).length,
        step: (yearOk ? 'quarter' : 'year') as Step,
        canBalance: !!gap && (this.store.balanceChanges(k, 'KEEP_OWN')?.length ?? 0) > 0,
      });
    }
    return { open, matched };
  });

  protected readonly ready = computed(() => !this.kpiRows().open.length);

  protected readonly rows = computed(() => {
    this.store.version();
    return this.store.employees().map((e) => {
      const kpis = this.store.kpisOf(e.id);
      const set = kpis.filter((k) =>
        this.store.assigned(k).some((c) => c.employeeId === e.id),
      ).length;
      const changed = kpis.some((k) => this.store.isChanged(k, e.id));
      return { ...e, kpis: kpis.length, set, changed };
    });
  });

  protected readonly totals = computed(() =>
    this.rows().reduce((t, r) => ({ set: t.set + r.set, kpis: t.kpis + r.kpis }), {
      set: 0,
      kpis: 0,
    }),
  );

  protected balance(kpiId: string): void {
    const k = this.store.kpis().find((x) => x.kpiId === kpiId);
    if (k && this.store.balance(k, 'KEEP_OWN') === null) {
      this.store.notify('error', this.localization.employeePlan.balance.cannot);
    }
  }

  protected askPublish(): void {
    this.error.set(null);
    if (!this.ready()) {
      this.error.set(this.localization.employeePlan.review.blocked);
      return;
    }
    this.confirming.set(true);
  }

  protected publish(): void {
    // the second click of a double click comes before the button is disabled
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.store.publish().subscribe({
      next: () => this.done(this.localization.employeePlan.review.published),
      error: (error: HttpErrorResponse) => this.fail(error),
    });
  }

  protected sendAgain(): void {
    const reason = this.reason().trim();
    if (!reason) {
      this.reasonError.set(true);
      return;
    }
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.store.sendAgain(reason).subscribe({
      next: () => {
        this.reason.set('');
        this.done(this.localization.employeePlan.review.resent);
      },
      error: (error: HttpErrorResponse) => this.fail(error),
    });
  }

  private done(text: string): void {
    this.busy.set(false);
    this.confirming.set(false);
    this.store.notify('ok', text);
  }

  private fail(error: HttpErrorResponse): void {
    this.busy.set(false);
    this.confirming.set(false);
    this.store.notifyError(error);
  }
}
