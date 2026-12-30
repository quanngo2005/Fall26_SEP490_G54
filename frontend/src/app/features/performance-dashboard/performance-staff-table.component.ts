import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  formatExactKpiValue,
  formatSigned,
  formatValue,
  NOT_AVAILABLE,
  TIER_ORDER,
  tierMetaOf,
  toneOf,
} from './performance-display';
import {
  PerfFilterDropdownComponent,
  PerfFilterOption,
} from './performance-filter-dropdown.component';

export interface StaffFocusKpiDetail {
  readonly kpiName: string;
  readonly actualValue: number | null;
  readonly targetValue: number;
  readonly unit: string;
  readonly isAchieved: boolean;
}

export interface StaffBonusKpiDetail {
  readonly kpiName: string;
  readonly actualValue: number | null;
  readonly targetValue: number;
  readonly unit: string;
  readonly achievementPercent: number | null;
}

export interface StaffRiskEventDetail {
  readonly code: string;
  readonly description: string;
  readonly penaltyPoints?: number | null;
}

export interface PerfStaffRow {
  readonly employeeId: string;
  readonly employeeCode: string;
  readonly fullName: string;
  readonly groupScores: Readonly<Record<string, number | null>>;
  readonly weakestGroupName?: string | null;
  readonly focusMet: number | null;
  readonly focusTotal: number | null;
  readonly focusDetails?: readonly StaffFocusKpiDetail[];
  readonly bonusCount: number | null;
  readonly bonusDetails?: readonly StaffBonusKpiDetail[];
  readonly riskPenalty: number | null;
  readonly riskEvents?: readonly StaffRiskEventDetail[];
  readonly totalScore: number | null;
  readonly scoreDelta: number | null;
  readonly tierCode: string | null;
  readonly canOpenForm: boolean;
}

type StaffSortKey = 'scoreDesc' | 'scoreAsc' | 'deltaAsc' | 'code';

/**
 * Zone 3 Left card of Department Performance (`department-performance-main.svg` & `variation04.svg`):
 * 10-column single-line (30px) employee table with:
 * - Frozen left columns: `Mã NV` (mono) | `Nhân viên`
 * - Horizontally scrollable middle criteria-group columns (`Kinh doanh · Dịch vụ · Tuân thủ · ...`)
 *   with sticky left/right border separators (`#cbd5e1`)
 * - Frozen right columns: `Trọng tâm` (tooltip) | `Thưởng` (integer only, tooltip) | `Điểm trừ` (tooltip) |
 *   `Điểm đánh giá` (+ tight inline delta 8.5px) | `Xếp loại` (bordered light-tinted A1-C) | `›`.
 */
@Component({
  selector: 'app-perf-staff-table',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PerfFilterDropdownComponent],
  templateUrl: './performance-staff-table.component.html',
  styleUrls: ['./performance-card.scss', './performance-staff-table.component.scss'],
})
export class PerfStaffTableComponent extends LocalizedComponent {
  readonly rows = input.required<readonly PerfStaffRow[]>();
  readonly groupColumns = input.required<readonly string[]>();
  readonly hasCompare = input<boolean>(true);
  readonly weakThreshold = input<number>(85);

  readonly staffSelected = output<PerfStaffRow>();

  protected readonly keyword = signal('');
  protected readonly tierFilter = signal('');
  protected readonly sortBy = signal<StaffSortKey>('scoreDesc');

  protected readonly hasFilters = computed(() =>
    Boolean(this.keyword().trim() || this.tierFilter()),
  );

  protected readonly tierOptions = computed<PerfFilterOption[]>(() => {
    const bp = this.localization.branchPerformance;
    const all = this.rows();
    return [
      {
        value: '',
        label: bp.filterAll,
        shortLabel: bp.filterAll,
        count: all.length,
        dividerAfter: true,
      },
      ...TIER_ORDER.map((t) => ({
        value: t,
        label: `${t} · ${this.tierName(t)}`,
        shortLabel: t,
        count: all.filter((r) => r.tierCode === t).length,
      })),
    ];
  });

  protected readonly sortOptions = computed<PerfFilterOption[]>(() => {
    const bp = this.localization.branchPerformance;
    return [
      { value: 'scoreDesc', label: bp.staffSortScoreDesc },
      { value: 'scoreAsc', label: bp.staffSortScoreAsc },
      { value: 'deltaAsc', label: bp.staffSortDeltaAsc },
      { value: 'code', label: bp.staffSortCode },
    ];
  });

