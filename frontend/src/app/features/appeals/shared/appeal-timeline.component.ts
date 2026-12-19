import { Component, input } from '@angular/core';
import { AppealDetail } from '../../../core/appeal.models';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { AppDatePipe } from '../../../shared/pipes';

@Component({
  selector: 'app-appeal-timeline',
  imports: [AppDatePipe],
  template: `
    <section class="timeline-card">
  <h4 class="timeline-card__title">{{localization.appeals.detail.timelineTitle}}</h4>
  <ol class="timeline-list">
    <li class="timeline-item timeline-item--done">
      <span class="timeline-dot"></span>
      <div class="timeline-content">
        <strong>{{localization.appeals.detail.stepFiled}}</strong>
        <span class="timeline-meta">
          {{appeal().employeeName}} · {{appeal().filedAt | appDate: 'dd/MM/yyyy HH:mm'}}
        </span>
      </div>
    </li>

    @if (appeal().forwardedAt) {
      <li class="timeline-item timeline-item--done">
        <span class="timeline-dot"></span>
        <div class="timeline-content">
          <strong>{{localization.appeals.detail.stepDmForwarded}}</strong>
          <span class="timeline-meta">
            {{appeal().forwardedByEmployeeName || 'DM'}} ·
            {{appeal().forwardedAt | appDate: 'dd/MM/yyyy HH:mm'}}
          </span>
          @if (appeal().dmNote) {
            <p class="timeline-note">{{appeal().dmNote}}</p>
          }
        </div>
      </li>
    }

    @if (appeal().decidedAt) {
      <li class="timeline-item timeline-item--done">
        <span class="timeline-dot"></span>
        <div class="timeline-content">
          <strong>{{localization.appeals.detail.stepDecided}}</strong>
          <span class="timeline-meta">
            {{appeal().resolvedByEmployeeName || '—'}} ·
            {{appeal().decidedAt | appDate: 'dd/MM/yyyy HH:mm'}}
          </span>
          @if (appeal().note) {
            <p class="timeline-note">{{appeal().note}}</p>
          }
        </div>
      </li>
    }
  </ol>
</section>
  `,
  styleUrls: ['./appeal-snapshot-cards.scss'],
})
export class AppealTimelineComponent extends LocalizedComponent {
  readonly appeal = input.required<AppealDetail>();
}
