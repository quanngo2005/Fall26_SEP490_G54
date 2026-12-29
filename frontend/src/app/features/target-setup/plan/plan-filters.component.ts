import { ChangeDetectionStrategy, Component, computed, input, model } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { SelectOption, UiSelectComponent } from '../../../shared/ui';

/** A status with the number of rows a click on it leaves. */
export interface FilterSegment {
  id: string;
  label: string;
  n: number;
}

/** Rows left by every filter, of how many; `label` holds `{n}` and `{total}`. */
export interface FilterResult {
  n: number;
  total: number;
  label: string;
}

/** Filters over a target table: search, status in one click, KPI group (when there are several), department or employee. */
@Component({
  selector: 'app-plan-filters',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [UiSelectComponent],
  templateUrl: './plan-filters.component.html',
  styleUrls: ['./plan-filters.component.scss', './plan-segments.scss'],
})
export class PlanFiltersComponent extends LocalizedComponent {
  readonly placeholder = input.required<string>();
  readonly segments = input.required<readonly FilterSegment[]>();
  readonly groups = input.required<readonly string[]>();
  readonly units = input.required<readonly SelectOption[]>();
  readonly unitLabel = input.required<string>();
  readonly result = input.required<FilterResult>();

  readonly query = model.required<string>();
  readonly status = model.required<string>();
  /** Picked KPI group and department or employee; empty for all. */
  readonly group = model.required<string>();
  readonly unit = model.required<string>();

  protected readonly active = computed(
    () => !!this.query().trim() || this.status() !== 'all' || !!this.group() || !!this.unit(),
  );
  protected readonly resultText = computed(() =>
    this.result()
      .label.replace('{n}', `${this.result().n}`)
      .replace('{total}', `${this.result().total}`),
  );

  protected get groupOptions(): SelectOption[] {
    return [this.everything, ...this.groups().map((g) => ({ value: g, label: g }))];
  }

  protected get unitOptions(): SelectOption[] {
    return [this.everything, ...this.units()];
  }

  private get everything(): SelectOption {
    return { value: '', label: this.localization.targetPlan.filters.all };
  }

  protected clear(): void {
    this.query.set('');
    this.status.set('all');
    this.group.set('');
    this.unit.set('');
  }
}
