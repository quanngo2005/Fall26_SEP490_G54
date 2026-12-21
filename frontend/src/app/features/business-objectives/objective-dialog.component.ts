import { HttpErrorResponse } from '@angular/common/http';
import { A11yModule } from '@angular/cdk/a11y';
import {
  Component,
  ChangeDetectorRef,
  DestroyRef,
  EventEmitter,
  HostListener,
  Input,
  OnInit,
  Output,
  inject,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import {
  BusinessObjective,
  BusinessObjectiveSaveRequest,
} from '../../core/business-objective.models';
import { BusinessObjectiveService } from '../../core/business-objective.service';
import { DepartmentSummary } from '../../core/department.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';

@Component({
  selector: 'app-objective-dialog',
  standalone: true,
  imports: [A11yModule, FormsModule],
  templateUrl: './objective-dialog.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/modal.scss',
    './objective-form.scss',
  ],
})
export class ObjectiveDialogComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(BusinessObjectiveService);
  private readonly cdr = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  @Input() objective: BusinessObjective | null = null;
  @Input() branches: DepartmentSummary[] = [];
  @Output() dismissed = new EventEmitter<void>();
  @Output() saved = new EventEmitter<BusinessObjective>();
  @Output() stateChanged = new EventEmitter<void>();
  protected form: BusinessObjectiveSaveRequest = {
    code: '',
    name: '',
    description: '',
    startDate: '',
    endDate: '',
    parentObjectiveId: null,
    branchId: null,
  };
  protected parents: BusinessObjective[] = [];
  protected initial = '';
  protected loading = true;
  protected saving = false;
  protected attempted = false;
  protected discard = false;
  protected codeError = false;
  protected parentError = false;
  protected banner = '';
  protected trace = '';

  ngOnInit(): void {
    if (this.objective) {
      const { code, name, description, startDate, endDate, parentObjectiveId, branchId } =
        this.objective;
      this.form = {
        code,
        name,
        description,
        startDate,
        endDate,
        parentObjectiveId,
        branchId: branchId ?? null,
      };
    }
    this.initial = JSON.stringify(this.form);
    this.api
      .list()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          this.parents = items;
          this.loading = false;
          this.cdr.markForCheck();
        },
        error: (error: unknown) => {
          this.loading = false;
          this.banner = this.localization.businessObjectives.loadError;
          this.trace = error instanceof HttpErrorResponse ? (error.error?.traceId ?? '') : '';
          this.cdr.markForCheck();
        },
      });
  }
  protected get parentOptions(): BusinessObjective[] {
    const excluded = new Set<string>();
    if (this.objective) excluded.add(this.objective.id);
    let size = -1;
    while (size !== excluded.size) {
      size = excluded.size;
      for (const item of this.parents)
        if (item.parentObjectiveId && excluded.has(item.parentObjectiveId)) excluded.add(item.id);
    }
    const selectedBranchId = this.form.branchId ?? null;
    return this.parents.filter(
      (item) =>
        !excluded.has(item.id) &&
        (this.branches.length === 0 || (item.branchId ?? null) === selectedBranchId),
    );
  }
  protected onBranchChange(branchId: string | null): void {
    this.form.branchId = branchId;
    this.parentError = false;
    if (
      this.form.parentObjectiveId &&
      !this.parentOptions.some((item) => item.id === this.form.parentObjectiveId)
    ) {
      this.form.parentObjectiveId = null;
    }
  }
  protected get dirty(): boolean {
    return JSON.stringify(this.form) !== this.initial;
  }
  protected get invalidDates(): boolean {
    return !!this.form.startDate && !!this.form.endDate && this.form.endDate < this.form.startDate;
  }
  protected onParentChange(): void {
    this.parentError = false;
    const parent = this.parents.find((item) => item.id === this.form.parentObjectiveId);
    if (parent?.branchId) {
      this.form.branchId = parent.branchId;
    }
  }
  @HostListener('document:keydown', ['$event'])
  protected keydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      if (this.discard) this.discard = false;
      else this.close();
    }
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 's') {
      event.preventDefault();
      this.save();
    }
  }
  protected close(): void {
    if (this.saving) return;
    if (this.dirty) this.discard = true;
    else this.dismissed.emit();
  }
  protected save(): void {
    if (this.discard || this.saving || this.loading || (this.objective && !this.dirty)) return;
    this.attempted = true;
    this.codeError = false;
    this.parentError = false;
    this.banner = '';
    this.trace = '';
    if (
      (this.objective && !this.form.code.trim()) ||
      !this.form.name.trim() ||
      !this.form.startDate ||
      !this.form.endDate ||
      this.invalidDates
    )
      return;
    this.saving = true;
    const request = this.objective
      ? this.api.update(this.objective.id, this.form)
      : this.api.create(this.form);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (objective) => {
        this.saving = false;
        this.saved.emit(objective);
      },
      error: (error: unknown) => {
        this.saving = false;
        if (error instanceof HttpErrorResponse && error.status === 409) {
          if (!this.objective) {
            this.codeError = true;
            this.cdr.markForCheck();
            return;
          }
          this.saving = true;
          this.api
            .detail(this.objective.id)
            .pipe(takeUntilDestroyed(this.destroyRef))
            .subscribe({
              next: (detail) => {
                this.saving = false;
                if (detail.objective.status === 'CLOSED' || detail.objective.status === 'CANCELLED')
                  this.stateChanged.emit();
                else this.codeError = true;
                this.cdr.markForCheck();
              },
              error: (detailError: unknown) => {
                this.saving = false;
                this.showError(detailError);
              },
            });
        } else if (
          error instanceof HttpErrorResponse &&
          (error.status === 400 || error.status === 404) &&
          this.form.parentObjectiveId
        ) {
          this.parentError = true;
          this.cdr.markForCheck();
        } else this.showError(error);
      },
    });
  }
  private showError(error: unknown): void {
    this.banner = this.localization.businessObjectives.saveError;
    this.trace = error instanceof HttpErrorResponse ? (error.error?.traceId ?? '') : '';
    this.cdr.markForCheck();
  }
}
