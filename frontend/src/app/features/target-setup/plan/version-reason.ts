import { VersionKind, VersionReason } from '../../../core/target-plan.models';
import { ActionIconName } from '../../../shared/ui';

export const VERSION_REASON_ICONS: Readonly<Record<VersionReason, ActionIconName>> = {
  DOCUMENT: 'file',
  STAFFING: 'person',
  MARKET: 'trend',
  CORRECTION: 'edit',
  OTHER: 'more',
};

export const VERSION_KIND_ICONS: Readonly<Record<VersionKind, ActionIconName>> = {
  BRANCH: 'kpi',
  DEPARTMENTS: 'transfer',
  PERIODS: 'calendar',
};

/** "Thay đổi nhân sự · phòng giảm 1 nhân viên"; a version made before reasons were picked only has its text. */
export function reasonText(
  version: { readonly reasonType: VersionReason | null; readonly reason: string | null },
  names: Readonly<Record<VersionReason, string>>,
): string {
  return [version.reasonType && names[version.reasonType], version.reason]
    .filter(Boolean)
    .join(' · ');
}
