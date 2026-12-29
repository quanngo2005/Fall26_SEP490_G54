/** Mirrors G54.BLL.Dtos.Notification. Contract: docs/api/NOTIFICATION_CONTRACT.md. */

export const NOTIFICATION_TYPES = [
  'ANNOUNCEMENT',
  'HANDOVER_REQUESTED',
  'HANDOVER_ACCEPTED',
  'HANDOVER_REJECTED',
  'HANDOVER_TRANSFERRED',
  'WORK_OVERDUE',
  'KPI_SUBMITTED',
  'KPI_DEACTIVATED',
  'KPI_APPROVED',
  'KPI_REJECTED',
  'REWORK_REQUESTED',
  'TARGET_REVISED',
  'RATING_ONE_STAR',
  'RESULT_PUBLISHED',
  'WORK_PLAN_UPDATED',
  'RESULT_CARRIED_OVER',
  'WORK_ASSIGNED',
  'SUBMISSION_SUBMITTED',
  'SUBMISSION_DECIDED',
  'TRANSACTION_MISMATCH',
  'IMPORT_COMPLETED_WITH_ERRORS',
  'RISK_EVENT_RECORDED',
  'RISK_EVENT_REVERSED',
  'QUALITY_FLAG_RAISED',
  'APPEAL_FILED',
  'APPEAL_DECIDED',
  'CALIBRATION_SUBMITTED',
  'CALIBRATION_DECIDED',
  'EVALUATION_CALCULATED',
  'CAMPAIGN_DECIDED',
  'EVALUATION_PROFILE_SUBMITTED',
  'EVALUATION_PROFILE_DECIDED',
  'CAMPAIGN_END_REMINDER',
  'SYSTEM_ALERT',
] as const;

export type NotificationType = (typeof NOTIFICATION_TYPES)[number];
export type NotificationSeverity = 'NORMAL' | 'IMPORTANT';

export const NOTIFICATION_TYPE_GROUPS = [
  'work',
  'review',
  'evaluation',
  'campaign',
  'qa',
  'system',
] as const;

export type NotificationTypeGroup = (typeof NOTIFICATION_TYPE_GROUPS)[number];

const TYPE_GROUP_MAP: Record<NotificationType, NotificationTypeGroup> = {
  ANNOUNCEMENT: 'system',
  SYSTEM_ALERT: 'system',
  WORK_ASSIGNED: 'work',
  WORK_OVERDUE: 'work',
  WORK_PLAN_UPDATED: 'work',
  HANDOVER_REQUESTED: 'work',
  HANDOVER_ACCEPTED: 'work',
  HANDOVER_REJECTED: 'work',
  HANDOVER_TRANSFERRED: 'work',
  REWORK_REQUESTED: 'work',
  SUBMISSION_SUBMITTED: 'review',
  SUBMISSION_DECIDED: 'review',
  RESULT_CARRIED_OVER: 'review',
  TRANSACTION_MISMATCH: 'review',
  IMPORT_COMPLETED_WITH_ERRORS: 'review',
  RATING_ONE_STAR: 'review',
  TARGET_REVISED: 'evaluation',
  EVALUATION_CALCULATED: 'evaluation',
  CALIBRATION_SUBMITTED: 'evaluation',
  CALIBRATION_DECIDED: 'evaluation',
  RESULT_PUBLISHED: 'evaluation',
  APPEAL_FILED: 'evaluation',
  APPEAL_DECIDED: 'evaluation',
  KPI_SUBMITTED: 'evaluation',
  KPI_DEACTIVATED: 'evaluation',
  KPI_APPROVED: 'evaluation',
  KPI_REJECTED: 'evaluation',
  EVALUATION_PROFILE_SUBMITTED: 'evaluation',
  EVALUATION_PROFILE_DECIDED: 'evaluation',
  CAMPAIGN_DECIDED: 'campaign',
  CAMPAIGN_END_REMINDER: 'campaign',
  QUALITY_FLAG_RAISED: 'qa',
  RISK_EVENT_RECORDED: 'qa',
  RISK_EVENT_REVERSED: 'qa',
};

export function notificationTypeGroup(type: NotificationType): NotificationTypeGroup {
  return TYPE_GROUP_MAP[type] ?? 'system';
}

export function notificationTypesInGroup(
  group: NotificationTypeGroup | '',
): readonly NotificationType[] {
  if (!group) return NOTIFICATION_TYPES;
  return NOTIFICATION_TYPES.filter((type) => TYPE_GROUP_MAP[type] === group);
}