  protected readonly filteredRows = computed<PerfStaffRow[]>(() => {
    const kw = this.keyword().trim().toLowerCase();
    const tier = this.tierFilter();
    const sort = this.sortBy();

    const filtered = this.rows().filter((r) => {
      if (
        kw &&
        !r.employeeCode.toLowerCase().includes(kw) &&
        !r.fullName.toLowerCase().includes(kw)
      ) {
        return false;
      }
      if (tier && r.tierCode !== tier) return false;
      return true;
    });

    return [...filtered].sort((a, b) => this.compare(a, b, sort));
  });

  protected readonly countPill = computed(() =>
    this.i18n.translate('branchPerformance.staffCountPill', { count: this.filteredRows().length }),
  );

  protected onSearch(event: Event): void {
    this.keyword.set((event.target as HTMLInputElement).value);
  }

  protected onSortChange(val: string): void {
    this.sortBy.set(val as StaffSortKey);
  }

  protected clearFilters(): void {
    this.keyword.set('');
    this.tierFilter.set('');
  }

  protected scoreOf(val: number | null | undefined): string {
    return formatValue(this.i18n.currentLanguage(), val, 1);
  }

  protected deltaOf(val: number | null | undefined): string {
    return val == null ? '' : formatSigned(this.i18n.currentLanguage(), val, 1);
  }

  protected penaltyOf(val: number | null | undefined): string {
    if (val == null || val <= 0) return NOT_AVAILABLE;
    return `−${formatValue(this.i18n.currentLanguage(), Math.abs(val), 1)}`;
  }

  protected isWeakScore(row: PerfStaffRow, groupName: string): boolean {
    const score = row.groupScores[groupName];
    if (score == null) return false;
    if (row.weakestGroupName)
      return row.weakestGroupName === groupName && score < this.weakThreshold();
    return score < this.weakThreshold();
  }

  protected focusTone(row: PerfStaffRow): 'met' | 'short' | 'far' {
    if (row.focusTotal == null || row.focusTotal === 0 || row.focusMet == null) return 'short';
    if (row.focusMet >= row.focusTotal) return 'met';
    if (row.focusMet === 0) return 'far';
    return 'short';
  }

  protected tierStyle(code: string | null) {
    return tierMetaOf(code);
  }

  protected tone(val: number | null | undefined): string {
    return toneOf(val) ?? '';
  }

  protected focusTooltipHeader(row: PerfStaffRow): string {
    return this.i18n.translate('branchPerformance.staffTooltipFocusHeader', {
      code: row.employeeCode,
      name: row.fullName,
      met: row.focusMet ?? 0,
      total: row.focusTotal ?? 0,
    });
  }

  protected bonusTooltipHeader(row: PerfStaffRow): string {
    return this.i18n.translate('branchPerformance.staffTooltipBonusHeader', {
      code: row.employeeCode,
      name: row.fullName,
      count: row.bonusCount ?? 0,
    });
  }

  protected riskTooltipHeader(row: PerfStaffRow): string {
    return this.i18n.translate('branchPerformance.staffTooltipRiskHeader', {
      code: row.employeeCode,
      name: row.fullName,
      count: row.riskEvents?.length ?? 0,
      penalty: this.penaltyOf(row.riskPenalty),
    });
  }

  protected formatKpiPair(actual: number | null, target: number, unit: string): string {
    const lang = this.i18n.currentLanguage();
    return `${formatExactKpiValue(lang, actual, unit)} / ${formatExactKpiValue(lang, target, unit)}`;
  }

  protected tierName(code: 'A1' | 'A2' | 'A3' | 'B' | 'C'): string {
    const bp = this.localization.branchPerformance;
    switch (code) {
      case 'A1':
        return bp.tierNameA1;
      case 'A2':
        return bp.tierNameA2;
      case 'A3':
        return bp.tierNameA3;
      case 'B':
        return bp.tierNameB;
      case 'C':
        return bp.tierNameC;
    }
  }

  private compare(a: PerfStaffRow, b: PerfStaffRow, sort: StaffSortKey): number {
    if (sort === 'code') return a.employeeCode.localeCompare(b.employeeCode);
    if (sort === 'deltaAsc') {
      const da = a.scoreDelta ?? Number.POSITIVE_INFINITY;
      const db = b.scoreDelta ?? Number.POSITIVE_INFINITY;
      return da - db || a.employeeCode.localeCompare(b.employeeCode);
    }
    const sa = a.totalScore ?? -1;
    const sb = b.totalScore ?? -1;
    return sort === 'scoreDesc'
      ? sb - sa || a.employeeCode.localeCompare(b.employeeCode)
      : sa - sb || a.employeeCode.localeCompare(b.employeeCode);
  }
}
