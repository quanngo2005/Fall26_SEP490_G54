import {
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { AppealRiskEvent, AppealType, EligibleAppealWork } from '../../core/appeal.models';
import { AppealService } from '../../core/appeal.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { AppNumberPipe } from '../../shared/pipes';
import { appealErrorKey } from './appeal-display';

@Component({
  selector: 'app-appeal-create-modal',
  standalone: true,
  imports: [FormsModule, AppNumberPipe],
  templateUrl: './appeal-create-modal.component.html',
  styleUrls: ['./appeal-create-modal.component.scss'],
})
export class AppealCreateModalComponent extends LocalizedComponent {
  private readonly api = inject(AppealService);
  private readonly destroyRef = inject(DestroyRef);

  readonly evaluationId = input.required<string>();
  readonly initialType = input<AppealType>('WORK');
  readonly initialWorkId = input<string | null>(null);
  readonly initialRiskEventId = input<string | null>(null);

  readonly closed = output<void>();
  readonly submitted = output<void>();

  protected readonly appealType = signal<AppealType>('WORK');
  protected readonly search = signal('');
  protected readonly works = signal<EligibleAppealWork[]>([]);
  protected readonly risks = signal<AppealRiskEvent[]>([]);
  protected readonly loadingWorks = signal(false);
  protected readonly loadingRisks = signal(false);
  protected readonly selectedWorkId = signal<string | null>(null);
  protected readonly selectedRiskEventId = signal<string | null>(null);
  protected readonly reason = signal('');
  protected readonly files = signal<File[]>([]);
  protected readonly submitting = signal(false);
  protected readonly errorKey = signal<string | null>(null);

  protected readonly selectedWork = computed(
    () => this.works().find((w) => w.workId === this.selectedWorkId()) ?? null,
  );
  protected readonly selectedRisk = computed(
    () => this.risks().find((r) => r.riskEventId === this.selectedRiskEventId()) ?? null,
  );

  protected readonly filteredWorks = computed(() => {
    const q = this.search().trim().toLowerCase();
    if (!q) return this.works();
    return this.works().filter((w) =>
      `${w.workCode} ${w.workTitle} ${w.customerCif ?? ''}`.toLowerCase().includes(q),
    );
  });

  protected readonly filteredRisks = computed(() => {
    const q = this.search().trim().toLowerCase();
    if (!q) return this.risks();
    return this.risks().filter((r) =>
      `${r.code} ${r.eventType} ${r.workCode ?? ''} ${r.description}`.toLowerCase().includes(q),
    );
  });

  protected readonly canSubmit = computed(() => {
    if (this.submitting() || !this.reason().trim()) return false;
    if (this.appealType() === 'WORK') {
      const w = this.selectedWork();
      return !!w && w.hasDiscrepancy && !w.hasOpenAppeal;
    }
    const r = this.selectedRisk();
    return !!r && !r.hasOpenAppeal;
  });

  constructor() {
    super();
    effect(() => {
      this.appealType.set(this.initialType());
      this.selectedWorkId.set(this.initialWorkId());
      this.selectedRiskEventId.set(this.initialRiskEventId());
      const evalId = this.evaluationId();
      if (evalId) {
        this.loadData(evalId);
      }
    });
  }

  private loadData(evalId: string): void {
    this.loadingWorks.set(true);
    this.api
      .getEligibleWorks(evalId)
      .pipe(
        finalize(() => this.loadingWorks.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (list) => this.works.set(list),
        error: () => this.works.set([]),
      });

    this.loadingRisks.set(true);
    this.api
      .getEligibleRiskEvents(evalId)
      .pipe(
        finalize(() => this.loadingRisks.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (list) => this.risks.set(list),
        error: () => this.risks.set([]),
      });
  }

  protected setType(type: AppealType): void {
    this.appealType.set(type);
    this.search.set('');
    this.errorKey.set(null);
  }

  protected onFilesSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.files.set(input.files ? Array.from(input.files) : []);
  }

  protected removeFile(index: number): void {
    this.files.update((list) => list.filter((_, i) => i !== index));
  }

  protected submit(): void {
    if (!this.canSubmit()) return;
    const form = new FormData();
    form.append('performanceEvaluationId', this.evaluationId());
    form.append('appealType', this.appealType());
    if (this.appealType() === 'WORK' && this.selectedWorkId()) {
      form.append('workId', this.selectedWorkId()!);
    }
    if (this.appealType() === 'RISK_EVENT' && this.selectedRiskEventId()) {
      form.append('riskEventId', this.selectedRiskEventId()!);
    }
    form.append('reason', this.reason().trim());
    for (const file of this.files()) {
      form.append('files', file, file.name);
    }

    this.submitting.set(true);
    this.errorKey.set(null);
    this.api
      .createForEvaluation(this.evaluationId(), form)
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => this.submitted.emit(),
        error: (err: unknown) => this.errorKey.set(appealErrorKey(err)),
      });
  }

  protected errorText(): string {
    const k = this.errorKey();
    return k ? this.i18n.translate(k) : '';
  }
}
