import { computed, effect, inject, Injectable, signal } from '@angular/core';
import { NavigationEnd, Router } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { filter } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { normalizeRole, ROLE, RoleCode } from '../../core/role-codes';
import {
  SidebarConfiguration,
  SidebarConfigurationService,
} from '../../core/sidebar-configuration.service';

export type WorkspaceRole = 'employee' | 'departmentManager' | 'branchManager' | 'qa' | 'admin';
export type MenuKey =
  | 'overview'
  | 'myWork'
  | 'mySubmissions'
  | 'myCampaigns'
  | 'myTargets'
  | 'myPerformance'
  | 'notifications'
  | 'myProfile'
  | 'employees'
  | 'organization'
  | 'departments'
  | 'jobPositions'
  | 'reportingLines'
  | 'employeeData'
  | 'appeals'
  | 'teamWork'
  | 'handoverDelegation'
  | 'reviewVerify'
  | 'reconciliation'
  | 'dataImport'
  | 'importHistory'
  | 'teamPerformance'
  | 'targetsAndCampaigns'
  | 'targetPlan'
  | 'targetAllocation'
  | 'branchWork'
  | 'branchPerformance'
  | 'departmentPerformance'
  | 'reportingStructure'
  | 'verificationQueue'
  | 'escalatedCases'
  | 'auditReview'
  | 'riskEvents'
  | 'reportsAnalytics'
  | 'accounts'
  | 'rolesPermissions'
  | 'permissionSetup'
  | 'accessPolicies'
  | 'systemConfiguration'
  | 'systemParameters'
  | 'rankingStudio'
  | 'systemAudit'
  | 'tasks'
  | 'personalKpis'
  | 'review'
  | 'positions'
  | 'kpiDefinitions'
  | 'evaluationProfiles'
  | 'workTypes'
  | 'businessObjectives'
  | 'targets'
  | 'reports'
  | 'audit'
  | 'users'
  | 'settings';

export interface NavigationItem {
  id: MenuKey;
  icon: string;
  route?: string;
  /** One permission, or several of which any one is enough. */
  permission?: string | readonly string[];
  children?: NavigationItem[];
}

const ROLE_CODES: Readonly<Record<RoleCode, WorkspaceRole>> = {
  [ROLE.employee]: 'employee',
  [ROLE.deptManager]: 'departmentManager',
  [ROLE.branchManager]: 'branchManager',
  [ROLE.verifier]: 'qa',
  [ROLE.systemAdmin]: 'admin',
};

const WORKSPACE_TO_ROLE_CODE: Readonly<Record<WorkspaceRole, RoleCode>> = {
  employee: ROLE.employee,
  departmentManager: ROLE.deptManager,
  branchManager: ROLE.branchManager,
  qa: ROLE.verifier,
  admin: ROLE.systemAdmin,
};

export function workspaceForRoleCode(code: string): WorkspaceRole | null {
  return ROLE_CODES[code.trim().toUpperCase() as RoleCode] ?? null;
}

export function roleCodeForWorkspace(workspace: WorkspaceRole): RoleCode {
  return WORKSPACE_TO_ROLE_CODE[workspace];
}

export function menuItemsForPermission(permissionCode: string): MenuKey[] {
  const normalized = permissionCode.trim().toUpperCase();
  const matches: MenuKey[] = [];
  for (const item of ITEMS) {
    const all = [item, ...(item.children ?? [])];
    for (const candidate of all) {
      if (!candidate.permission) continue;
      const required = [candidate.permission].flat().map((code) => code.toUpperCase());
      if (required.includes(normalized)) {
        matches.push(candidate.id);
      }
    }
  }
  return matches;
}

