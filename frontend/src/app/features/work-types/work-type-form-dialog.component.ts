import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  ElementRef,
  HostListener,
  OnInit,
  ViewChild,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { catchError, concatMap, from, map, of, toArray } from 'rxjs';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { JobPositionSummary } from '../../core/job-position.models';
import {
  CreateWorkTypeRequest,
  KpiOption,
  WorkTypeDetail,
  WorkTypeKpiItem,
} from '../../core/work-type.models';
import { WorkTypeService } from '../../core/work-type.service';
import { serverMessage } from '../campaigns/campaign.utils';

const MAX_CODE = 50;
const MAX_NAME = 200;
const MAX_DESCRIPTION = 2000;
const MAX_PRODUCT_CODE = 50;

export interface WorkTypeFormKpiRow {
  kpiDefinitionId: string;
  isRequired: boolean;
  multiplier: number | null;
  effectiveFrom: string;
  effectiveTo: string;
}

export interface WorkTypeCreatedResult {
  workType: WorkTypeDetail;
  assignedPositionIds: readonly string[];
}

export interface PartialSaveState {
  workType: WorkTypeDetail;
  isEdit: boolean;
  succeededIds: string[];
  failedOps: { posId: string; op: 'assign' | 'unassign' }[];
  failedNames: string[];
  traceId: string;
}

interface ConflictError {
  field: 'code' | 'productCode';
  message: string;
  existingId: string | null;
}

interface InitialSnapshot {
  code: string;
  name: string;
  description: string;
  productCode: string;
  kpis: WorkTypeFormKpiRow[];
  positionIds: string[];
}

function todayIsoDate(): string {
  return new Date(Date.now() + 7 * 60 * 60 * 1000).toISOString().slice(0, 10);
}

function extractTraceId(error: unknown): string {
  const body = error instanceof HttpErrorResponse ? error.error : null;
  const traceId = body && typeof body === 'object' ? (body as { traceId?: unknown }).traceId : null;
  return typeof traceId === 'string' && traceId.trim() ? traceId : 'N/A';
}

function formatMult(value: number | null): string {
  if (value === null || Number.isNaN(value)) return '—';
  return Number(value.toFixed(4)).toString();
}

/** SCR-CFG-02-M1/M2: 3-step create modal or single-page scrolling edit modal. */
@Component({
  selector: 'app-work-type-form-dialog',
  standalone: true,
  imports: [FormsModule],
  templateUrl: './work-type-form-dialog.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/modal.scss',
    './work-type-form-dialog.component.scss',
    './work-type-form-dialog.component.part2.scss',
  ],
})
export class WorkTypeFormDialogComponent extends LocalizedComponent implements OnInit {
  private expectedUpdatedAt?: string;
  private readonly api = inject(WorkTypeService);
  private readonly destroyRef = inject(DestroyRef);

  readonly kpiOptions = input<readonly KpiOption[]>([]);
  readonly positions = input<readonly JobPositionSummary[]>([]);
  readonly preselectedPositionId = input<string>('');
  readonly existingWorkTypes = input<readonly WorkTypeDetail[]>([]);
  /** When non-null, opens in SCR-CFG-02-M2 Edit mode. */
  readonly editingWorkType = input<WorkTypeDetail | null>(null);
  readonly initialPositionIds = input<readonly string[]>([]);
  readonly openWorksCount = input<number>(0);

  readonly created = output<WorkTypeCreatedResult>();
  readonly updated = output<WorkTypeCreatedResult>();
  readonly openExisting = output<string>();
  readonly forbidden = output<string>();
  readonly dismissed = output<void>();

  @ViewChild('codeInput') private codeInput?: ElementRef<HTMLInputElement>;
  @ViewChild('productCodeInput') private productCodeInput?: ElementRef<HTMLInputElement>;

