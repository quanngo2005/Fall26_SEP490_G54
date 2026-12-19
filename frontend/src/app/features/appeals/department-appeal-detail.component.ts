import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, HostListener, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { catchError, EMPTY, finalize, Subject, switchMap, tap } from 'rxjs';
import { AppealDetail, AppealEvidence } from '../../core/appeal.models';
import { AppealService } from '../../core/appeal.service';
import { RouteStateService } from '../../core/route-state.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { AppDatePipe, AppNumberPipe } from '../../shared/pipes';
import { displayBytes } from '../../shared/ui/display';
import { appealCode, appealErrorKey, appealSubject, openBlob } from './appeal-display';

export type AppealActionKind =
  'DM_RETURN' | 'DM_FORWARD' | 'QA_ACCEPT' | 'QA_REJECT' | 'BM_SUBMIT_HO' | 'BM_REJECT';

@Component({
  selector: 'app-department-appeal-detail',
  imports: [FormsModule, SidebarComponent, HeaderComponent, AppDatePipe, AppNumberPipe],
  templateUrl: './department-appeal-detail.component.html',
  styleUrls: [
    './appeals-shared.scss',
    './department-appeal-detail.component.scss',
    './department-appeal-detail.part2.scss',
    './department-appeal-detail.part3.scss',
    './department-appeal-detail.part4.scss',
    './appeal-evidence.scss',
    './appeal-decision-modal.scss',
  ],
})
export class DepartmentAppealDetailComponent extends LocalizedComponent {
  private readonly api = inject(AppealService);
  private readonly routeState = inject(RouteStateService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly load = new Subject<string>();

  protected readonly id = signal<string | null>(null);
  protected readonly appeal = signal<AppealDetail | null>(null);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly notFound = signal(false);
  protected readonly previewFailed = signal(false);

  protected readonly activeAction = signal<AppealActionKind | null>(null);
  protected readonly actionNote = signal('');
  protected readonly actionFiles = signal<File[]>([]);
  protected readonly showValidation = signal(false);
  protected readonly submitting = signal(false);
  protected readonly errorKey = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);

  protected readonly code = computed(() => {
    const id = this.id();
    return id ? appealCode(id) : '';
  });

  protected readonly noteRequired = computed(() => {
    const kind = this.activeAction();
    return kind === 'DM_RETURN' || kind === 'QA_REJECT' || kind === 'BM_REJECT';
  });

  protected readonly supportsFiles = computed(() => {
    const kind = this.activeAction();
    return kind === 'QA_REJECT' || kind === 'BM_REJECT';
  });

  protected readonly noteValid = computed(
    () => !this.noteRequired() || this.actionNote().trim().length > 0,
  );

