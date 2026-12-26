import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { initials } from '../../../shared/ui';

const TONES = ['#1d4ed8', '#0f766e', '#b45309', '#7c3aed', '#0e7490', '#be185d'];

/** The initials of a person in a tinted circle; the same code always gets the same colour. */
@Component({
  selector: 'app-person-avatar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span aria-hidden="true" [style.--tone]="tone()">{{text()}}</span>`,
  styles: `
    span {
      display: inline-grid;
      place-items: center;
      width: var(--avatar-size, 22px);
      height: var(--avatar-size, 22px);
      border-radius: 50%;
      background: color-mix(in srgb, var(--tone) 13%, #fff);
      color: var(--tone);
      font-size: calc(var(--avatar-size, 22px) * 0.4);
      font-weight: 700;
    }
  `,
})
export class PersonAvatarComponent {
  readonly name = input.required<string>();
  readonly seed = input.required<string>();

  protected readonly text = computed(() => initials(this.name()));
  protected readonly tone = computed(
    () => TONES[[...this.seed()].reduce((n, c) => n + c.charCodeAt(0), 0) % TONES.length],
  );
}
