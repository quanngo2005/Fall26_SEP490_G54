import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { AuthService } from '../../core/auth.service';
import { canViewQaQueue } from '../../core/qa-queue.guard';
import { hasRole, ROLE } from '../../core/role-codes';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { AdminDashboardComponent } from './admin-dashboard/admin-dashboard.component';
import { QaDashboardComponent } from './qa-dashboard/qa-dashboard.component';
import { SalesDashboardComponent } from './sales-dashboard/sales-dashboard.component';
import { UnitDashboardComponent } from './unit-dashboard/unit-dashboard.component';

@Component({
  selector: 'app-home-page',
  imports: [
    NgTemplateOutlet,
    HeaderComponent,
    SidebarComponent,
    AdminDashboardComponent,
    QaDashboardComponent,
    SalesDashboardComponent,
    UnitDashboardComponent,
  ],
  templateUrl: './home-page.component.html',
  styleUrl: './home-page.component.scss',
})
export class HomePageComponent extends LocalizedComponent {
  protected readonly currentUser = inject(AuthService).currentUser;
  protected readonly showAdminDashboard = computed(() =>
    hasRole(this.currentUser()?.roles, ROLE.systemAdmin),
  );
  /** QA / VERIFIER (`quality_flag:read`, or full access) land on the QA dashboard (SCR-PRF-04); SYSTEM_ADMIN lands on Admin Dashboard. */
  protected readonly showQaDashboard = computed(
    () => !this.showAdminDashboard() && canViewQaQueue(this.currentUser()?.permissions),
  );
  protected readonly showSalesDashboard = computed(() =>
    hasRole(this.currentUser()?.roles, ROLE.employee),
  );
  protected readonly showUnitDashboard = computed(() =>
    hasRole(this.currentUser()?.roles, ROLE.deptManager, ROLE.branchManager),
  );
}
