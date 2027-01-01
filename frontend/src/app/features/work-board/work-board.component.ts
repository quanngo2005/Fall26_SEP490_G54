import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, EMPTY } from 'rxjs';
import { DepartmentMember } from '../../core/department.models';
import { DepartmentService } from '../../core/department.service';
import { EmployeeDetail } from '../../core/employee.models';
import { EmployeeService } from '../../core/employee.service';
import { HandoverDetail } from '../../core/handover.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkListItem } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { NavigationService } from '../../shared/layout/navigation.service';
import { HandoverDialogComponent } from './handover-dialog.component';
import { HandoverListComponent } from './handover-list.component';
import { WorkDetailDrawerComponent } from './work-detail-drawer.component';
import { WorkWorkloadMonitorComponent } from './work-workload-monitor.component';

interface Toast {
  kind: 'success' | 'error';
  text: string;
}

const TOAST_MS = 5000;

/** The pages next to the work list (`/my-work`): handovers, and for a manager the workload of the department. */
@Component({
  selector: 'app-work-board',
  imports: [
    HandoverDialogComponent,
    HandoverListComponent,
    HeaderComponent,
    RouterLink,
    SidebarComponent,
    WorkDetailDrawerComponent,
    WorkWorkloadMonitorComponent,
  ],
  templateUrl: './work-board.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/drawer.scss',
    './work-board.component.scss',
  ],
})
export class WorkBoardComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);
  private readonly employees = inject(EmployeeService);
  private readonly departments = inject(DepartmentService);
  private readonly destroyRef = inject(DestroyRef);
  private toastTimer: ReturnType<typeof setTimeout> | undefined;

  protected readonly isManager = inject(NavigationService).isManager;
  private readonly requested = signal<unknown>(inject(ActivatedRoute).snapshot.data['view']);
  protected readonly view = computed(() =>
    this.requested() === 'monitor' && this.isManager() ? 'monitor' : 'handovers',
  );
  protected readonly text = computed(() =>
    this.view() === 'monitor'
      ? this.localization.work.monitor
      : this.localization.work.handoverList,
  );
  protected readonly now = new Date();
  protected readonly me = signal<EmployeeDetail | null>(null);
  protected readonly profileState = signal<'loading' | 'ready' | 'error'>('loading');
  protected readonly members = signal<DepartmentMember[]>([]);
  protected readonly selectedId = signal<string | null>(null);
  /** The works the employee can hand over, once asked for. */
  protected readonly handoverWorks = signal<WorkListItem[] | null>(null);
  protected readonly toast = signal<Toast | null>(null);

  constructor() {
    super();
    this.destroyRef.onDestroy(() => clearTimeout(this.toastTimer));
    this.loadProfile();
  }

  protected loadProfile(): void {
    this.profileState.set('loading');
    this.employees
      .me()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (me) => {
          this.me.set(me);
          this.profileState.set('ready');
          if (this.isManager()) this.loadMembers(me.departmentId);
        },
        error: () => this.profileState.set('error'),
      });
  }

  protected setView(view: 'monitor' | 'handovers'): void {
    this.requested.set(view);
  }

  protected openHandover(): void {
    this.works
      .list({
        assigneeEmployeeId: this.me()?.id,
        status: ['NEW', 'IN_PROGRESS'],
        pageSize: 100,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (page) => this.handoverWorks.set(page.items),
        error: () => this.showToast('error', this.localization.work.state.error),
      });
  }

  protected handedOver(handover: HandoverDetail): void {
    this.handoverWorks.set(null);
    this.showToast(
      'success',
      this.i18n.translate('work.handover.success', {
        code: handover.workCode,
        name: handover.toEmployeeName,
      }),
    );
  }

  protected showToast(kind: Toast['kind'], text: string): void {
    clearTimeout(this.toastTimer);
    this.toast.set({ kind, text });
    this.toastTimer = setTimeout(() => this.toast.set(null), TOAST_MS);
  }

  /** Only the recipient choice of a reassignment needs them. */
  private loadMembers(departmentId: string): void {
    this.departments
      .members(departmentId, { pageSize: 100 })
      .pipe(
        catchError(() => EMPTY),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((page) => this.members.set(page.items));
  }
}