export interface RelativeTimeParts {
  readonly kind: 'justNow' | 'minutes' | 'hours' | 'yesterday' | 'date';
  readonly value?: number;
}

export function relativeTimeParts(iso: string, nowMs = Date.now()): RelativeTimeParts {
  const ts = Date.parse(iso);
  if (Number.isNaN(ts)) return { kind: 'date' };
  const diffSec = Math.floor((nowMs - ts) / 1000);
  if (diffSec < 60) return { kind: 'justNow' };
  const diffMin = Math.floor(diffSec / 60);
  if (diffMin < 60) return { kind: 'minutes', value: diffMin };
  const diffHours = Math.floor(diffMin / 60);
  if (diffHours < 24) return { kind: 'hours', value: diffHours };
  if (diffHours < 48) return { kind: 'yesterday' };
  return { kind: 'date' };
}

export type NotificationRelatedType =
  | 'WORK'
  | 'CAMPAIGN'
  | 'HANDOVER'
  | 'KPI'
  | 'TARGET'
  | 'SUBMISSION'
  | 'APPEAL'
  | 'RISK_EVENT'
  | 'QUALITY_FLAG'
  | 'EVALUATION_PERIOD'
  | 'EVALUATION_PROFILE'
  | 'IMPORT_BATCH'
  | 'AUDIT_LOG';

export interface NotificationItem {
  id: string;
  type: NotificationType;
  severity: NotificationSeverity;
  title: string;
  body: string | null;
  relatedType: NotificationRelatedType | null;
  relatedId: string | null;
  senderEmployeeId: string | null;
  senderName: string | null;
  createdAt: string;
  isRead: boolean;
  readAt: string | null;
}

export interface NotificationQuery {
  unread?: boolean;
  type?: NotificationType | '';
  severity?: NotificationSeverity | '';
  keyword?: string;
  page?: number;
  pageSize?: number;
}

export type AnnouncementRelatedType = 'WORK' | 'CAMPAIGN';

export interface SendNotificationRequest {
  title: string;
  body?: string;
  severity?: NotificationSeverity;
  /** Omitted or empty = every active employee inside the sender's scope. */
  recipientEmployeeIds?: string[];
  relatedType?: AnnouncementRelatedType;
  relatedId?: string;
}

export interface NotificationRecipientOption {
  id: string;
  employeeCode: string;
  fullName: string;
  departmentId: string;
  departmentName: string;
  jobPositionTitle: string;
}

export interface NotificationLink {
  commands: string[];
  /** Record ids for the target page, carried in history state so they stay out of the URL. */
  state?: Record<string, string>;
}

function hasNotificationTargetPermission(
  permissions: readonly string[] | null | undefined,
  required: string,
): boolean {
  if (permissions === undefined) return true;
  return (permissions ?? []).some((code) => {
    const normalized = code.trim().toUpperCase().replace(/[.:-]/g, '_');
    return normalized === required || normalized === 'FULL_ACCESS';
  });
}

function hasExplicitPermission(
  permissions: readonly string[] | null | undefined,
  required: string,
): boolean {
  return (permissions ?? []).some((code) => {
    const normalized = code.trim().toUpperCase().replace(/[.:-]/g, '_');
    return normalized === required || normalized === 'FULL_ACCESS';
  });
}

/**
 * The screen a notification opens, or null when there is nothing to open or the viewer lacks access.
 * The type wins over the related record because the same record is shown differently to its audience.
 */
