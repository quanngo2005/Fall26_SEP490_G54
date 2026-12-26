import {
  afterNextRender,
  Component,
  DestroyRef,
  ElementRef,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import {
  SalesDashboard,
  SalesKpi,
  SalesKpiDetail,
  SalesScope,
} from '../../../core/sales-dashboard.models';
import { SalesDashboardService } from '../../../core/sales-dashboard.service';
import { RightDrawerComponent } from '../../../shared/target/right-drawer/right-drawer.component';
import { StatusBadgeComponent } from '../../../shared/ui/status-badge.component';
import { SalesDashboardDisplay, traceId } from './sales-dashboard-display';

type DetailState =
  | { kind: 'loading' }
  | { kind: 'ready'; detail: SalesKpiDetail }
  | { kind: 'error'; trace: string | null };

@Component({
  selector: 'app-sales-kpi-drawer',
  imports: [RouterLink, RightDrawerComponent, StatusBadgeComponent],
  templateUrl: './sales-kpi-drawer.component.html',
  styleUrl: './sales-kpi-drawer.component.scss',
  host: { '(document:keydown.escape)': 'onEscape($event)' },
})
export class SalesKpiDrawerComponent extends SalesDashboardDisplay implements OnInit {
  readonly kpi = input.required<SalesKpi>();
  readonly view = input.required<SalesScope>();
  readonly dashboard = input.required<SalesDashboard>();
  readonly closed = output<void>();

  private readonly api = inject(SalesDashboardService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly state = signal<DetailState>({ kind: 'loading' });

  constructor() {
    super();
    afterNextRender(() => {
      this.element.nativeElement
        .querySelector<HTMLButtonElement>('[role="dialog"] button')
        ?.focus();
    });
  }

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.state.set({ kind: 'loading' });
    this.api
      .getKpi(this.kpi().kpiId, this.dashboard().period.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (detail) => this.state.set({ kind: 'ready', detail }),
        error: (error: unknown) => this.state.set({ kind: 'error', trace: traceId(error) }),
      });
  }

  protected onEscape(event: Event): void {
    if (event.defaultPrevented) return;
    event.preventDefault();
    this.closed.emit();
  }
}
