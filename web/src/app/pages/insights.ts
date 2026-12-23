import { AfterViewInit, Component, ElementRef, inject, signal, ViewChild } from '@angular/core';
import { CurrencyPipe, DecimalPipe } from '@angular/common';
import { Chart, registerables } from 'chart.js';
import { Api, Status } from '../core/api';

Chart.register(...registerables);

@Component({
  selector: 'app-insights',
  imports: [CurrencyPipe, DecimalPipe],
  template: `
  <div class="h-full overflow-y-auto p-8">
    <h1 class="text-2xl font-semibold text-slate-900">Data &amp; usage</h1>
    <p class="mb-6 text-sm text-slate-500">The sales database the assistant can query through read-only tools, and how the assistant is being used.</p>
    <div class="mb-6 grid grid-cols-4 gap-4">
      <div class="card p-4"><div class="text-xs font-semibold uppercase text-slate-400">Revenue, 12 months</div><div class="mt-1 text-2xl font-bold">{{ overview()?.revenue12m | currency: 'USD' : 'symbol' : '1.0-0' }}</div></div>
      <div class="card p-4"><div class="text-xs font-semibold uppercase text-slate-400">Orders, 12 months</div><div class="mt-1 text-2xl font-bold">{{ overview()?.orders12m | number }}</div></div>
      <div class="card p-4"><div class="text-xs font-semibold uppercase text-slate-400">Questions answered</div><div class="mt-1 text-2xl font-bold">{{ status()?.questions | number }}</div></div>
      <div class="card p-4"><div class="text-xs font-semibold uppercase text-slate-400">Tokens used</div><div class="mt-1 text-2xl font-bold">{{ status()?.tokens | number }}</div></div>
    </div>
    <div class="grid grid-cols-[2fr_1fr] gap-6">
      <div class="card p-5"><div class="mb-3 font-semibold text-slate-700">Monthly revenue</div><div class="h-64"><canvas #month></canvas></div></div>
      <div class="card p-5"><div class="mb-3 font-semibold text-slate-700">Revenue by region</div><div class="h-64"><canvas #region></canvas></div></div>
    </div>
    <div class="card mt-6 p-5">
      <div class="mb-3 font-semibold text-slate-700">Assistant setup</div>
      <dl class="grid grid-cols-4 gap-4 text-sm">
        <div><dt class="text-slate-400">Mode</dt><dd class="font-medium">{{ status()?.mode === 'ai' ? 'AI answers' : 'Offline (passages only)' }}</dd></div>
        <div><dt class="text-slate-400">Provider</dt><dd class="font-medium">{{ status()?.provider }}</dd></div>
        <div><dt class="text-slate-400">Chat model</dt><dd class="font-medium">{{ status()?.chatModel ?? 'none' }}</dd></div>
        <div><dt class="text-slate-400">Embeddings</dt><dd class="font-medium">{{ status()?.embeddingModel }}</dd></div>
      </dl>
      <p class="mt-4 text-xs text-slate-500">Tools available to the model: <code>search_documents</code>, <code>get_sales_summary</code>, <code>get_top_products</code>. They are read-only and parameterized, so the model never writes SQL.</p>
    </div>
  </div>`,
})
export class InsightsPage implements AfterViewInit {
  private api = inject(Api);
  @ViewChild('month') month!: ElementRef<HTMLCanvasElement>;
  @ViewChild('region') region!: ElementRef<HTMLCanvasElement>;
  status = signal<Status | null>(null);
  overview = signal<{ revenue12m: number; orders12m: number } | null>(null);

  ngAfterViewInit() {
    this.api.status().subscribe((s) => this.status.set(s));
    this.api.salesOverview().subscribe((o) => {
      this.overview.set(o);
      new Chart(this.month.nativeElement, {
        type: 'bar',
        data: { labels: o.byMonth.map((m) => m.month), datasets: [{ data: o.byMonth.map((m) => m.revenue), backgroundColor: '#818cf8', borderRadius: 6 }] },
        options: { maintainAspectRatio: false, plugins: { legend: { display: false } }, scales: { x: { grid: { display: false } } } },
      });
      new Chart(this.region.nativeElement, {
        type: 'doughnut',
        data: { labels: o.byRegion.map((r) => r.region), datasets: [{ data: o.byRegion.map((r) => r.revenue), backgroundColor: ['#6366f1', '#a78bfa', '#38bdf8', '#34d399'] }] },
        options: { maintainAspectRatio: false, plugins: { legend: { position: 'bottom' } }, cutout: '62%' },
      });
    });
  }
}
