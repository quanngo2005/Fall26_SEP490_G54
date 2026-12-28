import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** `soft` is tinted and outlined, `line` only outlined, `solid` filled, `cut` drawn in white over `solid`. */
interface IconShape {
  tone: string;
  soft?: string;
  line?: string;
  solid?: string;
  cut?: string;
}

const BLUE = '#2563eb';
const GREEN = '#15803d';
const AMBER = '#c2700a';
const RED = '#dc2626';
const TEAL = '#0f766e';
const VIOLET = '#7c3aed';
const SLATE = '#475569';

const SHAPES = {
  add: {
    tone: '#16a34a',
    solid: 'M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20z',
    cut: 'M12 7.5v9M7.5 12h9',
  },
  alert: { tone: AMBER, soft: 'M12 4l9 16H3z', line: 'M12 10v4M12 17h.01' },
  bell: {
    tone: AMBER,
    soft: 'M18 9a6 6 0 0 0-12 0c0 6-3 8-3 8h18s-3-2-3-8z',
    line: 'M10 20.5h4',
  },
  calendar: { tone: BLUE, soft: 'M4 5h16v16H4z', line: 'M4 10h16M8 3v4M16 3v4' },
  chart: { tone: BLUE, line: 'M4 4v16h16M8.5 16v-4M12.5 16V8M16.5 16v-6' },
  chat: { tone: VIOLET, soft: 'M4 5h16v11H11l-4 4v-4H4z', line: 'M8 9.2h8M8 12.4h5' },
  check: { tone: BLUE, soft: 'M4 5h16v14H4z', line: 'M8 12l3 3 5-6' },
  close: { tone: SLATE, line: 'M18 6L6 18M6 6l12 12' },
  collapse: { tone: SLATE, soft: 'M3.5 8.5h17v7h-17z' },
  coin: {
    tone: AMBER,
    soft: 'M12 3c4.1 0 7.5 1.6 7.5 3.5S16.1 10 12 10 4.5 8.4 4.5 6.5 7.9 3 12 3z',
    line: 'M4.5 6.5v11c0 2 3.4 3.5 7.5 3.5s7.5-1.5 7.5-3.5v-11M4.5 12c0 2 3.4 3.5 7.5 3.5s7.5-1.5 7.5-3.5',
  },
  delete: {
    tone: RED,
    soft: 'M6 7l1 13h10l1-13z',
    line: 'M4 7h16M9 7V4h6v3M10 11v5M14 11v5',
  },
  department: {
    tone: TEAL,
    soft: 'M5 21V4h14v17z',
    line: 'M9 8h2M13 8h2M9 12h2M13 12h2M10 21v-4h4v4',
  },
  done: {
    tone: GREEN,
    soft: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z',
    line: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM8 12.2l2.8 2.8L16 9.5',
  },
  edit: { tone: AMBER, soft: 'M4 20l1-4.5L16 4.5 19.5 8 8.5 19z', line: 'M14 6.5l3.5 3.5' },
  excel: { tone: GREEN, soft: 'M5 3h9l5 5v13H5z', line: 'M9 11l6 7M15 11l-6 7' },
  expand: { tone: SLATE, soft: 'M3.5 4h17v16h-17z', line: 'M3.5 9.3h17M3.5 14.7h17' },
  file: { tone: BLUE, soft: 'M5 3h9l5 5v13H5z', line: 'M9 13h6M9 17h6' },
  flag: { tone: TEAL, soft: 'M6 4h13l-3.5 4 3.5 4H6z', line: 'M6 21V4' },
  history: {
    tone: VIOLET,
    soft: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z',
    line: 'M12 7v5l3.5 2',
  },
  kpi: {
    tone: BLUE,
    soft: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z',
    line: 'M12 7.5a4.5 4.5 0 1 0 0 9 4.5 4.5 0 0 0 0-9M12 12h.01',
  },
  layers: { tone: VIOLET, soft: 'M12 3l9 5-9 5-9-5z', line: 'M3 12.5l9 5 9-5M3 17l9 5 9-5' },
  leave: { tone: '#c2570f', soft: 'M4 4h9v16H4z', line: 'M10 12h11M17.5 8.5L21 12l-3.5 3.5' },
  link: {
    tone: BLUE,
    line: 'M10.5 13.5a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1.2 1.2M13.5 10.5a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1.2-1.2',
  },
  lock: { tone: SLATE, soft: 'M5 11h14v10H5z', line: 'M8 11V7a4 4 0 0 1 8 0v4' },
  more: {
    tone: SLATE,
    soft: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z',
    line: 'M8 12h.01M12 12h.01M16 12h.01',
  },
  percent: {
    tone: AMBER,
    soft: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z',
    line: 'M9 15l6-6M9.2 9.2h.01M14.8 14.8h.01',
  },
  person: {
    tone: TEAL,
    soft: 'M12 3a4.5 4.5 0 1 0 0 9 4.5 4.5 0 0 0 0-9z',
    line: 'M4 21c0-4 3.5-6 8-6s8 2 8 6',
  },
  plan: { tone: SLATE, soft: 'M4 4h16v17H4z', line: 'M8 9h8M8 13h8M8 17h5' },
  save: { tone: BLUE, soft: 'M4 4h13l3 3v13H4z', line: 'M8 4v5h7V4M8 20v-6h8v6' },
  send: { tone: BLUE, soft: 'M21 3L3 10.5l7 3.5 3.5 7z', line: 'M21 3L10 14' },
  suggest: {
    tone: AMBER,
    soft: 'M8.5 15.5a6.5 6.5 0 1 1 7 0c-.8.6-1 1.2-1 2h-5c0-.8-.2-1.4-1-2z',
    line: 'M10 21h4',
  },
  transfer: { tone: BLUE, line: 'M4 8h15l-4-4M20 16H5l4 4' },
  trend: { tone: GREEN, line: 'M3.5 16.5l5.5-5.5 4 4 7.5-8M15.5 7h5v5' },
  undo: { tone: SLATE, line: 'M9 14L4 9l5-5M4 9h10a6 6 0 0 1 0 12h-3' },
  view: {
    tone: BLUE,
    soft: 'M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z',
    solid: 'M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z',
  },
} as const satisfies Record<string, IconShape>;

