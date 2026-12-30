import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  AchievementLevel,
  achievementLevelOf,
  formatExactKpiValue,
  formatSigned,
  formatValue,
  NOT_AVAILABLE,
  toneOf,
} from './performance-display';
import {
  PerfFilterDropdownComponent,
  PerfFilterOption,
} from './performance-filter-dropdown.component';

/** Normalized KPI row accepted by both Branch Performance and Department Performance. */
export interface PerfKpiRow {
  readonly kpiDefinitionId: string;
  readonly code: string;
  readonly name: string;
  readonly unit: string;
  readonly direction: string;
  readonly targetValue: number;
  readonly actualValue: number | null;
  readonly campaignActualValue?: number | null;
  readonly achievementPercent: number | null;
  readonly previousAchievementPercent?: number | null;
  readonly achievementChange?: number | null;
  readonly weight?: number | null;
  readonly score?: number | null;
  readonly previousScore?: number | null;
}

export interface PerfKpiGroup {
  readonly name: string | null;
  readonly displayOrder: number;
  readonly weightPercent?: number | null;
  readonly weights?: readonly {
    jobPositionId: string;
    jobPositionTitle: string;
    weightPercent: number;
  }[];
  readonly score?: number | null;
  readonly scoreDelta?: number | null;
  readonly kpis: readonly PerfKpiRow[];
}

export interface DeptRiskChip {
  readonly employeeCode: string;
  readonly count: number;
}

export interface DeptRiskSummary {
  readonly totalEvents: number;
  readonly totalPenalty: number;
  readonly chips: readonly DeptRiskChip[];
}

type KpiSortMode = 'default' | 'rateDesc' | 'rateAsc' | 'deltaAbsDesc' | 'deltaAsc';

/**
 * Redesigned KPI Group Table serving BOTH:
 * - Branch Performance (`showScore = false`, 7 cols):
 *   `Chỉ tiêu | Kế hoạch | Từ thường xuyên | Từ chiến dịch | Tổng thực đạt | Tỷ lệ đạt | So kỳ trước`
 * - Department Performance (`showScore = true`, 8 cols):
 *   `Chỉ tiêu | Trọng số | Kế hoạch | Thường xuyên | Chiến dịch | Thực đạt | Tỷ lệ đạt | Điểm`
 *   with horizontal-scroll Risk Events strip & pinned Total Evaluation Score footer.
 */
@Component({
  selector: 'app-perf-kpi-group-table',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PerfFilterDropdownComponent],
  templateUrl: './performance-kpi-group-table.component.html',
  styleUrls: ['./performance-card.scss', './performance-kpi-group-table.component.scss'],
})
export class PerfKpiGroupTableComponent extends LocalizedComponent {
  readonly groups = input.required<readonly PerfKpiGroup[]>();
  readonly title = input<string>('');
  readonly focusKpiIds = input<ReadonlySet<string>>(new Set());
  readonly compareName = input<string | null>(null);
  readonly showCampaign = input<boolean>(true);
  readonly showScore = input<boolean>(false);
  readonly riskSummary = input<DeptRiskSummary | null>(null);
  readonly totalScore = input<number | null>(null);
  readonly totalScoreDelta = input<number | null>(null);
  readonly clickableRows = input<boolean>(false);

  readonly kpiSelected = output<PerfKpiRow>();

  protected readonly kpiTypeFilter = signal<string>('');
  protected readonly levelFilter = signal<string>('');
  protected readonly sortMode = signal<KpiSortMode>('rateDesc');

  protected readonly allKpis = computed(() => this.groups().flatMap((g) => g.kpis));

  protected readonly hasFilters = computed(() =>
    Boolean(this.kpiTypeFilter() || this.levelFilter() || this.sortMode() !== 'default'),
  );

  protected readonly hasActiveCriteriaFilters = computed(() =>
    Boolean(this.kpiTypeFilter() || this.levelFilter()),
  );

