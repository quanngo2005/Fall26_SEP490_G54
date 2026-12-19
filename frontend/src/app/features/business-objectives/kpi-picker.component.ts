import { HttpErrorResponse } from '@angular/common/http';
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
import { catchError, concatMap, from, of } from 'rxjs';
import { BusinessObjectiveKpiItem, KpiOption } from '../../core/business-objective.models';
import { BusinessObjectiveService } from '../../core/business-objective.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';

@Component({
  selector: 'app-kpi-picker',
  standalone: true,
  imports: [FormsModule],
  templateUrl: './kpi-picker.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/modal.scss',
    './objective-dialog.component.scss',
  ],
})
export class KpiPickerComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(BusinessObjectiveService);
  private readonly cdr = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  @Input({ required: true }) objectiveId = '';
  @Input() linked: BusinessObjectiveKpiItem[] = [];
  @Output() dismissed = new EventEmitter<boolean>();
  protected options: KpiOption[] = [];
  protected selected = new Set<string>();
  protected keyword = '';
  protected loading = true;
  protected saving = false;
  protected error = false;
  protected trace = '';
  protected failures: { item: KpiOption; message: string }[] = [];
  protected total = 0;
  protected done = 0;
  protected changed = false;
  ngOnInit(): void {
    this.load();
  }
  protected load(): void {
    this.loading = true;
    this.error = false;
    this.api
      .availableKpis(this.objectiveId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          this.options = items;
          this.loading = false;
          this.cdr.markForCheck();
        },
        error: (error: unknown) => {
          this.loading = false;
          this.error = true;
          this.trace = error instanceof HttpErrorResponse ? (error.error?.traceId ?? '') : '';
          this.cdr.markForCheck();
        },
      });
  }
  protected isLinked(id: string): boolean {
    return this.linked.some((item) => item.kpiDefinitionId === id);
  }
  protected get allLinked(): boolean {
    return this.options.length > 0 && this.options.every((item) => this.isLinked(item.id));
  }
  protected get visible(): KpiOption[] {
    const q = this.keyword.trim().toLocaleLowerCase();
    return this.options.filter((item) =>
      `${item.code} ${item.name}`.toLocaleLowerCase().includes(q),
    );
  }
  protected toggle(id: string, checked: boolean): void {
    if (checked) this.selected.add(id);
    else this.selected.delete(id);
  }
  @HostListener('document:keydown.escape', ['$event'])
  protected closeKey(event: Event): void {
    event.preventDefault();
    this.close();
  }
  protected close(): void {
    if (!this.saving) this.dismissed.emit(this.changed);
  }
  protected submit(retry = false): void {
    if (this.saving) return;
    const items = retry
      ? this.failures.map((failure) => failure.item)
      : this.options.filter((item) => this.selected.has(item.id));
    if (!items.length) return;
    if (!retry) {
      this.total = items.length;
      this.done = 0;
    }
    this.failures = [];
    this.saving = true;
    from(items)
      .pipe(
        concatMap((item) =>
          this.api.addKpi(this.objectiveId, item.id).pipe(
            catchError((error: unknown) => {
              this.failures.push({
                item,
                message:
                  error instanceof HttpErrorResponse
                    ? (error.error?.message ?? error.message)
                    : this.localization.businessObjectives.actionError,
              });
              return of(null);
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (result) => {
          if (result) {
            this.done++;
            this.changed = true;
            this.selected.delete(result.kpiDefinitionId);
          }
        },
        complete: () => {
          this.saving = false;
          if (!this.failures.length) this.dismissed.emit(true);
          this.cdr.markForCheck();
        },
      });
  }
}
