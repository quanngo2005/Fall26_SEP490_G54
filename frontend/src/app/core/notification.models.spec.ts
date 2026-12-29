import {
  NOTIFICATION_TYPE_GROUPS,
  NOTIFICATION_TYPES,
  notificationLink,
  NotificationItem,
  notificationTypeGroup,
  notificationTypesInGroup,
  relativeTimeParts,
} from './notification.models';

describe('notificationLink', () => {
  const link = (
    type: NotificationItem['type'],
    relatedType: NotificationItem['relatedType'],
    relatedId: string | null = 'abc',
    permissions?: readonly string[] | null,
  ) => notificationLink({ type, relatedType, relatedId }, permissions);

  it('opens a work in the work board by id', () => {
    expect(link('WORK_ASSIGNED', 'WORK')).toEqual({
      commands: ['/my-work'],
      state: { workId: 'abc' },
    });
    expect(link('WORK_OVERDUE', 'WORK', null)).toEqual({ commands: ['/my-work'] });
  });

  it('sends each audience to its own screen for the same kind of record', () => {
    expect(link('APPEAL_FILED', 'APPEAL')).toEqual({
      commands: ['/appeals/department/detail'],
      state: { appealId: 'abc' },
    });
    expect(link('APPEAL_DECIDED', 'APPEAL')).toEqual({
      commands: ['/appeals/mine'],
      state: { appealId: 'abc' },
    });
    expect(link('APPEAL_DECIDED', 'APPEAL', null)).toEqual({ commands: ['/appeals/mine'] });
    expect(link('SUBMISSION_SUBMITTED', 'SUBMISSION')).toEqual({
      commands: ['/review-verify'],
      state: { submissionId: 'abc' },
    });
    expect(link('SUBMISSION_DECIDED', 'SUBMISSION')).toEqual({ commands: ['/submissions'] });
    expect(link('RESULT_CARRIED_OVER', 'EVALUATION_PERIOD')).toEqual({
      commands: ['/submissions'],
    });
  });

  it('routes evaluation and KPI batch notifications by type even without relatedId', () => {
    expect(link('CALIBRATION_SUBMITTED', 'EVALUATION_PERIOD')).toEqual({
      commands: ['/branch-performance/evaluations/approval'],
      state: { periodId: 'abc' },
    });
    expect(link('CALIBRATION_DECIDED', 'EVALUATION_PERIOD')).toEqual({
      commands: ['/evaluations'],
    });
    expect(link('EVALUATION_CALCULATED', 'EVALUATION_PERIOD')).toEqual({
      commands: ['/my-evaluation'],
    });
    expect(link('RESULT_PUBLISHED', 'EVALUATION_PERIOD')).toEqual({ commands: ['/my-evaluation'] });
    expect(link('KPI_SUBMITTED', null, null)).toEqual({ commands: ['/kpi-definitions'] });
    expect(link('KPI_DEACTIVATED', null, null)).toEqual({ commands: ['/kpi-definitions'] });
    expect(link('EVALUATION_PROFILE_SUBMITTED', null, null)).toEqual({
      commands: ['/evaluation-profiles'],
    });
    expect(link('CAMPAIGN_END_REMINDER', 'CAMPAIGN', 'c1')).toEqual({
      commands: ['/campaigns/detail'],
      state: { campaignId: 'c1' },
    });
  });

  it('routes TARGET_REVISED and role-sensitive notifications according to permissions', () => {
    // TARGET_REVISED works even when relatedType/relatedId are stripped to null by the backend
    expect(link('TARGET_REVISED', null, null, ['NOTIFICATION_READ'])).toEqual({
      commands: ['/my-targets'],
    });
    expect(link('TARGET_REVISED', null, null, ['TARGET_MANAGE'])).toEqual({
      commands: ['/target-allocation'],
    });

    // Employee without CAMPAIGN_READ goes to /my-campaigns/:id instead of /campaigns/detail
    expect(link('CAMPAIGN_DECIDED', 'CAMPAIGN', 'c1', ['CAMPAIGN_CONTACT'])).toEqual({
      commands: ['/my-campaigns', 'c1'],
    });
    expect(link('WORK_ASSIGNED', 'CAMPAIGN', 'c2', ['CAMPAIGN_CONTACT'])).toEqual({
      commands: ['/my-campaigns', 'c2'],
    });
    expect(link('CAMPAIGN_DECIDED', 'CAMPAIGN', 'c1', ['CAMPAIGN_READ'])).toEqual({
      commands: ['/campaigns/detail'],
      state: { campaignId: 'c1' },
    });

    // Employee without RISK_EVENT_READ goes to /my-evaluation instead of being blocked on /risk-events
    expect(link('RISK_EVENT_RECORDED', 'RISK_EVENT', 'r1', ['EVALUATION_READ'])).toEqual({
      commands: ['/my-evaluation'],
    });
    expect(link('RISK_EVENT_RECORDED', 'RISK_EVENT', 'r1', ['RISK_EVENT_READ'])).toEqual({
      commands: ['/risk-events'],
    });

    // Employee/DM without QUALITY_FLAG_READ opens /submissions instead of /qa-queue
    expect(link('QUALITY_FLAG_RAISED', 'QUALITY_FLAG', 'q1', ['NOTIFICATION_READ'])).toEqual({
      commands: ['/submissions'],
    });
    expect(link('QUALITY_FLAG_RAISED', 'QUALITY_FLAG', 'q1', ['QUALITY_FLAG_READ'])).toEqual({
      commands: ['/qa-queue'],
    });

    // Pre-close reminder SYSTEM_ALERT routes by audience permission
    expect(link('SYSTEM_ALERT', 'EVALUATION_PERIOD', 'p1', ['EVALUATION_FINALIZE'])).toEqual({
      commands: ['/branch-performance/evaluations'],
    });
    expect(link('SYSTEM_ALERT', 'EVALUATION_PERIOD', 'p1', ['EVALUATION_CALIBRATE'])).toEqual({
      commands: ['/evaluations'],
    });
    expect(link('SYSTEM_ALERT', 'EVALUATION_PERIOD', 'p1', ['QUALITY_FLAG_READ'])).toEqual({
      commands: ['/qa-queue'],
    });
  });

  it('opens a campaign on the screen the reader may use', () => {
    const sales = ['WORK_READ', 'CAMPAIGN_CONTACT'];
    expect(link('WORK_ASSIGNED', 'CAMPAIGN', 'abc', sales)).toEqual({
      commands: ['/my-campaigns', 'abc'],
    });
    expect(link('CAMPAIGN_DECIDED', 'CAMPAIGN', null, sales)).toEqual({
      commands: ['/my-campaigns'],
    });
    expect(link('CAMPAIGN_DECIDED', 'CAMPAIGN', 'abc', ['WORK_READ'])).toBeNull();
  });

  it('maps the remaining related records', () => {
    expect(link('CAMPAIGN_DECIDED', 'CAMPAIGN')).toEqual({
      commands: ['/campaigns/detail'],
      state: { campaignId: 'abc' },
    });
    expect(link('KPI_APPROVED', 'KPI')).toEqual({ commands: ['/kpi-definitions'] });
    expect(link('TARGET_REVISED', 'TARGET')).toEqual({ commands: ['/my-targets'] });
    expect(link('RISK_EVENT_RECORDED', 'RISK_EVENT')).toEqual({ commands: ['/risk-events'] });
    expect(link('QUALITY_FLAG_RAISED', 'QUALITY_FLAG')).toEqual({ commands: ['/qa-queue'] });
    expect(link('EVALUATION_PROFILE_DECIDED', 'EVALUATION_PROFILE')).toEqual({
      commands: ['/evaluation-profiles/detail'],
      state: { profileId: 'abc' },
    });
    expect(link('IMPORT_COMPLETED_WITH_ERRORS', 'IMPORT_BATCH')).toEqual({
      commands: ['/import-history'],
    });
    expect(link('RATING_ONE_STAR', 'IMPORT_BATCH')).toEqual({
      commands: ['/import-history'],
      state: { importFileType: 'SERVICE_RATING', importBatchId: 'abc' },
    });
    expect(link('HANDOVER_REQUESTED', 'HANDOVER')).toEqual({ commands: ['/handovers'] });
  });

  it('has nothing to open for an announcement or alert without a record', () => {
    expect(link('ANNOUNCEMENT', null, null)).toBeNull();
    expect(link('SYSTEM_ALERT', null, null)).toBeNull();
    expect(link('SYSTEM_ALERT', 'AUDIT_LOG')).toBeNull();
  });

  it('groups every notification type cleanly and computes relative time buckets', () => {
    const grouped = NOTIFICATION_TYPE_GROUPS.flatMap((g) => [...notificationTypesInGroup(g)]);
    expect(grouped.length).toBe(NOTIFICATION_TYPES.length);
    expect(notificationTypesInGroup('').length).toBe(NOTIFICATION_TYPES.length);
    expect(notificationTypeGroup('WORK_OVERDUE')).toBe('work');
    expect(notificationTypeGroup('CAMPAIGN_END_REMINDER')).toBe('campaign');

    const now = Date.parse('2026-12-29T12:00:00Z');
    expect(relativeTimeParts('2026-12-29T11:59:30Z', now)).toEqual({ kind: 'justNow' });
    expect(relativeTimeParts('2026-12-29T11:45:00Z', now)).toEqual({ kind: 'minutes', value: 15 });
    expect(relativeTimeParts('2026-12-29T09:00:00Z', now)).toEqual({ kind: 'hours', value: 3 });
    expect(relativeTimeParts('2026-12-28T10:00:00Z', now)).toEqual({ kind: 'yesterday' });
    expect(relativeTimeParts('2026-12-20T10:00:00Z', now)).toEqual({ kind: 'date' });
    expect(relativeTimeParts('not-a-date', now)).toEqual({ kind: 'date' });
  });
});
