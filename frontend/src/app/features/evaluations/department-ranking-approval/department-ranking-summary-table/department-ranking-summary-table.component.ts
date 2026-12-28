import { CommonModule } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { CalibrationEmployeeRow, RankingTierCode } from '../../../../core/evaluation.models';
import { LocalizedComponent } from '../../../../core/i18n/localized.component';
import { StatusBadgeComponent } from '../../../../shared/ui';

export interface SummaryTableEmployeeItem {
  emp: CalibrationEmployeeRow;
  scoreDelta: number | null;
  draftTier: RankingTierCode | null;
  draftReason: string;
  isTierChanged: boolean;
  lockedTiers: readonly RankingTierCode[];
  /** False when published or without a system tier: the tier shows as a badge. */
  canAdjust: boolean;
  achievedCriteria: number | null;
  totalCriteria: number | null;
  incentiveKpiCount: number | null;
  riskEventCount: number | null;
}

export interface SummaryStatusLabels {
  draft: string;
  calculated: string;
  submitted: string;
  disputed: string;
  final: string;
  notStarted: string;
}

const DEFAULT_STATUS_LABELS: SummaryStatusLabels = {
  draft: 'Nháp',
  calculated: 'Đã tính điểm',
  submitted: 'Đã nộp BM',
  disputed: 'Đang khiếu nại',
  final: 'Đã chốt',
  notStarted: 'Chưa chốt',
};

@Component({
  selector: 'app-department-ranking-summary-table',
  standalone: true,
  imports: [CommonModule, StatusBadgeComponent],
  templateUrl: './department-ranking-summary-table.component.html',
  styleUrls: ['./department-ranking-summary-table.component.scss'],
})
export class DepartmentRankingSummaryTableComponent extends LocalizedComponent {
  readonly departmentName = input<string>('');
  readonly items = input.required<SummaryTableEmployeeItem[]>();
  readonly isSubmitted = input<boolean>(false);
  readonly adjusting = input<boolean>(false);
  readonly locked = input<boolean>(false);
  readonly tierChoices = input<readonly RankingTierCode[]>(['A1', 'A2', 'A3', 'B', 'C']);
  readonly statusLabels = input<SummaryStatusLabels>(DEFAULT_STATUS_LABELS);
  readonly targetLabel = input<string>('Đạt chỉ tiêu');
  readonly incentiveLabel = input<string>('Thưởng chỉ tiêu');
  readonly riskLabel = input<string>('Sự kiện rủi ro');

  readonly openEmployee = output<string>();
  readonly openDepartment = output<void>();
  readonly tierChange = output<{ employeeId: string; tier: RankingTierCode }>();
  readonly reasonChange = output<{ employeeId: string; reason: string }>();

  readonly totalCount = computed(() => this.items().length);

  readonly rankedCount = computed(
    () =>
      this.items().filter(
        (item) =>
          item.emp.calibratedTier !== null &&
          item.emp.calibratedTier !== undefined &&
          item.emp.calibratedTier !== '',
      ).length,
  );

  readonly disputedCount = computed(
    () => this.items().filter((item) => item.emp.evaluationStatus === 'DISPUTED').length,
  );

  readonly tierSummary = computed(() => {
    const counts: Record<RankingTierCode, number> = { A1: 0, A2: 0, A3: 0, B: 0, C: 0 };
    if (!this.isSubmitted()) return counts;
    for (const item of this.items()) {
      const tier = item.draftTier;
      if (tier !== null && tier in counts) {
        counts[tier]++;
      }
    }
    return counts;
  });

  formatScore(score: number | null | undefined): string {
    if (score === null || score === undefined) return '-';
    return score.toLocaleString('vi-VN', {
      minimumFractionDigits: 1,
      maximumFractionDigits: 1,
    });
  }

  formatDelta(delta: number): string {
    const abs = Math.abs(delta).toLocaleString('vi-VN', {
      minimumFractionDigits: 1,
      maximumFractionDigits: 1,
    });
    return delta > 0 ? `▲ ${abs}` : `▼ ${abs}`;
  }

  tierBadgeClass(tier: string | null | undefined): string {
    const code = (tier || '').toUpperCase();
    if (code.startsWith('A')) return 'tier-badge tier-a';
    if (code === 'B') return 'tier-badge tier-b';
    if (code === 'C') return 'tier-badge tier-c';
    return 'tier-badge tier-empty';
  }

  /** Score tier, cap, system tier and calibrated tier of the row. */
  tierExplanation(emp: CalibrationEmployeeRow): string {
    const empty = this.localization.evaluations.emptyValue;
    return this.i18n.translate('evaluations.lifecycle.tierExplain', {
      score: emp.scoreTier ?? empty,
      cap: emp.tierCap ?? empty,
      system: emp.proposedTier ?? empty,
      final: emp.calibratedTier ?? empty,
    });
  }

  isTierLocked(item: SummaryTableEmployeeItem, tier: RankingTierCode): boolean {
    return item.lockedTiers.includes(tier);
  }

  onTierSelect(employeeId: string, event: Event): void {
    const tier = (event.target as HTMLSelectElement).value as RankingTierCode;
    this.tierChange.emit({ employeeId, tier });
  }

  onReasonInput(employeeId: string, event: Event): void {
    const reason = (event.target as HTMLInputElement).value;
    this.reasonChange.emit({ employeeId, reason });
  }
}
