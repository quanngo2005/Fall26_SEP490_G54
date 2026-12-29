import { Routes } from '@angular/router';
import { authGuard } from './core/auth.guard';
import { adminGuard } from './core/admin.guard';
import { organizationGuard } from './core/organization.guard';
import { branchEvaluationGuard } from './core/branch-evaluation.guard';
import { targetManageGuard } from './core/target-manage.guard';
import { qaQueueGuard } from './core/qa-queue.guard';
import { riskEventGuard } from './core/risk-event.guard';
import { appealQueueGuard, appealsHomeRedirect, ownAppealsGuard } from './core/appeal-queue.guard';
import { departmentEvaluationGuard } from './core/department-evaluation.guard';
import { myCampaignsGuard } from './core/my-campaigns.guard';
import { personalEvaluationGuard } from './core/personal-evaluation.guard';
import { reconciliationGuard } from './core/reconciliation.guard';
import { transactionImportGuard } from './core/transaction-import.guard';
import { permissionGuard } from './core/permission.guard';

export const routes: Routes = [
  {
    path: 'sidebar-settings',
    canActivate: [authGuard, adminGuard],
    loadComponent: () =>
      import('./features/sidebar-settings/sidebar-settings.component').then(
        (m) => m.SidebarSettingsComponent,
      ),
  },
  {
    path: 'system-parameters',
    canActivate: [authGuard, adminGuard],
    title: 'Tham số hệ thống',
    loadComponent: () =>
      import('./features/system-parameters/system-parameters.component').then(
        (m) => m.SystemParametersComponent,
      ),
  },
  {
    path: 'ranking-studio',
    canActivate: [authGuard, adminGuard],
    title: 'Thiết kế gợi ý xếp hạng',
    loadComponent: () =>
      import('./features/system-parameters/ranking-studio.component').then(
        (m) => m.RankingStudioComponent,
      ),
  },
  {
    path: 'audit-logs',
    canActivate: [authGuard, adminGuard],
    title: 'Nhật ký audit',
    loadComponent: () =>
      import('./features/audit-logs/audit-log-list.component').then((m) => m.AuditLogListComponent),
  },
  {
    path: 'roles',
    canActivate: [authGuard, adminGuard],
    title: 'Vai trò & quyền',
    loadComponent: () =>
      import('./features/role-permissions/role-list.component').then((m) => m.RoleListComponent),
  },
  {
    path: 'user-accounts',
    canActivate: [authGuard, adminGuard],
    title: 'Tài khoản người dùng',
    loadComponent: () =>
      import('./features/user-accounts/user-account-list.component').then(
        (m) => m.UserAccountListComponent,
      ),
  },
  {
    path: 'data-import',
    canActivate: [authGuard, transactionImportGuard],
    title: 'Nhập dữ liệu',
    loadComponent: () =>
      import('./features/data-import/data-import.component').then((m) => m.DataImportComponent),
  },
  {
    path: 'import-history',
    canActivate: [authGuard, transactionImportGuard],
    title: 'Lịch sử nhập',
    loadComponent: () =>
      import('./features/import-history/import-history-list.component').then(
        (m) => m.ImportHistoryListComponent,
      ),
  },
  {
    path: 'role-permissions',
    canActivate: [authGuard, adminGuard],
    title: 'Thiết lập quyền',
    loadComponent: () =>
      import('./features/role-permissions/role-permission-matrix.component').then(
        (m) => m.RolePermissionMatrixComponent,
      ),
  },
  {
    path: 'target-setup',
    pathMatch: 'full',
    canActivate: [authGuard, targetManageGuard],
    title: 'Kế hoạch chỉ tiêu năm',
    loadComponent: () =>
      import('./features/target-setup/list/target-plan-list-page.component').then(
        (m) => m.TargetPlanListPageComponent,
      ),
  },
  {
    path: 'target-setup/requests',
    canActivate: [authGuard, targetManageGuard],
    title: 'Yêu cầu chờ duyệt',
    loadComponent: () =>
      import('./features/target-setup/requests/target-requests-page.component').then(
        (m) => m.TargetRequestsPageComponent,
      ),
  },
  {
    path: 'target-setup/:year',
    canActivate: [authGuard, targetManageGuard],
    title: 'Phân bổ mục tiêu',
    loadComponent: () =>
      import('./features/target-setup/plan/target-plan-page.component').then(
        (m) => m.TargetPlanPageComponent,
      ),
  },
  {
    path: 'target-allocation',
    pathMatch: 'full',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Mục tiêu nhân viên',
    loadComponent: () =>
      import('./features/target-allocation/list/employee-plan-list-page.component').then(
        (m) => m.EmployeePlanListPageComponent,
      ),
  },
  {
    path: 'target-allocation/:year/transfer',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Chuyển chỉ tiêu',
    loadComponent: () =>
      import('./features/target-allocation/transfer/employee-transfer-page.component').then(
        (m) => m.EmployeeTransferPageComponent,
      ),
  },
  {
    path: 'target-allocation/:year/adjust',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Điều chỉnh chỉ tiêu',
    loadComponent: () =>
      import('./features/target-allocation/change/employee-change-page.component').then(
        (m) => m.EmployeeChangePageComponent,
      ),
  },
  {
    path: 'target-allocation/:year/secondary',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Giao thêm chỉ tiêu phụ',
    data: { kind: 'SECONDARY' },
    loadComponent: () =>
      import('./features/target-allocation/change/employee-change-page.component').then(
        (m) => m.EmployeeChangePageComponent,
      ),
  },
  {
    path: 'target-allocation/:year/requests',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Yêu cầu đã gửi',
    loadComponent: () =>
      import('./features/target-allocation/change/employee-requests-page.component').then(
        (m) => m.EmployeeRequestsPageComponent,
      ),
  },
  {
    path: 'target-allocation/feedback',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Góp ý của nhân viên',
    loadComponent: () =>
      import('./features/target-allocation/feedback/employee-feedback-page.component').then(
        (m) => m.EmployeeFeedbackPageComponent,
      ),
  },
  {
    path: 'target-allocation/:year/feedback',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Góp ý của nhân viên',
    loadComponent: () =>
      import('./features/target-allocation/feedback/employee-feedback-page.component').then(
        (m) => m.EmployeeFeedbackPageComponent,
      ),
  },
  {
    path: 'target-allocation/:year/revision',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Chia lại theo phiên bản BM',
    loadComponent: () =>
      import('./features/target-allocation/revision/employee-revision-page.component').then(
        (m) => m.EmployeeRevisionPageComponent,
      ),
  },
  {
    path: 'target-allocation/:year/:period',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Theo dõi chỉ tiêu nhân viên',
    loadComponent: () =>
      import('./features/target-allocation/period/employee-period-page.component').then(
        (m) => m.EmployeePeriodPageComponent,
      ),
  },
  {
    path: 'target-allocation/:year',
    canActivate: [authGuard, permissionGuard('TARGET_MANAGE')],
    title: 'Giao chỉ tiêu nhân viên',
    loadComponent: () =>
      import('./features/target-allocation/plan/employee-plan-page.component').then(
        (m) => m.EmployeePlanPageComponent,
      ),
  },
  {
    path: 'login',
    loadComponent: () =>
      import('./features/auth/login-page.component').then((module) => module.LoginPageComponent),
  },
  {
    path: 'home',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/home/home-page.component').then((module) => module.HomePageComponent),
  },
  {
    path: 'departments',
    canActivate: [authGuard, organizationGuard],
    title: 'Chi nhánh',
    loadComponent: () =>
      import('./features/departments/department-list.component').then(
        (module) => module.DepartmentListComponent,
      ),
  },
  {
    path: 'job-positions',
    canActivate: [authGuard, organizationGuard],
    title: 'Vị trí công việc',
    loadComponent: () =>
      import('./features/job-positions/job-position-list.component').then(
        (m) => m.JobPositionListComponent,
      ),
  },
  {
    path: 'department-performance',
    canActivate: [authGuard, organizationGuard],
    title: 'Hiệu suất phòng ban',
    loadComponent: () =>
      import('./features/departments/department-view.component').then(
        (module) => module.DepartmentViewComponent,
      ),
  },
  {
    path: 'evaluations/form',
    canActivate: [authGuard],
    title: 'Đánh giá nhân viên',
    loadComponent: () =>
      import('./features/evaluations/evaluation-form.component').then(
        (m) => m.EvaluationFormComponent,
      ),
  },
  {
    path: 'evaluations',
    canActivate: [authGuard, departmentEvaluationGuard],
    title: 'Đánh giá nhân viên',
    loadComponent: () =>
      import('./features/evaluations/evaluations.component').then((m) => m.EvaluationsComponent),
  },
  {
    path: 'evaluations/department-ranking',
    canActivate: [authGuard, departmentEvaluationGuard],
    title: 'Xếp hạng Phòng',
    loadComponent: () =>
      import('./features/evaluations/department-ranking/department-ranking.component').then(
        (m) => m.DepartmentRankingComponent,
      ),
  },
  {
    path: 'branch-performance',
    canActivate: [authGuard, organizationGuard, permissionGuard('CAMPAIGN_READ')],
    title: 'Hiệu suất chi nhánh',
    loadComponent: () =>
      import('./features/branch-performance/branch-performance.component').then(
        (module) => module.BranchPerformanceComponent,
      ),
  },
  {
    path: 'branch-performance/evaluations',
    canActivate: [authGuard, branchEvaluationGuard],
    title: 'Đánh giá Chi nhánh',
    loadComponent: () =>
      import('./features/evaluations/branch-evaluations.component').then(
        (m) => m.BranchEvaluationsComponent,
      ),
  },
  {
    path: 'branch-performance/evaluations/approval',
    canActivate: [authGuard, branchEvaluationGuard],
    title: 'Phê duyệt xếp hạng phòng ban',
    loadComponent: () =>
      import('./features/evaluations/department-ranking-approval/department-ranking-approval.component').then(
        (m) => m.DepartmentRankingApprovalComponent,
      ),
  },
  {
    path: 'branch-performance/evaluations/:periodId/approval',
    redirectTo: 'branch-performance/evaluations/approval',
  },
  {
    path: 'employees',
    canActivate: [authGuard, permissionGuard('EMPLOYEE_READ')],
    title: 'Nhân viên',
    loadComponent: () =>
      import('./features/employees/employee-list.component').then((m) => m.EmployeeListComponent),
  },
  {
    path: 'employee-detail',
    canActivate: [authGuard],
    title: 'Hồ sơ Cán bộ',
    loadComponent: () =>
      import('./features/employee-detail/employee-detail.component').then(
        (m) => m.EmployeeDetailComponent,
      ),
  },
  {
    // One employee's record; the employee code travels in the navigation state, never in the URL.
    // A path of its own (not the picker's) so Back from a record returns to the picker.
    path: 'employee-detail/profile',
    canActivate: [authGuard],
    title: 'Hồ sơ Cán bộ',
    loadComponent: () =>
      import('./features/employee-detail/employee-detail.component').then(
        (m) => m.EmployeeDetailComponent,
      ),
  },
  {
    path: 'employee-detail/me',
    data: { self: true },
    canActivate: [authGuard],
    title: 'Hồ sơ Cán bộ',
    loadComponent: () =>
      import('./features/employee-detail/employee-detail.component').then(
        (m) => m.EmployeeDetailComponent,
      ),
  },
  {
    path: 'work-types',
    canActivate: [authGuard, organizationGuard],
    title: 'Work Types',
    loadComponent: () =>
      import('./features/work-types/work-type-list.component').then((m) => m.WorkTypeListComponent),
  },
  {
    path: 'business-objectives',
    canActivate: [authGuard, permissionGuard('OBJECTIVE_READ')],
    title: 'Business Objectives',
    loadComponent: () =>
      import('./features/business-objectives/business-objectives-page.component').then(
        (m) => m.BusinessObjectivesPageComponent,
      ),
  },
  {
    path: 'evaluation-profiles',
    canActivate: [authGuard, organizationGuard, permissionGuard('KPI_READ')],
    title: 'Evaluation Profile',
    loadComponent: () =>
      import('./features/evaluation-profiles/evaluation-profile-list.component').then(
        (m) => m.EvaluationProfileListComponent,
      ),
  },
  {
    path: 'evaluation-profiles/detail',
    canActivate: [authGuard, organizationGuard, permissionGuard('KPI_READ')],
    title: 'Evaluation Profile',
    loadComponent: () =>
      import('./features/evaluation-profiles/evaluation-profile-detail.component').then(
        (m) => m.EvaluationProfileDetailComponent,
      ),
  },
  {
    path: 'work-type-detail',
    canActivate: [authGuard],
    title: 'Work Type Detail',
    loadComponent: () =>
      import('./features/work-type-detail/work-type-detail.component').then(
        (m) => m.WorkTypeDetailComponent,
      ),
  },
  {
    path: 'review-verify',
    canActivate: [authGuard, permissionGuard('VERIFICATION_DECIDE')],
    title: 'Thẩm định kết quả công việc',
    loadComponent: () =>
      import('./features/review-verify/review-verify.component').then(
        (m) => m.ReviewVerifyComponent,
      ),
  },
  {
    path: 'submissions',
    canActivate: [authGuard],
    title: 'Lịch sử nộp kết quả',
    loadComponent: () =>
      import('./features/my-submissions/my-submissions.component').then(
        (m) => m.MySubmissionsComponent,
      ),
  },
  {
    path: 'risk-events',
    canActivate: [authGuard, riskEventGuard],
    title: 'Sự kiện rủi ro',
    loadComponent: () =>
      import('./features/risk-events/risk-events.component').then((m) => m.RiskEventsComponent),
  },
  {
    path: 'qa-queue',
    canActivate: [authGuard, qaQueueGuard],
    title: 'Hàng chờ QA',
    loadComponent: () =>
      import('./features/qa-queue/qa-queue.component').then((m) => m.QaQueueComponent),
  },
  {
    path: 'qa-queue/detail',
    canActivate: [authGuard, qaQueueGuard],
    title: 'Quyết định QA',
    loadComponent: () =>
      import('./features/qa-queue/qa-queue-detail.component').then((m) => m.QaQueueDetailComponent),
  },
  {
    path: 'reconciliations',
    canActivate: [authGuard, reconciliationGuard],
    title: 'Kết quả đối soát',
    loadComponent: () =>
      import('./features/reconciliations/reconciliation-list.component').then(
        (m) => m.ReconciliationListComponent,
      ),
  },
  {
    path: 'reconciliations/detail',
    canActivate: [authGuard, reconciliationGuard],
    title: 'Chi tiết đối soát',
    loadComponent: () =>
      import('./features/reconciliations/reconciliation-detail.component').then(
        (m) => m.ReconciliationDetailComponent,
      ),
  },
  {
    path: 'notifications',
    canActivate: [authGuard],
    title: 'Thông báo',
    loadComponent: () =>
      import('./features/notifications/notification-list.component').then(
        (m) => m.NotificationListComponent,
      ),
  },
  {
    path: 'appeals',
    pathMatch: 'full',
    redirectTo: appealsHomeRedirect,
  },
  {
    path: 'appeals/mine',
    canActivate: [authGuard, ownAppealsGuard],
    title: 'Kháng nghị của tôi',
    loadComponent: () =>
      import('./features/appeals/my-appeals.component').then((m) => m.MyAppealsComponent),
  },
  {
    path: 'appeals/department',
    canActivate: [authGuard, appealQueueGuard],
    title: 'Kháng nghị phòng ban',
    loadComponent: () =>
      import('./features/appeals/department-appeals.component').then(
        (m) => m.DepartmentAppealsComponent,
      ),
  },
  {
    path: 'appeals/detail',
    canActivate: [authGuard],
    title: 'Chi tiết khiếu nại',
    loadComponent: () =>
      import('./features/appeals/department-appeal-detail.component').then(
        (m) => m.DepartmentAppealDetailComponent,
      ),
  },
  {
    path: 'appeals/department/detail',
    canActivate: [authGuard, appealQueueGuard],
    title: 'Chi tiết khiếu nại',
    loadComponent: () =>
      import('./features/appeals/department-appeal-detail.component').then(
        (m) => m.DepartmentAppealDetailComponent,
      ),
  },
  {
    path: 'my-evaluation',
    canActivate: [authGuard, personalEvaluationGuard],
    title: 'Kết quả đánh giá của tôi',
    loadComponent: () =>
      import('./features/my-evaluation/my-evaluation.component').then(
        (m) => m.MyEvaluationComponent,
      ),
  },
  {
    path: 'my-targets',
    canActivate: [authGuard],
    title: 'Mục tiêu của tôi',
    loadComponent: () =>
      import('./features/my-targets/my-targets.component').then((m) => m.MyTargetsComponent),
  },
  {
    path: 'my-work',
    canActivate: [authGuard, permissionGuard('WORK_READ')],
    title: 'Công việc',
    loadComponent: () =>
      import('./features/work-board/work-board.component').then((m) => m.WorkBoardComponent),
  },
  {
    path: 'work-monitor',
    canActivate: [authGuard, permissionGuard('WORK_READ')],
    title: 'Giám sát tải việc',
    data: { view: 'monitor' },
    loadComponent: () =>
      import('./features/work-board/work-board.component').then((m) => m.WorkBoardComponent),
  },
  {
    path: 'work-announcements',
    canActivate: [authGuard, permissionGuard('NOTIFICATION_SEND')],
    title: 'Soạn thông báo nhóm',
    loadComponent: () =>
      import('./features/work-board/work-announcement-composer.component').then(
        (m) => m.WorkAnnouncementComposerComponent,
      ),
  },
  {
    path: 'handovers',
    canActivate: [authGuard],
    title: 'Việc được chuyển đến',
    data: { view: 'handovers' },
    loadComponent: () =>
      import('./features/work-board/work-board.component').then((m) => m.WorkBoardComponent),
  },
  {
    path: 'kpi-definitions',
    canActivate: [authGuard, permissionGuard('KPI_MANAGE', 'KPI_APPROVE')],
    title: 'KPI Definitions',
    loadComponent: () =>
      import('./features/kpi-definitions/kpi-definitions.component').then(
        (m) => m.KpiDefinitionsComponent,
      ),
  },
  {
    path: 'campaigns',
    canActivate: [authGuard, permissionGuard('CAMPAIGN_READ')],
    title: 'Chiến dịch',
    loadComponent: () =>
      import('./features/campaigns/campaign-list.component').then((m) => m.CampaignListComponent),
  },
  {
    path: 'campaigns/approval',
    canActivate: [authGuard, permissionGuard('CAMPAIGN_READ')],
    title: 'Duyệt kế hoạch chiến dịch',
    loadComponent: () =>
      import('./features/campaigns/campaign-approval.component').then(
        (m) => m.CampaignApprovalComponent,
      ),
  },
  {
    path: 'my-campaigns',
    canActivate: [authGuard, myCampaignsGuard],
    title: 'Chiến dịch của tôi',
    loadComponent: () =>
      import('./features/my-campaigns/my-campaigns.component').then((m) => m.MyCampaignsComponent),
  },
  {
    path: 'my-campaigns/:id',
    canActivate: [authGuard, myCampaignsGuard],
    title: 'Khách hàng của tôi',
    loadComponent: () =>
      import('./features/my-campaigns/my-campaign-customers.component').then(
        (m) => m.MyCampaignCustomersComponent,
      ),
  },
  {
    path: 'campaigns/detail',
    canActivate: [authGuard, permissionGuard('CAMPAIGN_READ')],
    title: 'Chi tiết chiến dịch',
    loadComponent: () =>
      import('./features/campaigns/campaign-detail.component').then(
        (m) => m.CampaignDetailComponent,
      ),
  },
  { path: '', pathMatch: 'full', redirectTo: 'login' },
  { path: '**', redirectTo: 'login' },
];
