import { CommonModule } from '@angular/common';
import { Component, input, output } from '@angular/core';
import { PeriodTierRatioSet, RankingTierCode } from '../../../../core/evaluation.models';
import { LayoutIconComponent } from '../../../../shared/layout/layout-icon.component';

export const STANDARD_RANKING_TIERS: readonly RankingTierCode[] = ['A1', 'A2', 'A3', 'B', 'C'];

export interface RankingBoardTierRow {
  tier: string;
  share: number | null;
  headcount: number | null;
  actualCount: number;
  actualPercent?: number;
  isOverTolerance?: boolean;
  isFilled: boolean;
  isFlex?: boolean;
}

export function countTiersFromList(
  tiers: readonly (string | null | undefined)[],
): Record<RankingTierCode, number> {
  const counts: Record<RankingTierCode, number> = { A1: 0, A2: 0, A3: 0, B: 0, C: 0 };
  for (const tier of tiers) {
    if (tier && tier in counts) {
      counts[tier as RankingTierCode]++;
    }
  }
  return counts;
}

export function buildDepartmentTierRows(
  targetRatios: PeriodTierRatioSet | null | undefined,
  actualCounts: Partial<Record<RankingTierCode, number>>,
  totalStaff: number,
  tolerancePercent = 5,
): RankingBoardTierRow[] {
  const ratioByTier: Record<RankingTierCode, number | null> = {
    A1: targetRatios?.a1Percent ?? null,
    A2: targetRatios?.a2Percent ?? null,
    A3: targetRatios?.a3Percent ?? null,
    B: targetRatios?.bPercent ?? null,
    C: targetRatios?.cPercent ?? null,
  };

  return STANDARD_RANKING_TIERS.map((tier) => {
    const share = ratioByTier[tier];
    const headcount =
      share !== null && totalStaff > 0 ? Math.round((totalStaff * share) / 100) : null;
    const actualCount = actualCounts[tier] ?? 0;
    const actualPercent = totalStaff > 0 ? Math.round((actualCount / totalStaff) * 1000) / 10 : 0;
    const isOverTolerance = share !== null && actualPercent > share + Math.max(0, tolerancePercent);
    return {
      tier,
      share,
      headcount,
      actualCount,
      actualPercent,
      isOverTolerance,
      isFilled: true,
      isFlex: !tier.startsWith('A'),
    };
  });
}

@Component({
  selector: 'app-department-ranking-tier-table',
  standalone: true,
  imports: [CommonModule, LayoutIconComponent],
  templateUrl: './department-ranking-tier-table.component.html',
  styleUrls: ['./department-ranking-tier-table.component.scss'],
})
export class DepartmentRankingTierTableComponent {
  readonly title = input<string>('Bảng phân bổ chỉ tiêu (Slot Quota)');
  readonly tierTableRows = input.required<RankingBoardTierRow[]>();
  readonly totalSlots = input<number | string>('-');
  readonly totalActual = input<number | string>('-');
  readonly allSlotsFilled = input<boolean>(false);
  readonly sendBlockers = input<string[]>([]);
  readonly canSend = input<boolean>(true);
  readonly showBlockers = input<boolean>(true);
  readonly emptyValue = input<string>('-');
  readonly editable = input<boolean>(false);

  readonly headcountChange = output<{ tier: string; headcount: number | null }>();

  formatNumber(val: number | null, decimals = 0): string {
    if (val === null || val === undefined) return this.emptyValue();
    return val.toLocaleString('vi-VN', {
      minimumFractionDigits: decimals,
      maximumFractionDigits: decimals,
    });
  }

  onHeadcountInput(tier: string, event: Event): void {
    const raw = (event.target as HTMLInputElement).value;
    const num = raw === '' ? null : Math.max(0, parseInt(raw, 10) || 0);
    this.headcountChange.emit({ tier, headcount: num });
  }

  tierClass(tier: string): string {
    const code = tier.toUpperCase();
    if (code.startsWith('A')) return 'tier-a';
    if (code.startsWith('B')) return 'tier-b';
    return 'tier-c';
  }
}
