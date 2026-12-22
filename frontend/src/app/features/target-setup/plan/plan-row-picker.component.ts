import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';

export interface RowPickerOption {
  id: string;
  label: string;
  sub?: string;
  category?: string;
}

/**
 * Reusable searchable multi-select checkbox popover with optional category filter for adding rows
 * (departments, employees, or KPIs) inside BM and DM target-allocation cards.
 */
@Component({
  selector: 'app-plan-row-picker',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let text = localization.targetPlan.rowPicker;
<span class="picker-anchor">
  <button
    #trigger
    type="button"
    class="picker-trigger"
    [disabled]="!options().length"
    [attr.aria-expanded]="open()"
    (click)="toggle()"
  >
    + {{buttonLabel()}}
  </button>
  @if (open()) {
    <div
      #menu
      popover
      class="picker-menu"
      role="dialog"
      [attr.aria-label]="buttonLabel()"
      (toggle)="$event.newState === 'closed' && close()"
    >
      <div class="picker-filters">
        <input
          type="search"
          class="picker-search"
          [value]="query()"
          [placeholder]="searchPlaceholder()"
          (input)="query.set($any($event.target).value)"
        />
        @if (categories().length > 1) {
          <select
            class="picker-select"
            [value]="category()"
            (change)="category.set($any($event.target).value)"
          >
            <option value="">{{allCategoriesLabel()}}</option>
            @for (cat of categories(); track cat) {
              <option [value]="cat">{{cat}}</option>
            }
          </select>
        }
      </div>

      @if (filtered().length > 1) {
        <label class="picker-all">
          <input
            type="checkbox"
            class="picker-cb"
            [checked]="allFilteredSelected()"
            [indeterminate]="someFilteredSelected()"
            (change)="toggleAllFiltered()"
          />
          <span>{{text.selectAll.replace('{n}', '' + filtered().length)}}</span>
        </label>
      }

      <div class="picker-list" role="listbox" aria-multiselectable="true">
        @for (opt of filtered(); track opt.id) {
          @let checked = selected().has(opt.id);
          <label
            class="picker-item"
            [class.is-checked]="checked"
            role="option"
            [attr.aria-selected]="checked"
          >
            <input
              type="checkbox"
              class="picker-cb"
              [checked]="checked"
              (change)="toggleItem(opt.id)"
            />
            <span class="picker-body">
              <span class="picker-label">{{opt.label}}</span>
              @if (opt.sub) {
                <small class="picker-sub">{{opt.sub}}</small>
              }
            </span>
            @if (opt.category) {
              <span class="picker-cat">{{opt.category}}</span>
            }
          </label>
        } @empty {
          <p class="picker-empty">{{emptyLabel()}}</p>
        }
      </div>

      <div class="picker-foot">
        <button
          type="button"
          class="picker-btn-all"
          [disabled]="filtered().length === 0"
          (click)="applyAll()"
        >
          {{text.addAll.replace('{n}', '' + filtered().length)}}
        </button>
        <button type="button" class="picker-btn-cancel" (click)="close()">
          {{text.cancel}}
        </button>
        <button
          type="button"
          class="picker-btn-apply"
          [disabled]="selected().size === 0"
          (click)="apply()"
        >
          {{text.add}}{{selected().size ? ' (' + selected().size + ')' : ''}}
        </button>
      </div>
    </div>
  }
</span>
  `,
  styles: [
    `
      .picker-anchor {
        display: inline-block;
        font-family: inherit;
      }
      .picker-trigger {
        height: 28px;
        padding: 0 14px;
        border: 1px solid #bfdbfe;
        border-radius: 4px;
        background: #eff6ff;
        color: #1d4ed8;
        font: inherit;
        font-size: 12.5px;
        font-weight: 600;
        white-space: nowrap;
        cursor: pointer;
      }
      .picker-trigger:disabled {
        color: #94a3b8;
        cursor: not-allowed;
      }
      .picker-menu {
        position: fixed;
        inset: auto;
        margin: 0;
        width: 350px;
        max-width: calc(100vw - 16px);
        box-sizing: border-box;
        background: #fff;
        border: 1px solid #e2e8f0;
        border-radius: 12px;
        box-shadow: 0 12px 32px rgb(15 23 42 / 16%);
        padding: 12px;
        font-family: inherit;
      }
      .picker-menu:popover-open {
        display: flex;
        flex-direction: column;
        gap: 8px;
      }
      .picker-filters {
        display: flex;
        flex-direction: column;
        gap: 6px;
      }
      .picker-search,
      .picker-select {
        width: 100%;
        height: 34px;
        padding: 0 10px;
        border: 1px solid #cbd5e1;
        border-radius: 8px;
        background: #f8fafc;
        font-family: inherit;
        font-size: 13px;
        color: #0f172a;
        box-sizing: border-box;
      }
      .picker-search:focus,
      .picker-select:focus {
        outline: none;
        background: #fff;
        border-color: #2563eb;
        box-shadow: 0 0 0 3px rgb(37 99 235 / 12%);
      }
      .picker-all {
        display: flex;
        align-items: center;
        gap: 8px;
        padding: 4px 8px 6px;
        border-bottom: 1px solid #f1f5f9;
        font-size: 12px;
        font-weight: 700;
        color: #475569;
        cursor: pointer;
        user-select: none;
      }
      .picker-list {
        max-height: 230px;
        overflow-y: auto;
        display: flex;
        flex-direction: column;
        gap: 3px;
      }
      .picker-item {
        display: flex;
        align-items: center;
        gap: 10px;
        padding: 7px 9px;
        border: 1px solid transparent;
        border-radius: 8px;
        background: transparent;
        cursor: pointer;
        user-select: none;
        transition:
          background 0.12s ease,
          border-color 0.12s ease;
      }
      .picker-item:hover {
        background: #f8fafc;
        border-color: #e2e8f0;
      }
      .picker-item.is-checked {
        background: #eff6ff;
        border-color: #bfdbfe;
      }
      .picker-cb {
        width: 16px;
        height: 16px;
        margin: 0;
        flex: 0 0 16px;
        accent-color: #2563eb;
        cursor: pointer;
      }
      .picker-body {
        display: flex;
        flex-direction: column;
        gap: 1px;
        min-width: 0;
        flex: 1;
      }
      .picker-label {
        font-size: 13px;
        font-weight: 600;
        color: #0f172a;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
      }
      .picker-sub {
        font-size: 11.5px;
        color: #64748b;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
      }
      .picker-cat {
        flex: 0 0 auto;
        padding: 2px 7px;
        border-radius: 999px;
        background: #f1f5f9;
        color: #475569;
        font-size: 10.5px;
        font-weight: 600;
        max-width: 96px;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
      }
      .picker-item.is-checked .picker-cat {
        background: #dbeafe;
        color: #1d4ed8;
      }
      .picker-empty {
        margin: 10px 4px;
        font-size: 12.5px;
        color: #64748b;
        text-align: center;
      }
      .picker-foot {
        display: flex;
        align-items: center;
        justify-content: flex-end;
        gap: 8px;
        padding-top: 8px;
        border-top: 1px solid #f1f5f9;
      }
      .picker-btn-all,
      .picker-btn-cancel,
      .picker-btn-apply {
        height: 32px;
        padding: 0 12px;
        border-radius: 8px;
        font-family: inherit;
        font-size: 12.5px;
        font-weight: 700;
        cursor: pointer;
        white-space: nowrap;
        transition:
          background 0.12s ease,
          border-color 0.12s ease;
      }
      .picker-btn-all {
        margin-right: auto;
        border: 1px solid #bfdbfe;
        background: #eff6ff;
        color: #1d4ed8;
      }
      .picker-btn-all:hover:not(:disabled) {
        background: #dbeafe;
        border-color: #93c5fd;
      }
      .picker-btn-all:disabled {
        opacity: 0.45;
        cursor: not-allowed;
      }
      .picker-btn-cancel {
        border: 1px solid #cbd5e1;
        background: #fff;
        color: #475569;
      }
      .picker-btn-cancel:hover {
        background: #f8fafc;
        color: #0f172a;
      }
      .picker-btn-apply {
        border: 1px solid #1d4ed8;
        background: #1d4ed8;
        color: #fff;
      }
      .picker-btn-apply:hover:not(:disabled) {
        background: #1e40af;
      }
      .picker-btn-apply:disabled {
        opacity: 0.45;
        cursor: not-allowed;
      }
    `,
  ],
})
export class PlanRowPickerComponent extends LocalizedComponent {
  readonly buttonLabel = input.required<string>();
  readonly searchPlaceholder = input('');
  readonly allCategoriesLabel = input('');
  readonly emptyLabel = input('');
  readonly options = input<readonly RowPickerOption[]>([]);
  /** Ids of the options added together. */
  readonly pick = output<string[]>();

  private readonly trigger = viewChild.required<ElementRef<HTMLElement>>('trigger');
  private readonly menu = viewChild<ElementRef<HTMLElement>>('menu');

  protected readonly open = signal(false);
  protected readonly query = signal('');
  protected readonly category = signal('');
  protected readonly selected = signal<ReadonlySet<string>>(new Set());

  protected readonly categories = computed(() => {
    const set = new Set<string>();
    for (const o of this.options()) {
      if (o.category) {
        set.add(o.category);
      }
    }
    return [...set];
  });

  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    const cat = this.category();
    return this.options().filter((o) => {
      if (cat && o.category !== cat) {
        return false;
      }
      if (!q) {
        return true;
      }
      return (
        o.label.toLowerCase().includes(q) ||
        (o.sub?.toLowerCase().includes(q) ?? false) ||
        (o.category?.toLowerCase().includes(q) ?? false)
      );
    });
  });

  protected readonly allFilteredSelected = computed(() => {
    const list = this.filtered();
    const sel = this.selected();
    return list.length > 0 && list.every((o) => sel.has(o.id));
  });

  protected readonly someFilteredSelected = computed(() => {
    const list = this.filtered();
    const sel = this.selected();
    const count = list.filter((o) => sel.has(o.id)).length;
    return count > 0 && count < list.length;
  });

  constructor() {
    super();
    // a popover: the table around the button cannot cut the list off
    effect(() => {
      const menu = this.menu()?.nativeElement;
      if (!menu) {
        return;
      }
      menu.showPopover();
      const button = this.trigger().nativeElement.getBoundingClientRect();
      const { offsetWidth: width, offsetHeight: height } = menu;
      const below = button.bottom + 6 + height <= window.innerHeight;
      menu.style.left = `${Math.max(8, Math.min(button.left, window.innerWidth - width - 8))}px`;
      menu.style.top = `${Math.max(8, below ? button.bottom + 6 : button.top - 6 - height)}px`;
    });
  }

  protected toggle(): void {
    this.open.update((v) => !v);
    if (this.open()) {
      this.query.set('');
      this.category.set('');
      this.selected.set(new Set());
    }
  }

  protected close(): void {
    this.open.set(false);
    this.selected.set(new Set());
  }

  protected toggleItem(id: string): void {
    this.selected.update((s) => {
      const next = new Set(s);
      if (next.has(id)) {
        next.delete(id);
      } else {
        next.add(id);
      }
      return next;
    });
  }

  protected toggleAllFiltered(): void {
    const list = this.filtered();
    const allSelected = this.allFilteredSelected();
    this.selected.update((s) => {
      const next = new Set(s);
      for (const o of list) {
        if (allSelected) {
          next.delete(o.id);
        } else {
          next.add(o.id);
        }
      }
      return next;
    });
  }

  protected apply(): void {
    this.pick.emit([...this.selected()]);
    this.close();
  }

  protected applyAll(): void {
    this.pick.emit(this.filtered().map((o) => o.id));
    this.close();
  }
}
