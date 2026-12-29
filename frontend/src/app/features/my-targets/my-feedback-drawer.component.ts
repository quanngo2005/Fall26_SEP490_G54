import {
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ApiResponse } from '../../core/api-response.model';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { MyTargetFeedback, MyTargetKpi } from '../../core/my-targets.models';
import { MyTargetsService } from '../../core/my-targets.service';
import { RightDrawerComponent } from '../../shared/target/right-drawer/right-drawer.component';
import { ActionIconComponent } from '../../shared/ui';
import { isBalance, isSplit, wholeOf } from '../target-setup/plan/plan-engine';
import { fromInput, toShown, unitName } from '../target-setup/plan/plan-number';
import { MAX_FEEDBACK_REASON_LENGTH } from './my-targets.utils';

const QUARTERS = [0, 1, 2, 3] as const;
/** The box of the year, after those of the quarters. */
const YEAR = 4;

/** E2: what an employee says about a target, with the numbers they propose, and what was said before. */
@Component({
  selector: 'app-my-feedback-drawer',
  imports: [RightDrawerComponent, ActionIconComponent],
  templateUrl: './my-feedback-drawer.component.html',
  styleUrls: ['./my-feedback-drawer.component.scss', '../target-setup/plan-buttons.scss'],
})
export class MyFeedbackDrawerComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(MyTargetsService);
  private readonly destroyRef = inject(DestroyRef);

  readonly kpi = input.required<MyTargetKpi>();
  readonly year = input.required<number>();
  readonly manager = input<string | null>(null);

  readonly closed = output<void>();
  readonly sent = output<void>();

  protected readonly quarters = QUARTERS;
  protected readonly boxes = [...QUARTERS, YEAR];
  protected readonly maxReason = MAX_FEEDBACK_REASON_LENGTH;
  protected readonly typed = signal<readonly string[]>(['', '', '', '', '']);
  protected readonly reason = signal('');
  protected readonly sending = signal(false);
  protected readonly error = signal('');
  /** Null while loading. */
  protected readonly history = signal<MyTargetFeedback[] | null>(null);
  protected readonly historyFailed = signal(false);

  protected get t() {
    return this.localization.targetEmp;
  }

  protected readonly assigned = computed(() => {
    const k = this.kpi();
    return [k.q1, k.q2, k.q3, k.q4, k.year];
  });
  protected readonly lastYear = computed(() => {
    const k = this.kpi();
    return [...QUARTERS.map((q) => k.previousYearQuarters[q] ?? null), k.previousYearActual];
  });
  protected readonly secondary = computed(() => {
    const extra = this.kpi().secondary;
    return extra ? [...extra.quarters, extra.year] : null;
  });

  ngOnInit(): void {
    this.api
      .myFeedback(this.year(), this.kpi().kpiId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) => this.history.set(list),
        error: () => this.historyFailed.set(true),
      });
  }

  protected number(value: number | null): string {
    return value === null ? '—' : toShown(value, this.kpi().unit, 'trieu');
  }

  protected added(value: number): string {
    return value ? `+${this.number(value)}` : '';
  }

  protected unit(): string {
    return unitName(this.kpi().unit, 'trieu', this.localization.targetPlan);
  }

  protected periodName(box: number): string {
    return box === YEAR ? this.t.colYearPlain : this.t.quarterN.replace('{n}', `${box + 1}`);
  }

  /** What each box stands for while it is empty: the quarters that stay and the year they make. */
  protected readonly made = computed(() => {
    const proposal = this.read();
    return typeof proposal === 'string' ? [] : proposal.map((v) => this.number(v));
  });

  protected type(box: number, text: string): void {
    this.error.set('');
    this.typed.update((all) => all.map((v, i) => (i === box ? text : v)));
  }

  /** "Quý 1: 27 → 22", for every number proposed. */
  protected proposals(f: MyTargetFeedback): { name: string; from: string; to: string }[] {
    const now = [...f.currentQuarters, f.currentYear];
    return [...f.proposedQuarters, f.proposedYear].flatMap((value, box) =>
      value === null || value === now[box]
        ? []
        : [{ name: this.periodName(box), from: this.number(now[box]), to: this.number(value) }],
    );
  }

  protected at(iso: string): string {
    return this.i18n.formatDate(iso, 'HH:mm DD/MM/YYYY');
  }

  protected send(): void {
    const reason = this.reason().trim();
    if (!reason || reason.length > MAX_FEEDBACK_REASON_LENGTH) {
      this.error.set(this.t.reasonError);
      return;
    }
    const proposal = this.read();
    if (typeof proposal === 'string') {
      this.error.set(proposal);
      return;
    }
    if (this.sending()) {
      return;
    }
    this.sending.set(true);
    const [proposedQ1, proposedQ2, proposedQ3, proposedQ4, proposedYear] = proposal;
    this.api
      .feedback(this.year(), {
        kpiId: this.kpi().kpiId,
        reason,
        proposedYear,
        proposedQ1,
        proposedQ2,
        proposedQ3,
        proposedQ4,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.sending.set(false);
          this.sent.emit();
        },
        error: (error: HttpErrorResponse) => {
          this.sending.set(false);
          const body = error.error as ApiResponse<unknown> | null;
          this.error.set(body?.message ?? this.t.actionFailed);
        },
      });
  }

  /**
   * The numbers to send, or what is wrong with them. Once a quarter is typed the others keep what was assigned and the
   * year follows from them, unless it was typed too.
   */
  private read(): (number | null)[] | string {
    const kpi = this.kpi();
    const values = this.typed().map((text) => fromInput(text, kpi.unit, 'trieu'));
    if (values.some((v) => v === undefined)) {
      return this.t.proposedInvalid;
    }
    const proposed = values as (number | null)[];
    const own = proposed.slice(0, YEAR);
    if (!isSplit(kpi) || own.every((v) => v === null)) {
      return proposed;
    }
    const quarters = own.map((v, q) => v ?? this.assigned()[q] ?? 0);
    const year = wholeOf(kpi, quarters)!;
    if (proposed[YEAR] !== null && proposed[YEAR] !== year) {
      return isBalance(kpi) ? this.t.proposedYearEnd : this.t.proposedSumMismatch;
    }
    return [...quarters, year];
  }
}
