import { Component, DestroyRef, HostListener, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, forkJoin, map, of, switchMap } from 'rxjs';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkTypeDetail, WorkTypeStatus } from '../../core/work-type.models';
import { WorkTypeService } from '../../core/work-type.service';
import { COMPLETED_WORK_STATUSES, OPEN_WORK_STATUSES, WorkStatus } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { StatusBadgeComponent, StatusBadgeTone } from '../../shared/ui';
import { WorkTypeMultiplierPanelComponent } from './work-type-multiplier-panel.component';

interface WorkUsage {
  open: number;
  completed: number;
}

/** SCR-CFG-02-D1: detail drawer of the work type selected in the SCR-CFG-02 list. */
@Component({
  selector: 'app-work-type-detail-drawer',
  standalone: true,
  imports: [StatusBadgeComponent, WorkTypeMultiplierPanelComponent],
  templateUrl: './work-type-detail-drawer.component.html',
  styleUrl: './work-type-detail-drawer.component.scss',
})
export class WorkTypeDetailDrawerComponent extends LocalizedComponent {
  private readonly workTypes = inject(WorkTypeService);
  private readonly works = inject(WorkService);

  readonly workType = input.required<WorkTypeDetail>();
  readonly assignedPositions = input<readonly string[]>([]);
  readonly canManage = input<boolean>(false);
  readonly canApprove = input<boolean>(false);
  readonly closeDrawer = output<void>();
  /** Emitted when the user clicks Edit in the drawer. */
  readonly editRequested = output<{ workType: WorkTypeDetail; openWorksCount: number }>();
  /** Emitted after a successful status change so the list can reload. */
  readonly changed = output<WorkTypeStatus>();
  readonly multiplierChanged = output<void>();

  /** null while loading or when the work list could not be read; never a made-up number. */
  protected readonly usage = signal<WorkUsage | null>(null);
  protected readonly confirmingStatus = signal(false);
  protected readonly saving = signal(false);
  protected readonly actionFailed = signal(false);
  protected readonly multiplierOpen = signal(false);

  constructor() {
    super();
    toObservable(this.workType)
      .pipe(
        switchMap((workType) => {
          this.usage.set(null);
          this.confirmingStatus.set(false);
          this.actionFailed.set(false);
          return forkJoin([
            this.count(workType.id, OPEN_WORK_STATUSES),
            this.count(workType.id, COMPLETED_WORK_STATUSES),
          ]).pipe(
            map(([open, completed]): WorkUsage => ({ open, completed })),
            catchError(() => of(null)),
          );
        }),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe((usage) => this.usage.set(usage));
  }

  protected statusTone(status: WorkTypeStatus): StatusBadgeTone {
    if (status === 'ACTIVE') return 'success';
    return status === 'INACTIVE' ? 'warning' : 'neutral';
  }

  protected statusLabel(status: WorkTypeStatus): string {
    const t = this.localization.workTypes;
    return status === 'ACTIVE'
      ? t.statusActive
      : status === 'INACTIVE'
        ? t.statusInactive
        : t.statusArchived;
  }

  protected formatMultiplier(value: number): string {
    return Number(value.toFixed(4)).toString();
  }

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    if (this.saving()) return;
    if (this.confirmingStatus()) this.confirmingStatus.set(false);
    else this.closeDrawer.emit();
  }

  protected createdAtText(): string {
    return this.i18n.translate('workTypes.createdAtLabel', {
      date: this.i18n.formatDate(this.workType().createdAt, 'DD/MM/YYYY HH:mm'),
    });
  }

  protected confirmDialogTitle(): string {
    const wt = this.workType();
    return wt.status === 'ACTIVE'
      ? this.i18n.translate('workTypes.deactivateTitle', { code: wt.code })
      : this.i18n.translate('workTypes.activateTitle', { code: wt.code });
  }

  protected confirmDialogBody(): string {
    const wt = this.workType();
    if (wt.status === 'ACTIVE') {
      if (!this.usage()) return this.localization.workTypes.usageUnknown;
      return this.i18n.translate('workTypes.deactivateBody', {
        open: this.usage()!.open,
      });
    }
    return this.localization.workTypes.activateBody;
  }

  protected requestEdit(): void {
    if (!this.canManage() || !this.usage()) return;
    this.editRequested.emit({
      workType: this.workType(),
      openWorksCount: this.usage()?.open ?? 0,
    });
  }

  protected confirmStatusChange(): void {
    const next: WorkTypeStatus = this.workType().status === 'ACTIVE' ? 'INACTIVE' : 'ACTIVE';
    this.saving.set(true);
    this.actionFailed.set(false);
    this.workTypes.changeStatus(this.workType().id, next).subscribe({
      next: () => {
        this.saving.set(false);
        this.confirmingStatus.set(false);
        this.changed.emit(next);
      },
      error: () => {
        this.saving.set(false);
        this.actionFailed.set(true);
      },
    });
  }

  private count(workTypeId: string, status: readonly WorkStatus[]) {
    return this.works
      .list({ workTypeId, status, page: 1, pageSize: 1 })
      .pipe(map((result) => result.totalCount));
  }
}
