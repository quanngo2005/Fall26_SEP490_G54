import { Component, computed, input } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { AppNumberPipe } from '../../pipes';
import { PaceStatus } from '../../../core/my-targets.models';
import { PaceBarKind } from '../target-shared.models';

/**
 * Progress bar with a black expected-pace tick, colored by the pace status the API returned. A balance KPI (D2) has no tick and shows "level x%" instead of a gap; a ratio KPI shows a simple
 * above/below-threshold check instead of a percentage bar.
 */
@Component({
  selector: 'app-pace-bar',
  standalone: true,
  imports: [AppNumberPipe],
  templateUrl: './pace-bar.component.html',
  styleUrl: './pace-bar.component.scss',
})
export class PaceBarComponent extends LocalizedComponent {
  readonly kind = input<PaceBarKind>('NORMAL');
  /** % of target achieved so far (0-100+), null without a rate. Ignored for `RATIO`. */
  readonly progressPercent = input<number | null>(0);
  /** Where the black tick sits, as % of target expected by now. No tick when null. Ignored for `BALANCE`/`RATIO`. */
  readonly expectedPacePercent = input<number | null>(null);
  readonly status = input<PaceStatus>('ON_TRACK');
  /** Current balance level, shown instead of a gap for a `BALANCE` KPI. */
  readonly balanceLevelPercent = input(0);
  /** Whether the ratio KPI is above its threshold, for `RATIO`. */
  readonly ratioAboveThreshold = input(false);

  protected readonly text = computed(() => this.localization.targetShared.paceBar);

  protected readonly fillPercent = computed(() =>
    Math.max(0, Math.min(100, this.progressPercent() ?? 0)),
  );

  protected readonly tickPercent = computed(() =>
    Math.max(0, Math.min(100, this.expectedPacePercent() ?? 0)),
  );
}
