import { Component, computed, input } from '@angular/core';
import { CampaignWeeklyProgress } from '../../core/campaign.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { AppDatePipe } from '../../shared/pipes';

const LAYERS = ['agreed', 'talked', 'none'] as const;
const TICKS = [1, 0.75, 0.5, 0.25, 0];

/** The assigned customers by week in three layers: agreed, talked to, not reached yet. */
@Component({
  selector: 'app-campaign-weekly-chart',
  imports: [AppDatePipe],
  templateUrl: './campaign-weekly-chart.component.html',
  styleUrls: [
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './campaign-weekly-chart.component.scss',
  ],
})
export class CampaignWeeklyChartComponent extends LocalizedComponent {
  readonly progress = input.required<CampaignWeeklyProgress>();
  /** Today's counts: customers handled before contacts were kept are in no week, so the last point uses these. */
  readonly agreed = input.required<number>();
  readonly reached = input.required<number>();

  protected readonly layers = LAYERS;
  protected readonly ticks = computed(() =>
    TICKS.map((share) => Math.round(share * this.progress().customerAssigned)),
  );

  protected readonly points = computed(() => {
    const { weeks, customerAssigned: total } = this.progress();
    return weeks.map((week, index) => {
      const isLast = index === weeks.length - 1;
      const agreed = Math.min(isLast ? this.agreed() : week.agreed, total);
      const reached = Math.min(Math.max(isLast ? this.reached() : week.reached, agreed), total);
      return {
        to: week.to,
        x: weeks.length > 1 ? (index * 100) / (weeks.length - 1) : 100,
        agreed,
        talked: reached - agreed,
        none: total - reached,
      };
    });
  });

  /** One closed shape per layer, stacked from the bottom; a single week is drawn as a flat band. */
  protected readonly areas = computed(() => {
    const total = this.progress().customerAssigned || 1;
    const all = this.points();
    const points = all.length === 1 ? [{ ...all[0], x: 0 }, all[0]] : all;
    const y = (value: number) => 100 - (value * 100) / total;
    const base = points.map(() => 0);
    return LAYERS.map((layer) => {
      const bottom = [...base];
      points.forEach((p, i) => (base[i] += p[layer]));
      const top = points.map((p, i) => `${p.x} ${y(base[i])}`);
      const back = points.map((p, i) => `${p.x} ${y(bottom[i])}`).reverse();
      return { layer, path: `M${[...top, ...back].join('L')}Z` };
    });
  });

  protected get text() {
    return this.localization.campaignOverview;
  }
}