  constructor() {
    super();
    this.load
      .pipe(
        switchMap((id) => {
          this.appeal.set(null);
          this.failed.set(false);
          this.notFound.set(false);
          this.loading.set(true);
          return this.api.detail(id).pipe(
            tap((appeal) => this.appeal.set(appeal)),
            catchError((error: unknown) => {
              this.failed.set(true);
              this.notFound.set(error instanceof HttpErrorResponse && error.status === 404);
              return EMPTY;
            }),
            finalize(() => this.loading.set(false)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.routeState
      .watch('appealId')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((id) => {
        if (id) {
          this.id.set(id);
          this.load.next(id);
        } else {
          this.goBack();
        }
      });
  }

  protected retry(): void {
    const id = this.id();
    if (id) this.load.next(id);
  }

  protected exportReconciliationCsv(appeal: AppealDetail): void {
    const header = [
      'Mã giao dịch',
      'Mã CIF Work',
      'Mã CIF Hệ thống lõi',
      'Sản phẩm',
      'Giá trị Work',
      'Giá trị Hệ thống lõi',
      'Trạng thái',
      'Lý do lệch',
    ];
    const rows =
      appeal.transactions.length > 0
        ? appeal.transactions.map((tx) => [
            tx.transactionCode,
            appeal.workCustomerCif ?? '',
            tx.coreCustomerCif ?? '',
            tx.productCode ?? '',
            String(appeal.workTargetValue ?? ''),
            String(tx.amount ?? ''),
            tx.status,
            tx.reason ?? '',
          ])
        : [
            [
              '',
              appeal.workCustomerCif ?? '',
              '',
              appeal.workProductCode ?? '',
              String(appeal.workTargetValue ?? ''),
              '',
              'NO_CORE_TRANSACTION',
              'Chưa có giao dịch đối chiếu',
            ],
          ];
    const escape = (v: string) => `"${v.replace(/"/g, '""')}"`;
    const csv = '\uFEFF' + [header, ...rows].map((r) => r.map(escape).join(',')).join('\r\n');
    const blob = new Blob([csv], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `doi-chieu-${appeal.workCode || this.code()}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  }

  protected goBack(): void {
    const target = this.router.url.startsWith('/appeals/detail')
      ? '/appeals'
      : '/appeals/department';
    void this.router.navigate([target]);
  }

  protected withdrawAppeal(appeal: AppealDetail): void {
    if (this.submitting() || appeal.status !== 'OPEN') return;
    if (!confirm(this.localization.appeals.withdrawConfirm)) return;
    this.submitting.set(true);
    this.errorKey.set(null);
    this.api
      .withdraw(appeal.id)
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (updated) => {
          this.appeal.set(updated);
          this.notice.set(this.localization.appeals.status.WITHDRAWN);
        },
        error: (err: unknown) => this.errorKey.set(appealErrorKey(err)),
      });
  }

  protected openAction(kind: AppealActionKind): void {
    this.activeAction.set(kind);
    this.actionNote.set('');
    this.actionFiles.set([]);
    this.showValidation.set(false);
    this.errorKey.set(null);
  }

  protected closeAction(): void {
    if (!this.submitting()) this.activeAction.set(null);
  }

  protected onActionFilesSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.actionFiles.set(input.files ? Array.from(input.files) : []);
  }

  protected confirmAction(): void {
    this.showValidation.set(true);
    const appeal = this.appeal();
    const kind = this.activeAction();
    if (!appeal || !kind || !this.noteValid() || this.submitting()) {
      return;
    }

    const note = this.actionNote().trim();
    this.errorKey.set(null);
    this.submitting.set(true);

    if (kind === 'DM_RETURN' || kind === 'DM_FORWARD') {
      this.api
        .dmReview(appeal.id, {
          action: kind === 'DM_RETURN' ? 'RETURN' : 'FORWARD',
          note: note || null,
        })
        .pipe(
          finalize(() => this.submitting.set(false)),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe({
          next: (updated) => {
            this.appeal.set(updated);
            this.activeAction.set(null);
            this.notice.set(this.i18n.translate('appeals.decided', { code: this.code() }));
          },
          error: (error: unknown) => this.errorKey.set(appealErrorKey(error)),
        });
      return;
    }

    if (kind === 'QA_ACCEPT' || kind === 'QA_REJECT') {
      const form = new FormData();
      form.append('decision', kind === 'QA_ACCEPT' ? 'ACCEPT' : 'REJECT');
      if (note) form.append('note', note);
      for (const file of this.actionFiles()) {
        form.append('files', file, file.name);
      }
      this.api
        .qaDecide(appeal.id, form)
        .pipe(
          finalize(() => this.submitting.set(false)),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe({
          next: (updated) => {
            this.appeal.set(updated);
            this.activeAction.set(null);
            this.notice.set(this.i18n.translate('appeals.decided', { code: this.code() }));
          },
          error: (error: unknown) => this.errorKey.set(appealErrorKey(error)),
        });
      return;
    }

    if (kind === 'BM_REJECT') {
      const form = new FormData();
      form.append('note', note);
      for (const file of this.actionFiles()) {
        form.append('files', file, file.name);
      }
      this.api
        .bmReject(appeal.id, form)
        .pipe(
          finalize(() => this.submitting.set(false)),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe({
          next: (updated) => {
            this.appeal.set(updated);
            this.activeAction.set(null);
            this.notice.set(this.i18n.translate('appeals.decided', { code: this.code() }));
          },
          error: (error: unknown) => this.errorKey.set(appealErrorKey(error)),
        });
      return;
    }

    // BM_SUBMIT_HO
    this.api
      .submitWorkAppealsToHeadOffice({ appealIds: [appeal.id], note: note || null })
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (result) => {
          const updated = result.appeals.find((item) => item.id === appeal.id);
          if (updated) {
            this.appeal.set(updated);
          } else {
            this.retry();
          }
          this.activeAction.set(null);
          this.notice.set(
            this.i18n.translate('appeals.headOfficeSubmitted', { count: result.processedCount }),
          );
        },
        error: (error: unknown) => this.errorKey.set(appealErrorKey(error)),
      });
  }

  protected preview(file: AppealEvidence): void {
    this.previewFailed.set(false);
    this.api
      .evidence(file.previewUrl)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (blob) => openBlob(blob),
        error: () => this.previewFailed.set(true),
      });
  }

  protected headline(): string {
    const appeal = this.appeal();
    const kind = appeal
      ? this.localization.appeals.type[appeal.appealType]
      : this.localization.appeals.resultAppeal;
    return this.i18n.translate('appeals.detailHeadline', {
      kind,
      employee: appeal?.employeeName ?? '',
    });
  }

  protected subject(): string {
    const appeal = this.appeal();
    if (!appeal) return this.localization.appeals.notAvailable;
    return appealSubject({
      appealType: appeal.appealType,
      workCode: appeal.workCode,
      workTitle: appeal.workTitle,
      riskEventCode: appeal.riskEvent?.code ?? null,
      riskEventType: appeal.riskEvent?.eventType ?? null,
      evaluationPeriodName: appeal.evaluationPeriodName,
    });
  }

  protected discrepancyLabel(code: string): string {
    const map = this.localization.appeals.discrepancy as Record<string, string>;
    return map[code] ?? code;
  }

  protected forwardButtonLabel(): string {
    return this.appeal()?.appealType === 'RISK_EVENT'
      ? this.localization.appeals.dmForwardToQa
      : this.localization.appeals.dmForwardToBm;
  }

  protected actionModalTitle(): string {
    const t = this.localization.appeals;
    switch (this.activeAction()) {
      case 'DM_RETURN':
        return t.dmReturnToEmployee;
      case 'DM_FORWARD':
        return this.forwardButtonLabel();
      case 'QA_ACCEPT':
        return t.qaAcceptAndReverse;
      case 'QA_REJECT':
        return t.rejectAppeal;
      case 'BM_SUBMIT_HO':
        return t.submitToHeadOffice;
      case 'BM_REJECT':
        return t.rejectAppeal;
      default:
        return '';
    }
  }

  protected size(bytes: number | null): string {
    return displayBytes(bytes, this.i18n.currentLanguage(), this.localization.appeals.notAvailable);
  }

  protected errorText(): string {
    const key = this.errorKey();
    return key ? this.i18n.translate(key) : '';
  }

  @HostListener('document:keydown', ['$event'])
  protected handleKeyboard(event: KeyboardEvent): void {
    if (!this.activeAction()) return;

    if (event.key === 'Escape') {
      event.preventDefault();
      this.closeAction();
    } else if (event.key === 'Enter' && event.ctrlKey) {
      event.preventDefault();
      this.confirmAction();
    }
  }
}