export const ROLE_MENUS: Readonly<Record<WorkspaceRole, readonly MenuKey[]>> = {
  employee: [
    'overview',
    'myWork',
    'mySubmissions',
    'myCampaigns',
    'handoverDelegation',
    'myPerformance',
    'myTargets',
    'appeals',
    'notifications',
    'myProfile',
  ],
  departmentManager: [
    'overview',
    'employees',
    'teamWork',
    'handoverDelegation',
    'reviewVerify',
    'reconciliation',
    'myPerformance',
    'teamPerformance',
    'departmentPerformance',
    'businessObjectives',
    'targetAllocation',
    'targetsAndCampaigns',
    'appeals',
    'notifications',
    'myProfile',
  ],
  branchManager: [
    'overview',
    'organization',
    'myWork',
    'branchWork',
    'handoverDelegation',
    'reviewVerify',
    'reconciliation',
    'branchPerformance',
    'departmentPerformance',
    'businessObjectives',
    'targetPlan',
    'targetsAndCampaigns',
    'kpiDefinitions',
    'evaluationProfiles',
    'workTypes',
    'appeals',
    'notifications',
    'myProfile',
  ],
  qa: [
    'overview',
    'dataImport',
    'importHistory',
    'reconciliation',
    'verificationQueue',
    'appeals',
    'riskEvents',
    'notifications',
    'myProfile',
  ],
  admin: [
    'overview',
    'accounts',
    'rolesPermissions',
    'permissionSetup',
    'accessPolicies',
    'businessObjectives',
    'workTypes',
    'kpiDefinitions',
    'evaluationProfiles',
    'systemConfiguration',
    'systemParameters',
    'rankingStudio',
    'systemAudit',
    'dataImport',
    'importHistory',
    'notifications',
    'myProfile',
  ],
};

const ITEMS: readonly NavigationItem[] = [
  { id: 'overview', icon: 'dashboard', route: '/home' },
  { id: 'myWork', icon: 'myWork', route: '/my-work', permission: 'WORK_READ' },
  { id: 'mySubmissions', icon: 'mySubmissions', route: '/submissions', permission: 'WORK_READ' },
  {
    id: 'myCampaigns',
    icon: 'targetsAndCampaigns',
    route: '/my-campaigns',
    permission: 'CAMPAIGN_CONTACT',
  },
  { id: 'myTargets', icon: 'targetsAndCampaigns', route: '/my-targets' },
  { id: 'myPerformance', icon: 'myPerformance', route: '/my-evaluation' },
  { id: 'appeals', icon: 'reportsComplaints', route: '/appeals' },
  { id: 'notifications', icon: 'notifications', route: '/notifications' },
  { id: 'myProfile', icon: 'myProfile', route: '/employee-detail/me' },
  { id: 'employees', icon: 'people', route: '/employees' },
  {
    id: 'organization',
    icon: 'organization',
    children: [
      { id: 'departments', icon: 'departments', route: '/departments' },
      { id: 'jobPositions', icon: 'jobPositions', route: '/job-positions' },
      { id: 'reportingLines', icon: 'reportingLines' },
    ],
  },
  { id: 'employeeData', icon: 'employeeData', permission: 'KPI_READ' },
  { id: 'teamWork', icon: 'teamWork', route: '/my-work', permission: 'WORK_READ' },
  { id: 'handoverDelegation', icon: 'handoverDelegation', route: '/handovers' },
  {
    id: 'reviewVerify',
    icon: 'reviewVerify',
    route: '/review-verify',
    permission: 'VERIFICATION_DECIDE',
  },
  {
    id: 'reconciliation',
    icon: 'reviewVerify',
    route: '/reconciliations',
    permission: 'RECONCILIATION_READ',
  },
  {
    id: 'dataImport',
    icon: 'employeeData',
    route: '/data-import',
    // SCR-ADM-06 upload and SCR-ADM-07 history (UC29/UC31/UC33), same permission as the API.
    permission: 'TRANSACTION_IMPORT_MANAGE',
  },
  {
    id: 'importHistory',
    icon: 'systemAudit',
    route: '/import-history',
    permission: 'TRANSACTION_IMPORT_MANAGE',
  },
  { id: 'teamPerformance', icon: 'teamPerformance', route: '/evaluations' },
  {
    // SCR-STRAT-04 year plan: `/target-setup` is the plan list; a year opens at `/target-setup/:year`.
    id: 'targetPlan',
    icon: 'targetsAndCampaigns',
    route: '/target-setup',
    permission: 'TARGET_MANAGE',
  },
  {
    // The department manager's employee targets (year list → split, re-split, transfer).
    id: 'targetAllocation',
    icon: 'targetsAndCampaigns',
    route: '/target-allocation',
    permission: 'TARGET_MANAGE',
  },
  {
    id: 'targetsAndCampaigns',
    icon: 'targetsAndCampaigns',
    route: '/campaigns',
    permission: 'TARGET_MANAGE',
  },
  { id: 'branchWork', icon: 'branchWork' },
  {
    id: 'branchPerformance',
    icon: 'branchPerformance',
    route: '/branch-performance',
    // SCR-PRF-03 reads the branch overview, so it needs what its route guard needs (organizationGuard).
    permission: 'ORGANIZATION_READ',
  },
  { id: 'departmentPerformance', icon: 'departmentPerformance', route: '/department-performance' },
  {
    id: 'verificationQueue',
    icon: 'verificationQueue',
    route: '/qa-queue',
    // The QA queue (SCR-REV-06): quality flags and the 5% re-verification samples.
    permission: 'QUALITY_FLAG_READ',
  },
  { id: 'escalatedCases', icon: 'escalatedCases' },
  { id: 'auditReview', icon: 'auditReview' },
  { id: 'riskEvents', icon: 'riskEvents', route: '/risk-events', permission: 'RISK_EVENT_READ' },
  { id: 'reportsAnalytics', icon: 'reportsAnalytics', permission: 'EVALUATION_READ' },
  { id: 'accounts', icon: 'people', route: '/user-accounts' },
  { id: 'rolesPermissions', icon: 'people', route: '/roles', permission: 'ROLE_UPDATE' },
  {
    id: 'permissionSetup',
    icon: 'shield',
    route: '/role-permissions',
    permission: 'ROLE_UPDATE',
  },
  { id: 'accessPolicies', icon: 'accessPolicies' },
  { id: 'systemConfiguration', icon: 'systemConfiguration', route: '/sidebar-settings' },
  { id: 'systemParameters', icon: 'sliders', route: '/system-parameters' },
  { id: 'rankingStudio', icon: 'target', route: '/ranking-studio' },
  { id: 'systemAudit', icon: 'systemAudit', route: '/audit-logs' },
  // Legacy items for backward compat
  { id: 'tasks', icon: 'myWork', route: '/my-work', permission: 'WORK_READ' },
  { id: 'personalKpis', icon: 'employeeData', permission: 'KPI_READ' },
  {
    id: 'review',
    icon: 'reviewVerify',
    route: '/review-verify',
    permission: 'VERIFICATION_DECIDE',
  },
  { id: 'positions', icon: 'jobPositions' },
  {
    id: 'kpiDefinitions',
    icon: 'reportsAnalytics',
    route: '/kpi-definitions',
    // The System Admin maintains the catalog; the Branch Manager approves it.
    permission: ['KPI_MANAGE', 'KPI_APPROVE'],
  },
  {
    id: 'evaluationProfiles',
    icon: 'auditReview',
    route: '/evaluation-profiles',
    permission: 'KPI_READ',
  },
  { id: 'workTypes', icon: 'myWork', route: '/work-types' },
  {
    id: 'businessObjectives',
    icon: 'target',
    route: '/business-objectives',
    permission: 'OBJECTIVE_READ',
  },
  { id: 'targets', icon: 'targetsAndCampaigns', permission: 'TARGET_MANAGE' },
  { id: 'reports', icon: 'reportsAnalytics', permission: 'EVALUATION_READ' },
  { id: 'audit', icon: 'auditReview' },
  { id: 'users', icon: 'people' },
  { id: 'settings', icon: 'systemConfiguration' },
];