export function notificationLink(
  item: Pick<NotificationItem, 'type' | 'relatedType' | 'relatedId'>,
  permissions?: readonly string[] | null,
): NotificationLink | null {
  const id = item.relatedId;
  const can = (code: string) => hasNotificationTargetPermission(permissions, code);
  const holds = (code: string) => hasExplicitPermission(permissions, code);

  switch (item.type) {
    case 'SUBMISSION_SUBMITTED':
      return id
        ? { commands: ['/review-verify'], state: { submissionId: id } }
        : { commands: ['/review-verify'] };
    case 'SUBMISSION_DECIDED':
    case 'RESULT_CARRIED_OVER':
      return { commands: ['/submissions'] };
    case 'APPEAL_FILED':
      return id
        ? { commands: ['/appeals/department/detail'], state: { appealId: id } }
        : { commands: ['/appeals/department'] };
    case 'APPEAL_DECIDED':
      return id
        ? { commands: ['/appeals/mine'], state: { appealId: id } }
        : { commands: ['/appeals/mine'] };
    case 'CALIBRATION_SUBMITTED':
      return id
        ? { commands: ['/branch-performance/evaluations/approval'], state: { periodId: id } }
        : { commands: ['/branch-performance/evaluations'] };
    case 'RATING_ONE_STAR':
      return {
        commands: ['/import-history'],
        state: id
          ? { importFileType: 'SERVICE_RATING', importBatchId: id }
          : { importFileType: 'SERVICE_RATING' },
      };
    case 'CALIBRATION_DECIDED':
      return { commands: ['/evaluations'] };
    case 'EVALUATION_CALCULATED':
    case 'RESULT_PUBLISHED':
      return { commands: ['/my-evaluation'] };
    case 'TARGET_REVISED':
      return holds('TARGET_MANAGE')
        ? { commands: ['/target-allocation'] }
        : { commands: ['/my-targets'] };
    case 'KPI_SUBMITTED':
    case 'KPI_DEACTIVATED':
    case 'KPI_APPROVED':
    case 'KPI_REJECTED':
      return { commands: ['/kpi-definitions'] };
    case 'EVALUATION_PROFILE_SUBMITTED':
    case 'EVALUATION_PROFILE_DECIDED':
      return id
        ? { commands: ['/evaluation-profiles/detail'], state: { profileId: id } }
        : { commands: ['/evaluation-profiles'] };
    case 'HANDOVER_REQUESTED':
    case 'HANDOVER_ACCEPTED':
    case 'HANDOVER_REJECTED':
    case 'HANDOVER_TRANSFERRED':
      return { commands: ['/handovers'] };
    case 'CAMPAIGN_END_REMINDER':
      return id
        ? { commands: ['/campaigns/detail'], state: { campaignId: id } }
        : { commands: ['/campaigns'] };
    case 'CAMPAIGN_DECIDED':
      return resolveCampaignLink(id, can, holds);
    case 'RISK_EVENT_RECORDED':
    case 'RISK_EVENT_REVERSED':
      if (can('RISK_EVENT_READ')) return { commands: ['/risk-events'] };
      return holds('EVALUATION_READ') ? { commands: ['/my-evaluation'] } : null;
    case 'QUALITY_FLAG_RAISED':
      return can('QUALITY_FLAG_READ')
        ? { commands: ['/qa-queue'] }
        : { commands: ['/submissions'] };
    case 'SYSTEM_ALERT':
      if (item.relatedType === 'EVALUATION_PERIOD') {
        if (holds('EVALUATION_FINALIZE') || holds('EVALUATION_APPROVE')) {
          return { commands: ['/branch-performance/evaluations'] };
        }
        if (holds('EVALUATION_CALIBRATE') || holds('EVALUATION_SUBMIT')) {
          return { commands: ['/evaluations'] };
        }
        if (holds('QUALITY_FLAG_READ')) {
          return { commands: ['/qa-queue'] };
        }
      }
      return null;
    default:
      break;
  }

  switch (item.relatedType) {
    case 'WORK':
      return id ? { commands: ['/my-work'], state: { workId: id } } : { commands: ['/my-work'] };
    case 'HANDOVER':
      return { commands: ['/handovers'] };
    case 'CAMPAIGN':
      return resolveCampaignLink(id, can, holds);
    case 'KPI':
      return { commands: ['/kpi-definitions'] };
    case 'TARGET':
      return holds('TARGET_MANAGE')
        ? { commands: ['/target-allocation'] }
        : { commands: ['/my-targets'] };
    case 'RISK_EVENT':
      return can('RISK_EVENT_READ')
        ? { commands: ['/risk-events'] }
        : { commands: ['/my-evaluation'] };
    case 'QUALITY_FLAG':
      return can('QUALITY_FLAG_READ')
        ? { commands: ['/qa-queue'] }
        : { commands: ['/submissions'] };
    case 'EVALUATION_PROFILE':
      return id
        ? { commands: ['/evaluation-profiles/detail'], state: { profileId: id } }
        : { commands: ['/evaluation-profiles'] };
    case 'IMPORT_BATCH':
      return can('TRANSACTION_IMPORT_MANAGE') ? { commands: ['/import-history'] } : null;
    default:
      return null;
  }
}

function resolveCampaignLink(
  id: string | null,
  can: (code: string) => boolean,
  holds: (code: string) => boolean,
): NotificationLink | null {
  if (can('CAMPAIGN_READ')) {
    return id
      ? { commands: ['/campaigns/detail'], state: { campaignId: id } }
      : { commands: ['/campaigns'] };
  }
  if (holds('CAMPAIGN_CONTACT') || holds('CAMPAIGN_CUSTOMER_UPDATE')) {
    return id ? { commands: ['/my-campaigns', id] } : { commands: ['/my-campaigns'] };
  }
  return null;
}
