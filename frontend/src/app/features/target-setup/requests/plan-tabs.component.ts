import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { Router } from '@angular/router';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { ActionIconComponent } from '../../../shared/ui';

/** The year plans of the branch, and the requests of its departments that wait for an answer. */
@Component({
  selector: 'app-plan-tabs',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActionIconComponent],
  template: `
    @let w = localization.targetChange;
<div class="segments" role="radiogroup" [attr.aria-label]="w.tabsAria">
  <button
    type="button"
    role="radio"
    [class.on]="current() === 'plan'"
    [attr.aria-checked]="current() === 'plan'"
    (click)="open([])"
  >
    <app-action-icon name="plan" />
    {{w.plan}}
  </button>
  <button
    type="button"
    role="radio"
    [class.on]="current() === 'requests'"
    [attr.aria-checked]="current() === 'requests'"
    (click)="open(['requests'])"
  >
    <app-action-icon name="history" />
    {{w.waiting}}
    @if (waiting(); as n) {
      <span class="n open">{{n}}</span>
    }
  </button>
</div>
  `,
  styleUrl: '../plan/plan-segments.scss',
})
export class PlanTabsComponent extends LocalizedComponent {
  private readonly router = inject(Router);

  readonly current = input.required<'plan' | 'requests'>();
  readonly waiting = input<number | null>(null);

  protected open(path: string[]): void {
    void this.router.navigate(['/target-setup', ...path]);
  }
}