@Injectable({ providedIn: 'root' })
export class NavigationService {
  private readonly api = inject(SidebarConfigurationService);
  readonly configurations = signal<SidebarConfiguration[]>([]);
  private readonly refreshVersion = signal(0);
  readonly loading = signal(false);
  readonly loadFailed = signal(false);
  readonly catalog = ITEMS;
  readonly workspaceRoles = Object.keys(ROLE_MENUS) as WorkspaceRole[];
  readonly adminOnlyRoutes: readonly string[] = [
    '/sidebar-settings',
    '/system-parameters',
    '/ranking-studio',
    '/roles',
    '/role-permissions',
    '/user-accounts',
    '/audit-logs',
  ];
  readonly routeOptions = [
    '/home',
    '/my-work',
    '/work-monitor',
    '/submissions',
    '/my-targets',
    '/my-campaigns',
    '/my-evaluation',
    '/evaluations',
    '/departments',
    '/department-performance',
    '/branch-performance',
    '/branch-performance/evaluations',
    '/employee-detail',
    '/employee-profile',
    '/work-types',
    '/business-objectives',
    '/evaluation-profiles',
    '/work-type-detail',
    '/review-verify',
    '/reconciliations',
    '/data-import',
    '/import-history',
    '/appeals',
    '/notifications',
    '/kpi-definitions',
    '/campaigns',
    '/target-allocation',
    '/target-setup',
    '/sidebar-settings',
    '/system-parameters',
    '/ranking-studio',
    '/roles',
    '/role-permissions',
    '/user-accounts',
    '/audit-logs',
  ];
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly currentUrl = toSignal(
    this.router.events.pipe(filter((e): e is NavigationEnd => e instanceof NavigationEnd)),
    { initialValue: null },
  );
  readonly collapsed = signal(false);
  readonly mobileOpen = signal(false);
  readonly expandedGroups = signal<Set<MenuKey>>(new Set());
  readonly roles = computed(() => [
    ...new Set(
      (this.auth.currentUser()?.roles ?? [])
        .map((code) => ROLE_CODES[normalizeRole(code) as RoleCode])
        .filter((role): role is WorkspaceRole => role !== undefined),
    ),
  ]);
  readonly isAdmin = computed(() => this.roles().includes('admin'));
  /** A department or branch manager: someone who also oversees other people's work. */
  readonly isManager = computed(() =>
    this.roles().some((role) => role === 'departmentManager' || role === 'branchManager'),
  );