export type ActionIconName = keyof typeof SHAPES;

/**
 * Coloured icon of a button. The button carries the name of the action (text, or `aria-label` and `title`); set
 * `--action-tone` on the button for another colour, `--action-size` for another size.
 */
@Component({
  selector: 'app-action-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let s = shape();
<svg viewBox="0 0 24 24" aria-hidden="true" [style.--tone]="s.tone">
  @if (s.soft) {
    <path class="soft" [attr.d]="s.soft" />
  }
  @if (s.solid) {
    <path class="solid" [attr.d]="s.solid" />
  }
  @if (s.line) {
    <path [attr.d]="s.line" />
  }
  @if (s.cut) {
    <path class="cut" [attr.d]="s.cut" />
  }
</svg>
  `,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
    }
    svg {
      width: var(--action-size, 17px);
      height: var(--action-size, 17px);
      color: var(--action-tone, var(--tone));
      fill: none;
      stroke: currentColor;
      stroke-width: 1.8;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
    .soft {
      fill: currentColor;
      fill-opacity: 0.16;
    }
    .solid {
      fill: currentColor;
      stroke: none;
    }
    .cut {
      stroke: #fff;
      stroke-width: 2.2;
    }
    :host-context(button:disabled) {
      filter: grayscale(1);
      opacity: 0.45;
    }
  `,
})
export class ActionIconComponent {
  readonly name = input.required<ActionIconName>();

  protected readonly shape = computed<IconShape>(() => SHAPES[this.name()]);
}