  protected readonly isEdit = computed(() => this.editingWorkType() !== null);
  protected readonly loadingDetail = signal(false);
  protected readonly step = signal<1 | 2 | 3>(1);
  protected readonly step1Validated = signal(false);
  protected readonly step2Validated = signal(false);
  protected readonly saving = signal(false);
  protected readonly savingCurrent = signal(0);
  protected readonly savingTotal = signal(0);
  protected readonly saveError = signal<string | null>(null);
  protected readonly conflictError = signal<ConflictError | null>(null);
  protected readonly partialSave = signal<PartialSaveState | null>(null);
  protected readonly confirmingDiscard = signal(false);

  protected code = '';
  protected name = '';
  protected description = '';
  protected productCode = '';
  protected readonly kpiRows = signal<WorkTypeFormKpiRow[]>([]);
  protected readonly selectedPositionIds = signal<ReadonlySet<string>>(new Set());
  protected readonly formVersion = signal(0);

  private initial: InitialSnapshot = {
    code: '',
    name: '',
    description: '',
    productCode: '',
    kpis: [],
    positionIds: [],
  };

  protected get productChanged(): boolean {
    return this.isEdit() && this.productCode.trim() !== this.initial.productCode;
  }

  protected get multiplierLocked(): boolean {
    return !!this.productCode.trim() || !!this.initial.productCode;
  }

  protected readonly savingText = computed(() =>
    this.i18n.translate('workTypeForm.savingProgress', {
      current: this.savingCurrent(),
      total: this.savingTotal(),
    }),
  );

  protected readonly step1HasError = computed(() => {
    this.formVersion();
    const conflict = this.conflictError();
    if (conflict) return true;
    if (!this.step1Validated()) return false;
    return (
      this.codeError() !== null ||
      this.nameError() !== null ||
      this.descriptionError() !== null ||
      this.productCodeError() !== null
    );
  });

  protected readonly step2HasError = computed(() => {
    this.kpiRows();
    if (!this.step2Validated()) return false;
    return this.kpiRows().some((_, idx) => this.rowHasError(idx));
  });

  protected readonly changeDescriptions = computed(() => {
    this.formVersion();
    this.kpiRows();
    this.selectedPositionIds();
    if (!this.isEdit()) return [];
    const changes: string[] = [];
    const t = this.localization.workTypeForm;
    const none = t.summaryProductNone;

    if (this.code.trim() !== this.initial.code) {
      changes.push(
        this.i18n.translate('workTypeForm.changeCode', {
          from: this.initial.code,
          to: this.code.trim(),
        }),
      );
    }
    if (this.name.trim() !== this.initial.name) {
      changes.push(
        this.i18n.translate('workTypeForm.changeName', {
          from: this.initial.name,
          to: this.name.trim(),
        }),
      );
    }
    if (this.productCode.trim() !== this.initial.productCode) {
      changes.push(
        this.i18n.translate('workTypeForm.changeProductCode', {
          from: this.initial.productCode || none,
          to: this.productCode.trim() || none,
        }),
      );
    }
    if (this.description.trim() !== this.initial.description) {
      changes.push(t.changeDescription);
    }

    const rowKey = (k: WorkTypeFormKpiRow) => `${k.kpiDefinitionId}|${k.effectiveFrom}`;
    const oldKpis = new Map(this.initial.kpis.map((k) => [rowKey(k), k]));
    const newKpis = new Map(
      this.kpiRows()
        .filter((k) => !!k.kpiDefinitionId)
        .map((k) => [rowKey(k), k]),
    );

    for (const [key, oldRow] of oldKpis) {
      const kpiCode = this.kpiCode(oldRow.kpiDefinitionId);
      const newRow = newKpis.get(key);
      if (!newRow) {
        changes.push(this.i18n.translate('workTypeForm.changeKpiRemoved', { code: kpiCode }));
      } else {
        if (Number(newRow.multiplier) !== Number(oldRow.multiplier)) {
          changes.push(
            this.i18n.translate('workTypeForm.changeMultiplier', {
              code: kpiCode,
              from: formatMult(oldRow.multiplier),
              to: formatMult(newRow.multiplier),
            }),
          );
        }
        if (
          newRow.isRequired !== oldRow.isRequired ||
          newRow.effectiveFrom !== oldRow.effectiveFrom ||
          newRow.effectiveTo !== oldRow.effectiveTo
        ) {
          changes.push(this.i18n.translate('workTypeForm.changeKpiUpdated', { code: kpiCode }));
        }
      }
    }
    for (const [key, row] of newKpis) {
      if (!oldKpis.has(key)) {
        changes.push(
          this.i18n.translate('workTypeForm.changeKpiAdded', {
            code: this.kpiCode(row.kpiDefinitionId),
          }),
        );
      }
    }

    const oldPos = new Set(this.initial.positionIds);
    const newPos = this.selectedPositionIds();
    for (const pos of this.positions()) {
      if (newPos.has(pos.id) && !oldPos.has(pos.id)) {
        changes.push(this.i18n.translate('workTypeForm.changePosAdded', { name: pos.title }));
      } else if (!newPos.has(pos.id) && oldPos.has(pos.id)) {
        changes.push(this.i18n.translate('workTypeForm.changePosRemoved', { name: pos.title }));
      }
    }

    return changes;
  });