  constructor() {
    effect((onCleanup) => {
      const user = this.auth.currentUser();
      this.refreshVersion();
      this.configurations.set([]);
      this.loadFailed.set(false);
      this.loading.set(!!user);
      if (!user) return;
      const subscription = this.api.current().subscribe({
        next: (configs) => {
          this.configurations.set(configs);
          this.loading.set(false);
        },
        error: () => {
          this.loadFailed.set(true);
          this.loading.set(false);
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }

  reload(): void {
    this.refreshVersion.update((version) => version + 1);
  }

  buildItems(
    ids: readonly MenuKey[],
    routes: Partial<Record<MenuKey, string>> = {},
  ): NavigationItem[] {
    return ids.flatMap<NavigationItem>((id) => {
      const item = ITEMS.find((candidate) => candidate.id === id);
      if (!item) return [];
      if (!item.children) return [{ ...item, route: routes[id] ?? item.route }];
      return [
        {
          ...item,
          children: ids.flatMap((childId) => {
            const child = item.children?.find((candidate) => candidate.id === childId);
            return child ? [{ ...child, route: routes[childId] ?? child.route }] : [];
          }),
        },
      ];
    });
  }

  readonly items = computed(() => {
    const user = this.auth.currentUser();
    if (!user) return [];
    const roleConfigs = this.roles().flatMap(
      (role) => this.configurations().find((config) => config.role === role) ?? [],
    );
    const ids: MenuKey[] = [];
    const routes: Partial<Record<MenuKey, string>> = {};
    for (const config of roleConfigs) {
      for (const id of config.itemIds) {
        if (ids.includes(id)) continue;
        ids.push(id);
        if (config.routes?.[id] !== undefined) routes[id] = config.routes[id];
      }
    }
    const permissions = new Set(
      user.permissions.map((p) => p.toUpperCase().replace(/[.:-]/g, '_')),
    );
    return this.buildItems(ids, routes).filter(
      (item) =>
        (!['systemConfiguration', 'systemParameters', 'rankingStudio', 'permissionSetup'].includes(
          item.id,
        ) ||
          this.isAdmin()) &&
        (!item.permission || [item.permission].flat().some((code) => permissions.has(code))),
    );
  });
  readonly currentPageKey = computed((): MenuKey | null => {
    // Depend on currentUrl signal so this recomputes on navigation
    this.currentUrl();
    const url = this.router.url.split('?')[0];
    const allItems = this.items().flatMap((item) =>
      item.children ? [item, ...item.children] : [item],
    );
    // Find longest matching route (most specific match wins)
    const match = allItems
      .filter((item) => item.route && url.startsWith(item.route))
      .sort((a, b) => (b.route?.length ?? 0) - (a.route?.length ?? 0))[0];
    return match?.id ?? null;
  });
  toggleCollapsed(): void {
    this.collapsed.update((value) => !value);
  }
  toggleMobile(): void {
    this.mobileOpen.update((value) => !value);
  }
  closeMobile(): void {
    this.mobileOpen.set(false);
  }
  toggleGroup(id: MenuKey): void {
    this.expandedGroups.update((groups) => {
      const next = new Set(groups);
      if (next.has(id)) {
        next.delete(id);
      } else {
        next.add(id);
      }
      return next;
    });
  }
  isGroupExpanded(id: MenuKey): boolean {
    return this.expandedGroups().has(id);
  }
}
