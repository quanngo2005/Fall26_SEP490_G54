import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  effect,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { MultiplierRequest, WorkTypeDetail } from '../../core/work-type.models';
import { WorkTypeService } from '../../core/work-type.service';
import { StatusBadgeComponent, StatusBadgeTone } from '../../shared/ui';

@Component({
  selector: 'app-work-type-multiplier-panel',
  standalone: true,
  imports: [FormsModule, StatusBadgeComponent],
  templateUrl: './work-type-multiplier-panel.component.html',
  styleUrls: ['../../shared/ui/ui-controls.scss', './work-type-multiplier-panel.component.scss'],
})
export class WorkTypeMultiplierPanelComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(WorkTypeService);
  private readonly destroyRef = inject(DestroyRef);
  readonly workType = input<WorkTypeDetail | null>(null);
  readonly canManage = input(false);
  readonly queue = input(false);
  readonly changed = output<void>();
  readonly closed = output<void>();
  protected readonly requests = signal<MultiplierRequest[]>([]);
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected selected = '';
  protected multiplier: number | null = null;
  protected rejectId = '';
  protected approveId = '';
  protected reason = '';

  constructor() {
    super();
    effect(() => {
      this.workType();
      this.syncDefaultSelection();
    });
  }

  ngOnInit(): void {
    this.syncDefaultSelection();
    this.load();
  }

  protected get eligibleMappings() {
    const today = new Date(Date.now() + 7 * 60 * 60 * 1000).toISOString().slice(0, 10);
    return (this.workType()?.kpis ?? []).filter(
      (item) => !item.effectiveTo || item.effectiveTo >= today,
    );
  }

  protected key(kpiId: string, from: string): string {
    return `${kpiId}|${from}`;
  }

  protected load(): void {
    if (!this.queue()) return;
    this.loading.set(true);
    this.api
      .multiplierQueue()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (requests) => {
          this.requests.set(requests);
          this.loading.set(false);
        },
        error: () => {
          this.error.set(this.localization.workTypeMultiplier.loadError);
          this.loading.set(false);
        },
      });
  }

  protected propose(): void {
    const wt = this.workType();
    const [kpiId, from] = this.selected.split('|');
    if (!wt || !kpiId || !from || this.busy()) return;
    if (
      this.multiplier === null ||
      !Number.isFinite(this.multiplier) ||
      this.multiplier < 0.0001 ||
      this.multiplier > 10 ||
      Math.abs(this.multiplier * 10000 - Math.round(this.multiplier * 10000)) > 0.000001
    ) {
      this.error.set(this.localization.workTypeMultiplier.invalidMultiplier);
      return;
    }
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    this.api
      .proposeMultiplier(wt.id, kpiId, from, this.multiplier)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.multiplier = null;
          this.syncDefaultSelection();
          this.success.set(this.localization.workTypeMultiplier.proposeSuccess);
          this.load();
          this.changed.emit();
        },
        error: (error: unknown) => this.fail(error),
      });
  }

  private syncDefaultSelection(): void {
    const mappings = this.eligibleMappings;
    if (mappings.length === 1) {
      this.selected = this.key(mappings[0].kpiDefinitionId, mappings[0].effectiveFrom);
      return;
    }
    const valid = mappings.some(
      (m) => this.key(m.kpiDefinitionId, m.effectiveFrom) === this.selected,
    );
    if (!valid) this.selected = '';
  }

  protected decide(request: MultiplierRequest, reject: boolean): void {
    if (this.busy() || (reject && !this.reason.trim())) return;
    this.busy.set(true);
    this.error.set('');
    this.api
      .decideMultiplier(request.workTypeId, request.id, reject ? this.reason.trim() : undefined)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.rejectId = '';
          this.approveId = '';
          this.reason = '';
          this.load();
          this.changed.emit();
        },
        error: (error: unknown) => {
          this.fail(error);
          if (error instanceof HttpErrorResponse && error.status === 409) {
            this.load();
            this.changed.emit();
          }
        },
      });
  }

  protected statusLabel(status: MultiplierRequest['status']): string {
    return this.localization.workTypeMultiplier[status];
  }

  protected statusTone(status: MultiplierRequest['status']): StatusBadgeTone {
    switch (status) {
      case 'APPROVED':
        return 'success';
      case 'PENDING_APPROVAL':
        return 'warning';
      case 'REJECTED':
        return 'danger';
      default:
        return 'neutral';
    }
  }

  private fail(error: unknown): void {
    this.busy.set(false);
    this.error.set(
      error instanceof HttpErrorResponse && error.status === 409
        ? this.localization.workTypeMultiplier.conflict
        : this.localization.workTypeMultiplier.actionError,
    );
  }
}
