import { CommonModule } from '@angular/common';
import { Component, input, output } from '@angular/core';
import { FocusKpiSummary } from '../../../../core/evaluation.models';

@Component({
  selector: 'app-ranking-focus-kpi-card',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './ranking-focus-kpi-card.component.html',
  styleUrls: ['./ranking-focus-kpi-card.component.scss'],
})
export class RankingFocusKpiCardComponent {
  readonly title = input<string>('KPI Trọng tâm của Kỳ');
  readonly badgeText = input<string>('');
  readonly kpis = input<FocusKpiSummary[]>([]);
  readonly emptyText = input<string>(
    'Chưa chọn KPI trọng tâm (không giới hạn điều kiện mở A2/A1).',
  );
  readonly editable = input<boolean>(false);
  readonly editing = input<boolean>(false);
  readonly saving = input<boolean>(false);
  readonly disabled = input<boolean>(false);
  readonly editTooltip = input<string>('');
  readonly availableKpis = input<FocusKpiSummary[]>([]);
  readonly selectedKpiIds = input<string[]>([]);
  readonly embedded = input<boolean>(false);

  readonly editStart = output<void>();
  readonly editCancel = output<void>();
  readonly editSave = output<void>();
  readonly toggleKpi = output<string>();

  resolvedBadgeText(): string {
    return this.badgeText() || `${this.kpis().length} KPI`;
  }

  isSelected(kpiId: string): boolean {
    return this.selectedKpiIds().includes(kpiId);
  }
}
