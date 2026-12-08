import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  output,
  signal,
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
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
  templateUrl: './employee-plan-review.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../target-setup/plan/target-plan-page.component.part2.scss',
    './employee-plan-review.component.scss',
  ],
})
export class EmployeePlanReviewComponent extends LocalizedComponent {
  protected readonly store = inject(EmployeePlanStore);

  readonly back = output<void>();
  readonly goStep = output<Step>();

  protected readonly confirming = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly reason = signal('');
  protected readonly reasonError = signal(false);

  /** KPIs whose employee years are missing or do not add up, and those whose quarters do not match the years. */
  protected readonly checks = computed(() => {
    this.store.version();
    const kpis = this.store.kpis();
    const yearOpen = kpis.filter((k) => !this.store.yearDone(k)).map((k) => k.code);
    const quarterOpen = kpis.filter((k) => !this.store.quarterDone(k)).map((k) => k.code);
    const suggested = this.store.counts().suggestedYear + this.store.counts().suggestedQuarter;
    return { yearOpen, quarterOpen, suggested, ready: !yearOpen.length && !quarterOpen.length };
  });

  protected readonly rows = computed(() => {
    this.store.version();
    return this.store.employees().map((e) => {
      const kpis = this.store.kpisOf(e.id);
      const set = kpis.filter((k) => this.store.yearOf(k, e.id) !== null).length;
      const suggested = kpis.reduce((n, k) => {
        const cell = this.store.cell(k, e.id);
        return (
          n +
          (cell?.year.source === 'SUGGESTED' ? 1 : 0) +
          (cell?.quarters.filter((q) => q.source === 'SUGGESTED').length ?? 0)
        );
      }, 0);
      const changed = kpis.some(
        (k) => this.store.dirty().has(k.kpiId) && this.store.cell(k, e.id) !== undefined,
      );
      return { ...e, kpis: kpis.length, set, suggested, changed };
    });
  });

  protected list(codes: string[]): string {
    return codes.length > 6
      ? `${codes.slice(0, 6).join(', ')} … (+${codes.length - 6})`
      : codes.join(', ');
  }

  protected askPublish(): void {
    this.error.set(null);
    if (!this.checks().ready) {
      this.error.set(this.localization.employeePlan.review.blocked);
      return;
    }
    this.confirming.set(true);
  }

  protected publish(): void {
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
