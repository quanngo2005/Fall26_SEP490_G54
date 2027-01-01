import { Component, computed, input, output } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkColumn, WorkLoad } from '../../core/work.models';
import { StatusBadgeComponent } from '../../shared/ui';

export interface LoadPick {
  employeeId: string;
  column: WorkColumn | null;
}

/** "Việc đang mở theo người": one bar per employee, as long as their share of the busiest one. */
@Component({
  selector: 'app-work-load-chart',
  imports: [StatusBadgeComponent],
  templateUrl: './work-load-chart.component.html',
  styleUrl: './work-load-chart.component.scss',
})
export class WorkLoadChartComponent extends LocalizedComponent {
  readonly loads = input.required<readonly WorkLoad[]>();
  readonly selectedId = input('');
  readonly expanded = input(true);
  readonly pick = output<LoadPick>();

  protected readonly legend: readonly WorkColumn[] = ['NEW', 'DOING', 'REVIEW'];
  protected readonly rows = computed(() => {
    const loads = [...this.loads()].sort((a, b) => b.overdue - a.overdue || b.open - a.open);
    const max = Math.max(1, ...loads.map((load) => load.open));
    return loads.map((load) => ({
      load,
      width: (load.open * 100) / max,
      parts: [
        { column: 'NEW' as const, count: load.columnNew },
        { column: 'DOING' as const, count: load.columnDoing },
        { column: 'REVIEW' as const, count: load.columnReview },
      ].filter((part) => part.count > 0),
    }));
  });
}
