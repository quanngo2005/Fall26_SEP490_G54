import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanCatalogKpi } from '../../../core/target-plan.models';

/**
 * Add KPI dialog: pick catalogue KPIs that are not in the plan yet and add them to the plan.
 */
@Component({
  selector: 'app-plan-add-kpi-modal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let text = localization.targetPlan.kpiModal;
<div class="backdrop" role="presentation" (click)="closed.emit()">
  <div
    class="dialog"
    role="dialog"
    aria-modal="true"
    [attr.aria-label]="text.title.replace('{year}', '' + year())"
    tabindex="-1"
    (click)="$event.stopPropagation()"
    (keydown.escape)="closed.emit()"
  >
    <header class="head">
      <h2>{{text.title.replace('{year}', '' + year())}}</h2>
      <button type="button" class="close" [attr.aria-label]="text.cancel" (click)="closed.emit()">
        ×
      </button>
    </header>

    <div class="sides">
      <section class="side">
        <h3>{{text.catalogTitle}}</h3>
        <input
          class="input"
          type="search"
          [placeholder]="text.searchPlaceholder"
          [attr.aria-label]="text.searchPlaceholder"
          [value]="search()"
          (input)="search.set($any($event.target).value)"
        />
        @if (filtered().length === 0) {
          <p class="empty">{{text.catalogEmpty}}</p>
        }
        <ul class="list">
          @for (kpi of filtered(); track kpi.kpiId) {
            <li>
              <label class="row" [class.on]="isPicked(kpi.kpiId)">
                <input
                  type="checkbox"
                  [checked]="isPicked(kpi.kpiId)"
                  (change)="toggle(kpi.kpiId)"
                />
                <span class="code">{{kpi.code}}</span>
                <span class="name">{{kpi.name}}</span>
                <small class="meta">{{kpi.unit}} · {{kpi.groupName}}</small>
                <small class="meta">
                  {{kpi.hadPreviousYearTarget
                      ? text.previousTarget.replace('{year}', '' + (year() - 1))
                      : text.noPrevious}}
                </small>
              </label>
            </li>
          }
        </ul>
        <footer class="foot">
          <span class="count">{{text.selected.replace('{n}', '' + picked().length)}}</span>
          <div style="display: flex; align-items: center; gap: 8px">
            <button
              type="button"
              class="button button-secondary"
              [disabled]="!filtered().length"
              (click)="addAllFiltered()"
            >
              {{localization.targetPlan.rowPicker.addAll.replace('{n}', '' + filtered().length)}}
            </button>
            <button
              type="button"
              class="button button-primary"
              [disabled]="!picked().length"
              (click)="addPicked()"
            >
              {{text.addSelected.replace('{n}', '' + picked().length)}}
            </button>
          </div>
        </footer>
      </section>
    </div>
  </div>
</div>
  `,
  styleUrls: ['./plan-add-kpi-modal.component.scss', '../plan-buttons.scss'],
})
export class PlanAddKpiModalComponent extends LocalizedComponent {
  readonly year = input.required<number>();
  /** ACTIVE catalogue KPIs that are not in the plan yet. */
  readonly catalog = input.required<PlanCatalogKpi[]>();

  readonly addCatalog = output<string[]>();
  readonly closed = output<void>();

  protected readonly search = signal('');
  protected readonly picked = signal<string[]>([]);

  protected readonly filtered = computed(() => {
    const query = this.search().trim().toLowerCase();
    return this.catalog().filter(
      (k) => !query || `${k.code} ${k.name}`.toLowerCase().includes(query),
    );
  });

  protected isPicked(kpiId: string): boolean {
    return this.picked().includes(kpiId);
  }

  protected toggle(kpiId: string): void {
    this.picked.update((list) =>
      list.includes(kpiId) ? list.filter((id) => id !== kpiId) : [...list, kpiId],
    );
  }

  protected addPicked(): void {
    if (this.picked().length) {
      this.addCatalog.emit(this.picked());
    }
  }

  protected addAllFiltered(): void {
    const ids = this.filtered().map((k) => k.kpiId);
    if (ids.length) {
      this.addCatalog.emit(ids);
    }
  }
}
