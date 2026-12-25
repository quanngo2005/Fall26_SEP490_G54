import { Component, input, output, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import {
  RankingBoardCriterion,
  RankingBoardStaffRow,
  RankingTierCode,
} from '../../../../core/evaluation.models';
import { LocalizedComponent } from '../../../../core/i18n/localized.component';
import { StatusBadgeComponent } from '../../../../shared/ui';
import { allowedCalibrationTiers, TIER_ORDER } from '../../evaluation-lifecycle.utils';

export type ScoreOrder = 'desc' | 'asc';

export type CompositeSort = 'none' | 'scoreChange' | 'criteria' | 'risk';

export function compositeSortKey(row: RankingBoardStaffRow, sort: CompositeSort): number | null {
  switch (sort) {
    case 'none':
      return null;
    case 'scoreChange':
      return row.quantitativeScore.change === null ? null : Math.abs(row.quantitativeScore.change);
    case 'criteria':
      return row.achievedCriteria;
    case 'risk':
      return row.riskEventCount.value;
  }
}

export interface StaffTableRow {
  row: RankingBoardStaffRow;
  finalTier: RankingTierCode | null;
  reason: string;
  isChanged: boolean;
  isReasonMissing: boolean;
  canAdjust: boolean;
}

export const TIER_CLASS: Record<RankingTierCode, string> = {
  A1: 'tier-a',
  A2: 'tier-a',
  A3: 'tier-a',
  B: 'tier-b',
  C: 'tier-c',
};

@Component({
  selector: 'app-department-ranking-staff-table',
  standalone: true,
  imports: [CommonModule, StatusBadgeComponent],
  templateUrl: './department-ranking-staff-table.component.html',
  styleUrls: [
    '../../../../shared/ui/ui-controls.scss',
    '../../../../shared/ui/workspace-page.scss',
    '../department-ranking.component.scss',
    '../department-ranking.component.part2.scss',
    '../department-ranking.popup.scss',
    '../../evaluations.layout.scss',
  ],
})
export class DepartmentRankingStaffTableComponent extends LocalizedComponent {
  readonly rows = input.required<StaffTableRow[]>();
  readonly showTiers = input<boolean>(true);
  readonly adjusting = input<boolean>(false);
  readonly editable = input<boolean>(false);

  readonly tierChange = output<{ row: RankingBoardStaffRow; tier: RankingTierCode }>();
  readonly reasonChange = output<{ row: RankingBoardStaffRow; reason: string }>();
  readonly openEmployee = output<RankingBoardStaffRow>();

  readonly editingReasonItem = signal<StaffTableRow | null>(null);
  readonly reasonDraft = signal<string>('');

  get emptyValue(): string {
    return this.localization.evaluations.emptyValue;
  }

  formatNumber(value: number, maxDecimals?: number): string {
    return this.i18n.formatNumber(value, maxDecimals);
  }

  onTierSelected(row: RankingBoardStaffRow, event: Event): void {
    const tier = (event.target as HTMLSelectElement).value as RankingTierCode;
    this.tierChange.emit({ row, tier });
  }

  onReasonInput(row: RankingBoardStaffRow, event: Event): void {
    const reason = (event.target as HTMLInputElement).value;
    this.reasonChange.emit({ row, reason });
  }

  openReasonModal(item: StaffTableRow): void {
    this.editingReasonItem.set(item);
    this.reasonDraft.set(item.reason ?? '');
  }

  closeReasonModal(): void {
    this.editingReasonItem.set(null);
    this.reasonDraft.set('');
  }

  onReasonDraftInput(value: string): void {
    this.reasonDraft.set(value);
  }

  confirmReasonModal(): void {
    const item = this.editingReasonItem();
    if (!item) return;
    this.reasonChange.emit({ row: item.row, reason: this.reasonDraft().trim() });
    this.closeReasonModal();
  }

  onTimeText(row: RankingBoardStaffRow): string {
    return this.localization.evaluations.departmentRanking.hoverOnTime
      .replace('{onTime}', String(row.onTimeCompletedCount))
      .replace('{total}', String(row.completedWithDeadlineCount));
  }

  criteriaTitleText(row: RankingBoardStaffRow): string {
    return this.localization.evaluations.departmentRanking.hoverCriteria
      .replace('{achieved}', String(row.achievedCriteria ?? this.emptyValue))
      .replace('{total}', String(row.totalCriteria));
  }

  riskTitleText(row: RankingBoardStaffRow): string {
    return this.localization.evaluations.departmentRanking.hoverRiskTitle.replace(
      '{count}',
      String(row.riskEvents.length),
    );
  }

  incentiveCount(row: RankingBoardStaffRow): number {
    return (
      row.incentiveKpiCount ??
      row.criteria.filter((criterion) => criterion.isIncentiveEligible).length
    );
  }

  incentiveCriteria(row: RankingBoardStaffRow) {
    return row.criteria.filter((criterion) => criterion.isIncentiveEligible);
  }

  incentiveTitleText(row: RankingBoardStaffRow): string {
    return this.localization.evaluations.departmentRanking.hoverIncentiveTitle.replace(
      '{count}',
      String(this.incentiveCount(row)),
    );
  }

  isFocusCriterion(row: RankingBoardStaffRow, criterion: RankingBoardCriterion): boolean {
    return (row.focusKpiDetails ?? []).some((f) => f.kpiName === criterion.kpiName);
  }

  placePopup(event: MouseEvent, popup: HTMLElement): void {
    const anchor = (event.currentTarget as HTMLElement).getBoundingClientRect();
    const maxPopupHeight = Math.min(360, window.innerHeight * 0.65);
    const spaceBelow = window.innerHeight - anchor.bottom - 8;
    const spaceAbove = anchor.top - 8;

    let top = anchor.bottom + 2;
    if (spaceBelow < maxPopupHeight && spaceAbove > spaceBelow) {
      top = Math.max(8, anchor.top - Math.min(maxPopupHeight, spaceAbove) - 2);
    } else {
      top = Math.min(top, Math.max(8, window.innerHeight - maxPopupHeight - 8));
    }

    const popupWidth = popup.classList.contains('hover-popup-wide') ? 420 : 240;
    const clampedRight = Math.max(popupWidth + 12, Math.min(anchor.right, window.innerWidth - 12));
    popup.style.top = `${top}px`;
    popup.style.left = `${clampedRight}px`;
    popup.style.transform = 'translateX(-100%)';
  }

  deltaTone(delta: number | null, higherIsBetter: boolean): 'good' | 'bad' | null {
    if (delta === null || delta === 0) return null;
    return delta > 0 === higherIsBetter ? 'good' : 'bad';
  }

  tierClass(tier: RankingTierCode | null): string {
    return tier ? TIER_CLASS[tier] : '';
  }

  isTierLocked(row: RankingBoardStaffRow, tier: RankingTierCode): boolean {
    if (!row.maxAllowedTier) return false;
    const rankOrder: Record<RankingTierCode, number> = {
      A1: 1,
      A2: 2,
      A3: 3,
      B: 4,
      C: 5,
    };
    return rankOrder[tier] < rankOrder[row.maxAllowedTier];
  }

  /** Tiers the calibration may pick; the current tier stays listed (disabled) when it is outside them. */
  tierOptionsFor(item: StaffTableRow): RankingTierCode[] {
    const allowed = this.allowedTiers(item.row);
    const current = item.finalTier;
    return current && !allowed.includes(current)
      ? TIER_ORDER.filter((tier) => tier === current || allowed.includes(tier))
      : allowed;
  }

  isTierAllowed(row: RankingBoardStaffRow, tier: RankingTierCode): boolean {
    return this.allowedTiers(row).includes(tier);
  }

  /** Score tier, cap, system tier and calibrated tier, then why the focus gate is pending. */
  tierExplanation(row: RankingBoardStaffRow): string {
    const explanation = this.i18n.translate('evaluations.lifecycle.tierExplain', {
      score: row.scoreTier ?? this.emptyValue,
      cap: row.tierCap ?? this.emptyValue,
      system: row.systemTier ?? this.emptyValue,
      final: row.finalTier ?? this.emptyValue,
    });
    return row.focusPendingReason ? `${explanation}\n${row.focusPendingReason}` : explanation;
  }

  private allowedTiers(row: RankingBoardStaffRow): RankingTierCode[] {
    return allowedCalibrationTiers(row.systemTier, row.tierCap ?? row.maxAllowedTier);
  }

  focusGateTooltip(row: RankingBoardStaffRow): string {
    const met = row.focusKpisMet ?? 0;
    const total = row.focusKpisTotal ?? 0;
    return this.i18n.translate('evaluations.departmentRanking.focusOverrideWarning', {
      met,
      total,
    });
  }
}
