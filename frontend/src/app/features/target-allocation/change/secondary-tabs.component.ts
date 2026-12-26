import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { Router } from '@angular/router';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { ActionIconComponent } from '../../../shared/ui';

/** Adding secondary targets, and the requests the department sent. */
@Component({
  selector: 'app-secondary-tabs',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActionIconComponent],
  template: `
    @let w = localization.targetChange;
<div class="segments" role="radiogroup" [attr.aria-label]="w.tabsAria">
  <button
    type="button"
    role="radio"
    [class.on]="current() === 'add'"
    [attr.aria-checked]="current() === 'add'"
    (click)="open('secondary')"
  >
    <app-action-icon name="layers" />
    {{w.addShort}}
  </button>
  <button
    type="button"
    role="radio"
    [class.on]="current() === 'sent'"
    [attr.aria-checked]="current() === 'sent'"
    (click)="open('requests')"
  >
    <app-action-icon name="history" />
    {{w.sent}}
    @if (count(); as n) {
      <span class="n">{{n}}</span>
    }
  </button>
</div>
  `,
  styleUrl: '../../target-setup/plan/plan-segments.scss',
})
export class SecondaryTabsComponent extends LocalizedComponent {
  private readonly router = inject(Router);

  readonly current = input.required<'add' | 'sent'>();
  readonly year = input.required<number>();
  readonly count = input<number | null>(null);

  protected open(page: 'secondary' | 'requests'): void {
    void this.router.navigate(['/target-allocation', this.year(), page]);
  }
}
