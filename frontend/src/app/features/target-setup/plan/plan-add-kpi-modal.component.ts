import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import {
  PlanAggregation,
  PlanCatalogKpi,
  PlanDirection,
  TempKpiDefinition,
} from '../../../core/target-plan.models';

const KPI_CODE = /^[A-Z][A-Z0-9_]*$/;

/**
 * Add KPI dialog with two sides: pick catalogue KPIs (left), or define a KPI for this draft only (right). A KPI
 * defined here is not written to the catalogue; it is saved with the draft versions until the year is published.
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
          <button
            type="button"
            class="button button-primary"
            [disabled]="!picked().length"
            (click)="addPicked()"
          >
            {{text.addSelected.replace('{n}', '' + picked().length)}}
          </button>
        </footer>
      </section>

      <section class="side">
        <h3>{{text.createTitle}}</h3>
        <p class="note">{{text.createNote}}</p>

        <label class="field">
          <span>{{text.code}} *</span>
          <input
            class="input"
            [value]="code()"
            [attr.aria-invalid]="!!codeError()"
            [attr.aria-describedby]="'kpi-code-hint'"
            (input)="code.set($any($event.target).value.trim().toUpperCase())"
          />
          <small id="kpi-code-hint" [class.bad]="!!codeError()">
            {{codeError() ?? text.codeHint}}
          </small>
        </label>

        <label class="field">
          <span>{{text.name}} *</span>
          <input class="input" [value]="name()" (input)="name.set($any($event.target).value)" />
          @if (touched() && nameError()) {
            <small class="bad">{{nameError()}}</small>
          }
        </label>

        <div class="two">
          <label class="field">
            <span>{{text.unit}}</span>
            <input class="input" [value]="unit()" (input)="unit.set($any($event.target).value)" />
          </label>
          <label class="field">
            <span>{{text.group}}</span>
            <input class="input" [value]="group()" (input)="group.set($any($event.target).value)" />
          </label>
        </div>

        <label class="field">
          <span>{{text.aggregation}}</span>
          <select class="select" (change)="aggregation.set($any($event.target).value)">
            <option value="SUM" [selected]="aggregation() === 'SUM'">{{text.aggSum}}</option>
            <option value="AVG" [selected]="aggregation() === 'AVG'">{{text.aggAverage}}</option>
            <option value="RATIO" [selected]="aggregation() === 'RATIO'">
              {{text.aggRatio}}
            </option>
            <option value="NO_AGGREGATION" [selected]="aggregation() === 'NO_AGGREGATION'">
              {{text.aggNone}}
            </option>
          </select>
        </label>

        <label class="field">
          <span>{{text.direction}}</span>
          <select class="select" (change)="direction.set($any($event.target).value)">
            <option value="HIGHER_BETTER" [selected]="direction() === 'HIGHER_BETTER'">
              {{text.higher}}
            </option>
            <option value="LOWER_BETTER" [selected]="direction() === 'LOWER_BETTER'">
              {{text.lower}}
            </option>
          </select>
        </label>

        <footer class="foot">
          <span></span>
          <button
            type="button"
            class="button button-primary"
            [disabled]="!canCreate()"
            (click)="create()"
          >
            {{text.createAction}}
          </button>
        </footer>
      </section>
    </div>
  </div>
</div>
  `,
  styleUrl: './plan-add-kpi-modal.component.scss',
})
export class PlanAddKpiModalComponent extends LocalizedComponent {
  readonly year = input.required<number>();
  /** ACTIVE catalogue KPIs that are not in the plan yet. */
  readonly catalog = input.required<PlanCatalogKpi[]>();
  /** Codes already on the plan (catalogue and draft KPIs): a new KPI cannot reuse them. */
  readonly planCodes = input.required<string[]>();

  readonly addCatalog = output<string[]>();
  readonly addTemp = output<TempKpiDefinition>();
  readonly closed = output<void>();

  protected readonly search = signal('');
  protected readonly picked = signal<string[]>([]);
  protected readonly code = signal('');
  protected readonly name = signal('');
  protected readonly unit = signal('');
  protected readonly group = signal('');
  protected readonly aggregation = signal<PlanAggregation>('SUM');
  protected readonly direction = signal<PlanDirection>('HIGHER_BETTER');
  protected readonly touched = signal(false);

  protected readonly filtered = computed(() => {
    const query = this.search().trim().toLowerCase();
    return this.catalog().filter(
      (k) => !query || `${k.code} ${k.name}`.toLowerCase().includes(query),
    );
  });

  protected readonly codeError = computed<string | null>(() => {
    const code = this.code();
    if (!code) {
      return null;
    }
    if (!KPI_CODE.test(code)) {
      return this.localization.targetPlan.kpiModal.codeInvalid;
    }
    const taken = this.catalog().some((k) => k.code === code) || this.planCodes().includes(code);
    return taken ? this.localization.targetPlan.kpiModal.codeTaken : null;
  });

  protected readonly nameError = computed(() =>
    this.name().trim() ? null : this.localization.targetPlan.kpiModal.nameRequired,
  );

  protected readonly canCreate = computed(
    () => !!this.code() && !this.codeError() && !this.nameError(),
  );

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

  protected create(): void {
    this.touched.set(true);
    if (!this.canCreate()) {
      return;
    }
    this.addTemp.emit({
      code: this.code(),
      name: this.name().trim(),
      unit: this.unit().trim(),
      aggregationType: this.aggregation(),
      direction: this.direction(),
      groupName: this.group().trim() || this.code(),
    });
  }
}