  protected readonly kpiTypeOptions = computed<PerfFilterOption[]>(() => {
    const bp = this.localization.branchPerformance;
    const all = this.allKpis();
    const focusSet = this.focusKpiIds();
    const focusCount = all.filter((k) => focusSet.has(k.kpiDefinitionId)).length;
    return [
      { value: '', label: bp.filterKpiAll, shortLabel: bp.filterAll, count: all.length },
      {
        value: 'focus',
        label: bp.filterKpiFocus,
        shortLabel: bp.filterKpiFocusShort,
        count: focusCount,
        star: true,
      },
      {
        value: 'normal',
        label: bp.filterKpiNormal,
        shortLabel: bp.filterKpiNormal,
        count: all.length - focusCount,
      },
    ];
  });

  protected readonly levelOptions = computed<PerfFilterOption[]>(() => {
    const bp = this.localization.branchPerformance;
    const all = this.allKpis();
    const countLevel = (lvl: AchievementLevel) =>
      all.filter((k) => achievementLevelOf(k.achievementPercent) === lvl).length;
    return [
      {
        value: '',
        label: bp.filterLevelAll,
        shortLabel: bp.filterAll,
        count: all.length,
        dividerAfter: true,
      },
      {
        value: 'high',
        label: bp.levelHigh,
        badgeText: '≥ 115%',
        badgeBg: '#efe9fd',
        badgeFg: '#6d28d9',
        count: countLevel('high'),
      },
      {
        value: 'met',
        label: bp.levelMet,
        badgeText: '≥ 100%',
        badgeBg: '#e0f3ec',
        badgeFg: '#047857',
        count: countLevel('met'),
      },
      {
        value: 'short',
        label: bp.levelShort,
        badgeText: '80–99%',
        badgeBg: '#fdeee2',
        badgeFg: '#b45309',
        count: countLevel('short'),
      },
      {
        value: 'far',
        label: bp.levelFar,
        badgeText: '< 80%',
        badgeBg: '#cf3341',
        badgeFg: '#ffffff',
        count: countLevel('far'),
      },
    ];
  });

  protected readonly sortOptions = computed<PerfFilterOption[]>(() => {
    const bp = this.localization.branchPerformance;
    return [
      { value: 'default', label: bp.sortDefault },
      { value: 'rateDesc', label: bp.sortRateDesc },
      { value: 'rateAsc', label: bp.sortRateAsc },
      { value: 'deltaAbsDesc', label: bp.sortDeltaAbsDesc },
      { value: 'deltaAsc', label: bp.sortDeltaAsc },
    ];
  });

  protected readonly filteredGroups = computed<PerfKpiGroup[]>(() => {
    const typeFilter = this.kpiTypeFilter();
    const lvlFilter = this.levelFilter();
    const sort = this.sortMode();
    const focusSet = this.focusKpiIds();

    return this.groups()
      .map((group) => {
        let rows = group.kpis.filter((k) => {
          const isFocus = focusSet.has(k.kpiDefinitionId);
          if (typeFilter === 'focus' && !isFocus) return false;
          if (typeFilter === 'normal' && isFocus) return false;
          if (lvlFilter && achievementLevelOf(k.achievementPercent) !== lvlFilter) return false;
          return true;
        });

        if (sort !== 'default') {
          rows = [...rows].sort((a, b) => this.compareRows(a, b, sort));
        }

        return { ...group, kpis: rows };
      })
      .filter((g) => g.kpis.length > 0);
  });

  protected readonly visibleKpiCount = computed(() =>
    this.filteredGroups().reduce((sum, g) => sum + g.kpis.length, 0),
  );

  protected readonly countPill = computed(() => {
    const total = this.allKpis().length;
    const shown = this.visibleKpiCount();
    if (this.hasActiveCriteriaFilters()) {
      return this.i18n.translate('branchPerformance.kpisFilteredCount', { shown, total });
    }
    if (this.showScore()) {
      return this.i18n.translate('branchPerformance.kpisCount', { count: total });
    }
    return this.i18n.translate('branchPerformance.groupsAndKpis', {
      groups: this.groups().length,
      kpis: total,
    });
  });

  protected clearFilters(): void {
    this.kpiTypeFilter.set('');
    this.levelFilter.set('');
    this.sortMode.set('default');
  }

  protected onSortChange(val: string): void {
    this.sortMode.set(val as KpiSortMode);
  }

  protected isFocus(kpi: PerfKpiRow): boolean {
    return this.focusKpiIds().has(kpi.kpiDefinitionId);
  }

