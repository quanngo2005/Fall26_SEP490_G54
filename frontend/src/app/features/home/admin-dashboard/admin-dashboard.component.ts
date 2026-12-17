import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, of, startWith, Subject, switchMap, tap } from 'rxjs';
import {
  AdminAuditLogItem,
  AdminBranchAccountCount,
  AdminDashboard,
  AdminRoleAccountCount,
} from '../../../core/admin-dashboard.models';
import { AdminDashboardService } from '../../../core/admin-dashboard.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { StatusBadgeComponent, StatusBadgeTone } from '../../../shared/ui';
import { fill } from '../qa-dashboard/qa-dashboard-display';
import { AdminAuditDetailDrawerComponent } from './admin-audit-detail-drawer.component';

type CardTone = 'blue' | 'amber' | 'red' | 'slate';

interface AdminCard {
  id: string;
  tone: CardTone;
  label: string;
  count: number;
  pill: string;
  route: string;
}

interface AttentionNotice {
  summary: string;
  route: string;
}

/** System Administrator Action Center shown on `/home` for `SYSTEM_ADMIN`. */
@Component({
  selector: 'app-admin-dashboard',
  imports: [RouterLink, StatusBadgeComponent, AdminAuditDetailDrawerComponent],
  templateUrl: './admin-dashboard.component.html',
  styleUrls: ['./admin-dashboard.component.scss', './admin-dashboard.part2.scss'],
})
export class AdminDashboardComponent extends LocalizedComponent {
  private readonly service = inject(AdminDashboardService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();

  protected readonly data = signal<AdminDashboard | null>(null);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly selectedAuditLogId = signal<string | null>(null);

  protected readonly text = computed(() => this.localization.adminDashboard);

  protected readonly asOf = computed(() => {
    const data = this.data();
    if (!data) return '';
    const pattern = `HH:mm · ${this.i18n.currentFormatConfig().date}`;
    return fill(this.text().asOf, { time: this.i18n.formatDate(data.asOf, pattern) });
  });

  protected readonly attention = computed<AttentionNotice | null>(() => {
    const data = this.data();
    if (!data) return null;
    const t = this.text().attention;
    const items: { text: string; route: string }[] = [];

    if (data.accounts.employeesWithoutAccountCount > 0) {
      items.push({
        text: fill(t.unassignedEmployees, { count: data.accounts.employeesWithoutAccountCount }),
        route: '/user-accounts',
      });
    }
    if (data.accounts.lockedCount > 0) {
      items.push({
        text: fill(t.lockedAccounts, { count: data.accounts.lockedCount }),
        route: '/user-accounts',
      });
    }
    const pendingKpis =
      data.catalog.kpis.draftCount +
      data.catalog.kpis.pendingApprovalCount +
      data.catalog.kpis.rejectedCount;
    if (pendingKpis > 0) {
      items.push({
        text: fill(t.pendingKpis, { count: pendingKpis }),
        route: '/kpi-definitions',
      });
    }
    const pendingProfiles =
      data.catalog.evaluationProfiles.draftCount +
      data.catalog.evaluationProfiles.pendingApprovalCount +
      data.catalog.evaluationProfiles.rejectedCount;
    if (pendingProfiles > 0) {
      items.push({
        text: fill(t.pendingProfiles, { count: pendingProfiles }),
        route: '/evaluation-profiles',
      });
    }
    if (data.catalog.workTypes.unassignedPositionCount > 0) {
      items.push({
        text: fill(t.unassignedWorkTypes, {
          count: data.catalog.workTypes.unassignedPositionCount,
        }),
        route: '/work-types',
      });
    }

    if (items.length === 0) return null;
    return {
      summary: items.map((item) => item.text).join(' · '),
      route: items[0].route,
    };
  });

  protected readonly cards = computed<AdminCard[]>(() => {
    const data = this.data();
    if (!data) return [];
    const t = this.text().cards;
    const { accounts, catalog, imports } = data;

    const accountParts = [
      accounts.employeesWithoutAccountCount > 0
        ? fill(t.accountsWithout, { count: accounts.employeesWithoutAccountCount })
        : null,
      accounts.lockedCount > 0 ? fill(t.accountsLocked, { count: accounts.lockedCount }) : null,
    ].filter((part): part is string => !!part);

    const kpiParts = [
      catalog.kpis.rejectedCount > 0
        ? fill(t.rejectedCount, { count: catalog.kpis.rejectedCount })
        : null,
      catalog.kpis.draftCount > 0 ? fill(t.draftCount, { count: catalog.kpis.draftCount }) : null,
      catalog.kpis.pendingApprovalCount > 0
        ? fill(t.pendingCount, { count: catalog.kpis.pendingApprovalCount })
        : null,
    ].filter((part): part is string => !!part);

    const workTypeAlert = catalog.workTypes.unassignedPositionCount > 0;

    return [
      {
        id: 'accounts',
        tone:
          accounts.lockedCount > 0
            ? 'red'
            : accounts.employeesWithoutAccountCount > 0
              ? 'amber'
              : 'blue',
        label: t.accounts,
        count: accounts.activeCount,
        pill: accountParts.join(' · '),
        route: '/user-accounts',
      },
      {
        id: 'kpis',
        tone: catalog.kpis.rejectedCount > 0 ? 'red' : kpiParts.length > 0 ? 'amber' : 'blue',
        label: t.kpis,
        count: catalog.kpis.activeCount,
        pill: kpiParts.join(' · '),
        route: '/kpi-definitions',
      },
      {
        id: 'workTypes',
        tone: workTypeAlert ? 'amber' : 'slate',
        label: t.workTypes,
        count: catalog.workTypes.activeCount,
        pill: workTypeAlert
          ? fill(t.unassignedPositions, { count: catalog.workTypes.unassignedPositionCount })
          : '',
        route: '/work-types',
      },
      {
        id: 'imports',
        tone: imports.batchesWithErrors > 0 ? 'red' : 'slate',
        label: t.imports,
        count: imports.totalBatches,
        pill:
          imports.batchesWithErrors > 0
            ? fill(t.importsWithErrors, { count: imports.batchesWithErrors })
            : '',
        route: '/import-history',
      },
    ];
  });

  protected readonly branches = computed(() =>
    (this.data()?.accounts.byBranch ?? []).filter(
      (branch): branch is AdminBranchAccountCount & { branchId: string } =>
        branch.branchId !== null,
    ),
  );

  protected readonly latestImportSummary = computed(() => {
    const latest = this.data()?.imports.latestBatch;
    if (!latest) return this.text().catalog.noImport;
    return fill(this.text().catalog.latestImportSummary, {
      file: latest.fileName,
      imported: latest.importedRows,
      total: latest.totalRows,
      errors: latest.errorRows,
    });
  });

  constructor() {
    super();
    this.reload
      .pipe(
        startWith(null),
        tap(() => {
          this.loading.set(true);
          this.failed.set(false);
        }),
        switchMap(() => this.service.get().pipe(catchError(() => of(null)))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((data) => {
        this.data.set(data);
        this.failed.set(data === null);
        this.loading.set(false);
      });
  }

  protected refresh(): void {
    this.reload.next();
  }

  protected formatAuditTime(occurredAt: string): string {
    return this.i18n.formatDate(occurredAt, `HH:mm · ${this.i18n.currentFormatConfig().date}`);
  }

  protected auditActionLabel(action: string): string {
    const actions = this.text().audit.actions as Record<string, string>;
    return actions[action] ?? action;
  }

  protected auditActionTone(action: string): StatusBadgeTone {
    switch (action) {
      case 'Create':
        return 'success';
      case 'Update':
        return 'info';
      case 'Delete':
      case 'SoftDelete':
        return 'danger';
      default:
        return 'neutral';
    }
  }

  protected toggleAuditLog(log: AdminAuditLogItem): void {
    this.selectedAuditLogId.update((current) => (current === log.id ? null : log.id));
  }

  protected closeAuditDrawer(): void {
    this.selectedAuditLogId.set(null);
  }

  protected shortBranchName(name: string | null): string {
    return (name ?? '').replace(/^Chi nhánh\s+/i, '');
  }

  protected roleBranchCount(role: AdminRoleAccountCount, branchId: string): number {
    return role.byBranch?.find((item) => item.branchId === branchId)?.accountCount ?? 0;
  }

  protected activeOfTotal(active: number, total: number): string {
    return fill(this.text().catalog.activeOfTotal, { active, total });
  }
}