  ngOnInit(): void {
    const editing = this.editingWorkType();
    if (editing) {
      this.applyDetail(editing, [...this.initialPositionIds()]);
      this.loadingDetail.set(true);
      this.api
        .detail(editing.id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (fresh) => {
            this.applyDetail(fresh, [...this.initialPositionIds()]);
            this.loadingDetail.set(false);
          },
          error: () => {
            this.loadingDetail.set(false);
          },
        });
      return;
    }

    const pre = this.preselectedPositionId();
    if (pre && this.positions().some((p) => p.id === pre)) {
      this.initial.positionIds = [pre];
      this.selectedPositionIds.set(new Set([pre]));
    }
  }

  protected modalTitle(): string {
    const editing = this.editingWorkType();
    return editing
      ? this.i18n.translate('workTypeForm.titleEdit', { code: editing.code })
      : this.localization.workTypeForm.titleCreate;
  }

  protected openWorksBannerText(): string {
    return this.i18n.translate('workTypeForm.openWorksBanner', {
      count: this.openWorksCount(),
    });
  }

  protected markDirty(): void {
    this.formVersion.update((v) => v + 1);
    if (this.conflictError()) this.conflictError.set(null);
    if (this.saveError()) this.saveError.set(null);
  }

  protected isDirty(): boolean {
    this.formVersion();
    if (this.isEdit()) {
      if (this.changeDescriptions().length > 0) return true;
      return this.kpiRows().some((r) => !r.kpiDefinitionId);
    }
    if (this.code || this.name || this.description || this.productCode) return true;
    if (this.kpiRows().length > 0) return true;
    const selected = this.selectedPositionIds();
    const initialPos = this.initial.positionIds;
    if (initialPos.length > 0) {
      return selected.size !== initialPos.length || initialPos.some((id) => !selected.has(id));
    }
    return selected.size > 0;
  }

  protected goToStep(target: 1 | 2 | 3): void {
    if (this.saving() || this.partialSave() || this.isEdit()) return;
    if (this.step() === 1) this.step1Validated.set(true);
    if (this.step() === 2) this.step2Validated.set(true);
    this.step.set(target);
  }

  protected nextStep(): void {
    if (this.saving() || this.isEdit()) return;
    const current = this.step();
    if (current === 1) {
      this.step1Validated.set(true);
      if (!this.isStep1Valid()) return;
      this.step.set(2);
      return;
    }
    if (current === 2) {
      this.step2Validated.set(true);
      if (!this.isStep2Valid()) return;
      this.step.set(3);
    }
  }

  protected prevStep(): void {
    if (this.saving() || this.isEdit()) return;
    const current = this.step();
    if (current === 2) this.step.set(1);
    else if (current === 3) this.step.set(2);
  }

  protected codeError(): string | null {
    this.formVersion();
    const t = this.localization.workTypeForm;
    const trimmed = this.code.trim();
    if (!trimmed) return t.codeRequired;
    if (trimmed.length > MAX_CODE) return t.codeMaxLength;
    const conflict = this.conflictError();
    return conflict?.field === 'code' ? conflict.message : null;
  }

  protected nameError(): string | null {
    this.formVersion();
    const t = this.localization.workTypeForm;
    const trimmed = this.name.trim();
    if (!trimmed) return t.nameRequired;
    if (trimmed.length > MAX_NAME) return t.nameMaxLength;
    return null;
  }

  protected descriptionError(): string | null {
    this.formVersion();
    if (this.description.trim().length > MAX_DESCRIPTION) {
      return this.localization.workTypeForm.descriptionMaxLength;
    }
    return null;
  }

  protected productCodeError(): string | null {
    this.formVersion();
    if (this.productCode.trim().length > MAX_PRODUCT_CODE) {
      return this.localization.workTypeForm.productCodeMaxLength;
    }
    const conflict = this.conflictError();
    return conflict?.field === 'productCode' ? conflict.message : null;
  }

  protected showFieldError(error: string | null, isConflictField: boolean): boolean {
    if (!error) return false;
    return this.step1Validated() || isConflictField;
  }

  protected addKpiRow(): void {
    this.kpiRows.update((rows) => [
      ...rows,
      {
        kpiDefinitionId: '',
        isRequired: false,
        multiplier: 1,
        effectiveFrom: todayIsoDate(),
        effectiveTo: '',
      },
    ]);
    this.markDirty();
  }

  protected removeKpiRow(index: number): void {
    this.kpiRows.update((rows) => rows.filter((_, i) => i !== index));
    this.markDirty();
  }

  protected updateKpiRow(index: number, patch: Partial<WorkTypeFormKpiRow>): void {
    this.kpiRows.update((rows) => rows.map((row, i) => (i === index ? { ...row, ...patch } : row)));
    this.markDirty();
  }

  protected updateMultiplier(index: number, value: number | string | null): void {
    const parsed = value === null || value === '' ? null : Number(value);
    this.updateKpiRow(index, {
      multiplier: parsed !== null && Number.isNaN(parsed) ? null : parsed,
    });
  }

  protected availableKpisForRow(index: number): readonly KpiOption[] {
    const options = this.kpiOptions();
    const id = this.kpiRows()[index]?.kpiDefinitionId;
    if (!id || options.some((item) => item.id === id)) return options;
    const existing = this.editingWorkType()?.kpis.find((item) => item.kpiDefinitionId === id);
    return existing
      ? [...options, { id, code: existing.kpiCode, name: existing.kpiName, unit: '' }]
      : options;
  }

  protected existingRow(row: WorkTypeFormKpiRow): boolean {
    return this.initial.kpis.some(
      (old) =>
        old.kpiDefinitionId === row.kpiDefinitionId && old.effectiveFrom === row.effectiveFrom,
    );
  }

  protected expiredRow(row: WorkTypeFormKpiRow): boolean {
    return this.initial.kpis.some(
      (old) =>
        old.kpiDefinitionId === row.kpiDefinitionId &&
        old.effectiveFrom === row.effectiveFrom &&
        !!old.effectiveTo &&
        old.effectiveTo < todayIsoDate(),
    );
  }

  protected rowErrors(index: number): string[] {
    const t = this.localization.workTypeForm;
    const rows = this.kpiRows();
    const row = rows[index];
    if (!row) return [];
    const errors: string[] = [];
    if (!row.kpiDefinitionId) {
      errors.push(t.kpiRequired);
    } else if (
      rows.some(
        (other, i) =>
          i !== index &&
          other.kpiDefinitionId === row.kpiDefinitionId &&
          !!other.effectiveFrom &&
          !!row.effectiveFrom &&
          row.effectiveFrom <= (other.effectiveTo || '9999-12-31') &&
          other.effectiveFrom <= (row.effectiveTo || '9999-12-31'),
      )
    ) {
      errors.push(t.kpiDuplicate);
    }
    if (row.multiplier === null || !(row.multiplier > 0 && row.multiplier <= 10)) {
      errors.push(t.multiplierRange);
    }
    if (!row.effectiveFrom) {
      errors.push(t.effectiveFromRequired);
    } else if (row.effectiveTo && row.effectiveTo < row.effectiveFrom) {
      errors.push(t.effectiveToRange);
    }
    return errors;
  }

  protected rowHasError(index: number): boolean {
    return this.rowErrors(index).length > 0;
  }

  protected togglePosition(positionId: string): void {
    this.selectedPositionIds.update((current) => {
      const next = new Set(current);
      if (next.has(positionId)) next.delete(positionId);
      else next.add(positionId);
      return next;
    });
    this.markDirty();
  }

  protected isPositionSelected(positionId: string): boolean {
    return this.selectedPositionIds().has(positionId);
  }

  protected selectedPositionsList(): JobPositionSummary[] {
    const selected = this.selectedPositionIds();
    return this.positions().filter((p) => selected.has(p.id));
  }

  protected kpiLabel(kpiId: string): string {
    const kpi = this.kpiOptions().find((k) => k.id === kpiId);
    return kpi ? `${kpi.code} · ${kpi.name}` : kpiId;
  }

  protected openDuplicateRecord(): void {
    const existingId = this.conflictError()?.existingId;
    if (existingId) this.openExisting.emit(existingId);
  }

  protected save(): void {
    if (this.saving() || this.partialSave()) return;
    if (this.isEdit() && !this.isDirty()) return;
    this.step1Validated.set(true);
    this.step2Validated.set(true);
    if (!this.isStep1Valid()) {
      this.step.set(1);
      return;
    }
    if (!this.isStep2Valid()) {
      this.step.set(2);
      return;
    }

    const payload: CreateWorkTypeRequest = {
      code: this.code.trim(),
      name: this.name.trim(),
      description: this.description.trim() || null,
      productCode: this.productCode.trim() || null,
      kpis: this.kpiRows().map((row): WorkTypeKpiItem => ({
        kpiDefinitionId: row.kpiDefinitionId,
        isRequired: row.isRequired,
        multiplier: row.multiplier ?? 1,
        effectiveFrom: row.effectiveFrom,
        effectiveTo: row.effectiveTo || null,
      })),
    };

    const editing = this.editingWorkType();
    if (editing) {
      this.saveEdit(editing.id, payload);
      return;
    }

    const posOps = this.selectedPositionsList().map((p) => ({
      posId: p.id,
      op: 'assign' as const,
    }));
    this.saving.set(true);
    this.savingCurrent.set(1);
    this.savingTotal.set(1 + posOps.length);
    this.saveError.set(null);
    this.conflictError.set(null);

    this.api
      .createWorkType(payload)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (savedWorkType) => {
          if (posOps.length === 0) {
            this.saving.set(false);
            this.created.emit({ workType: savedWorkType, assignedPositionIds: [] });
            return;
          }
          this.syncPositionsSequentially(savedWorkType, false, posOps, []);
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.handleSaveError(error);
        },
      });
  }

  protected retryFailedAssignments(): void {
    const partial = this.partialSave();
    if (!partial || this.saving()) return;
    this.saving.set(true);
    this.savingCurrent.set(1);
    this.savingTotal.set(partial.failedOps.length);
    this.syncPositionsSequentially(
      partial.workType,
      partial.isEdit,
      partial.failedOps,
      partial.succeededIds,
      0,
    );
  }

  protected deferPartialSave(): void {
    const partial = this.partialSave();
    if (!partial) return;
    const result: WorkTypeCreatedResult = {
      workType: partial.workType,
      assignedPositionIds: partial.succeededIds,
    };
    if (partial.isEdit) this.updated.emit(result);
    else this.created.emit(result);
  }

  protected requestClose(): void {
    if (this.saving()) return;
    if (this.partialSave()) {
      this.deferPartialSave();
      return;
    }
    if (this.confirmingDiscard()) {
      this.confirmingDiscard.set(false);
      return;
    }
    if (this.isDirty()) {
      this.confirmingDiscard.set(true);
      return;
    }
    this.dismissed.emit();
  }

  protected confirmDiscard(): void {
    this.confirmingDiscard.set(false);
    this.dismissed.emit();
  }

  protected keepEditing(): void {
    this.confirmingDiscard.set(false);
  }

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    this.requestClose();
  }

  @HostListener('document:keydown.control.s', ['$event'])
  protected onSaveShortcut(event: Event): void {
    event.preventDefault();
    this.save();
  }

  private saveEdit(id: string, payload: CreateWorkTypeRequest): void {
    const oldSet = new Set(this.initial.positionIds);
    const newSet = this.selectedPositionIds();
    const posOps: { posId: string; op: 'assign' | 'unassign' }[] = [];
    for (const pos of this.positions()) {
      if (newSet.has(pos.id) && !oldSet.has(pos.id)) {
        posOps.push({ posId: pos.id, op: 'assign' });
      } else if (!newSet.has(pos.id) && oldSet.has(pos.id)) {
        posOps.push({ posId: pos.id, op: 'unassign' });
      }
    }

    this.saving.set(true);
    this.savingCurrent.set(1);
    this.savingTotal.set(1 + posOps.length);
    this.saveError.set(null);
    this.conflictError.set(null);

    this.api
      .updateWorkType(id, { ...payload, expectedUpdatedAt: this.expectedUpdatedAt })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (savedWorkType) => {
          if (posOps.length === 0) {
            this.saving.set(false);
            this.updated.emit({
              workType: savedWorkType,
              assignedPositionIds: [...newSet],
            });
            return;
          }
          this.syncPositionsSequentially(savedWorkType, true, posOps, [...newSet]);
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.handleSaveError(error);
        },
      });
  }

  private applyDetail(detail: WorkTypeDetail, positionIds: string[]): void {
    this.expectedUpdatedAt = detail.updatedAt;
    const kpiRows: WorkTypeFormKpiRow[] = detail.kpis.map((k) => ({
      kpiDefinitionId: k.kpiDefinitionId,
      isRequired: k.isRequired,
      multiplier: Number(k.multiplier),
      effectiveFrom: k.effectiveFrom,
      effectiveTo: k.effectiveTo ?? '',
    }));

    this.code = detail.code;
    this.name = detail.name;
    this.description = detail.description ?? '';
    this.productCode = detail.productCode ?? '';
    this.kpiRows.set(kpiRows.map((r) => ({ ...r })));
    this.selectedPositionIds.set(new Set(positionIds));
    this.initial = {
      code: detail.code,
      name: detail.name,
      description: (detail.description ?? '').trim(),
      productCode: (detail.productCode ?? '').trim(),
      kpis: kpiRows.map((r) => ({ ...r })),
      positionIds: [...positionIds],
    };
    this.formVersion.update((v) => v + 1);
  }

  private syncPositionsSequentially(
    workType: WorkTypeDetail,
    isEdit: boolean,
    posOps: readonly { posId: string; op: 'assign' | 'unassign' }[],
    priorSucceededIds: readonly string[],
    stepOffset = 1,
  ): void {
    from(posOps)
      .pipe(
        concatMap((item, index) => {
          this.savingCurrent.set(stepOffset + index + 1);
          const req$ =
            item.op === 'assign'
              ? this.api.assignPosition(item.posId, workType.id)
              : this.api.unassignPosition(item.posId, workType.id);
          return req$.pipe(
            map(() => ({ ...item, ok: true as const, traceId: '' })),
            catchError((err: unknown) =>
              of({ ...item, ok: false as const, traceId: extractTraceId(err) }),
            ),
          );
        }),
        toArray(),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((results) => {
        this.saving.set(false);
        const failed = results.filter((r) => !r.ok);
        if (failed.length === 0) {
          const result: WorkTypeCreatedResult = {
            workType,
            assignedPositionIds: isEdit
              ? [...this.selectedPositionIds()]
              : [...priorSucceededIds, ...results.map((r) => r.posId)],
          };
          if (isEdit) this.updated.emit(result);
          else this.created.emit(result);
          return;
        }

        const failedOps = failed.map(({ posId, op }) => ({ posId, op }));
        const failedNames = failedOps.map(
          (f) => this.positions().find((p) => p.id === f.posId)?.title ?? f.posId,
        );
        this.partialSave.set({
          workType,
          isEdit,
          succeededIds: isEdit
            ? [...this.selectedPositionIds()]
            : [...priorSucceededIds, ...results.filter((r) => r.ok).map((r) => r.posId)],
          failedOps,
          failedNames,
          traceId: failed[0].traceId,
        });
      });
  }

  private handleSaveError(error: unknown): void {
    const status = error instanceof HttpErrorResponse ? error.status : 0;
    if (status === 403) {
      this.forbidden.emit(serverMessage(error) ?? this.localization.workTypes.forbiddenError);
      return;
    }

    if (status === 409) {
      if (error instanceof HttpErrorResponse && error.error?.errorCode === 'WORK_TYPE_STALE') {
        this.saveError.set(this.localization.workTypeForm.staleError);
        return;
      }
      const msg = serverMessage(error) ?? this.localization.workTypeForm.saveError;
      const lower = msg.toLowerCase();
      const prodTrimmed = this.productCode.trim();
      const isProductConflict =
        !!prodTrimmed && (lower.includes('sản phẩm') || lower.includes('product'));
      const field: 'code' | 'productCode' = isProductConflict ? 'productCode' : 'code';

      const editingId = this.editingWorkType()?.id ?? null;
      const existing = this.existingWorkTypes().find(
        (item) =>
          item.id !== editingId &&
          (field === 'productCode'
            ? item.productCode?.trim().toLowerCase() === prodTrimmed.toLowerCase()
            : item.code.trim().toLowerCase() === this.code.trim().toLowerCase()),
      );

      this.conflictError.set({
        field,
        message: msg,
        existingId: existing?.id ?? null,
      });
      if (!this.isEdit()) this.step.set(1);
      queueMicrotask(() => {
        if (field === 'productCode') this.productCodeInput?.nativeElement.focus();
        else this.codeInput?.nativeElement.focus();
      });
      return;
    }

    this.saveError.set(serverMessage(error) ?? this.localization.workTypeForm.saveError);
  }

  private kpiCode(kpiId: string): string {
    return (
      this.kpiOptions().find((k) => k.id === kpiId)?.code ??
      this.editingWorkType()?.kpis.find((k) => k.kpiDefinitionId === kpiId)?.kpiCode ??
      kpiId
    );
  }

  private isStep1Valid(): boolean {
    const conflict = this.conflictError();
    if (conflict) return false;
    return (
      this.codeError() === null &&
      this.nameError() === null &&
      this.descriptionError() === null &&
      this.productCodeError() === null
    );
  }

  private isStep2Valid(): boolean {
    return !this.kpiRows().some((_, idx) => this.rowHasError(idx));
  }
}