  protected levelOf(kpi: PerfKpiRow): AchievementLevel | null {
    return achievementLevelOf(kpi.achievementPercent);
  }

  protected formatVal(value: number | null | undefined, unit: string): string {
    return formatExactKpiValue(this.i18n.currentLanguage(), value, unit);
  }

  protected targetText(kpi: PerfKpiRow): string {
    const text = this.formatVal(kpi.targetValue, kpi.unit);
    return kpi.direction === 'LOWER_BETTER' ? `≤ ${text}` : text;
  }

  protected regularActual(kpi: PerfKpiRow): number | null {
    if (kpi.actualValue == null) return null;
    if (kpi.campaignActualValue == null) return kpi.actualValue;
    return Math.max(0, kpi.actualValue - kpi.campaignActualValue);
  }

  protected formatPct(value: number | null | undefined): string {
    return value == null ? NOT_AVAILABLE : `${formatValue(this.i18n.currentLanguage(), value, 1)}%`;
  }

  protected formatPctChange(kpi: PerfKpiRow): string {
    const change = kpi.achievementChange;
    return change == null
      ? NOT_AVAILABLE
      : `${formatSigned(this.i18n.currentLanguage(), change, 1)}%`;
  }

  protected formatWeight(weight: number | null | undefined): string {
    return weight == null
      ? NOT_AVAILABLE
      : `${formatValue(this.i18n.currentLanguage(), weight, 0)}%`;
  }

  protected formatScore(score: number | null | undefined): string {
    if (score == null) return NOT_AVAILABLE;
    return `${formatValue(this.i18n.currentLanguage(), score, 2)} ${this.localization.branchPerformance.scoreUnitShort}`;
  }

  protected scoreDeltaOf(kpi: PerfKpiRow): number | null {
    if (kpi.score == null || kpi.previousScore == null) return null;
    return kpi.score - kpi.previousScore;
  }

  protected formatScoreDelta(delta: number | null | undefined): string {
    return delta == null ? '' : formatSigned(this.i18n.currentLanguage(), delta, 2);
  }

  protected groupWeight(group: PerfKpiGroup): number | null {
    if (group.weightPercent != null) return group.weightPercent;
    if (group.weights && group.weights.length > 0) {
      return group.weights.reduce((s, w) => s + w.weightPercent, 0) / group.weights.length;
    }
    return null;
  }

  protected groupWeightText(group: PerfKpiGroup): string {
    const w = this.groupWeight(group);
    if (w == null) return '';
    return this.i18n.translate('branchPerformance.weightGroupLabel', {
      weight: formatValue(this.i18n.currentLanguage(), w, 0),
    });
  }

  protected groupTitle(group: PerfKpiGroup): string {
    const name = group.name ?? this.localization.departmentPerformance.otherGroup;
    return this.i18n.translate('branchPerformance.groupItemCount', {
      name,
      count: group.kpis.length,
    });
  }

  protected riskCountLabel(count: number): string {
    return this.i18n.translate('branchPerformance.deptRiskCount', { count });
  }

  protected formatPenalty(penalty: number): string {
    return `−${formatValue(this.i18n.currentLanguage(), Math.abs(penalty), 2)} ${this.localization.branchPerformance.scoreUnitShort}`;
  }

  protected tone(val: number | null | undefined): string {
    return toneOf(val) ?? '';
  }

  protected onRowClick(kpi: PerfKpiRow): void {
    if (this.clickableRows()) {
      this.kpiSelected.emit(kpi);
    }
  }

  private compareRows(a: PerfKpiRow, b: PerfKpiRow, mode: KpiSortMode): number {
    if (mode === 'rateDesc' || mode === 'rateAsc') {
      const ra = a.achievementPercent;
      const rb = b.achievementPercent;
      if (ra == null && rb == null) return 0;
      if (ra == null) return 1;
      if (rb == null) return -1;
      return mode === 'rateDesc' ? rb - ra : ra - rb;
    }
    const da = a.achievementChange;
    const db = b.achievementChange;
    if (da == null && db == null) return 0;
    if (da == null) return 1;
    if (db == null) return -1;
    return mode === 'deltaAbsDesc' ? Math.abs(db) - Math.abs(da) : da - db;
  }
}
