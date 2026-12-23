import { AfterViewInit, Component, ElementRef, Input, OnDestroy, ViewChild } from '@angular/core';
import { Chart, registerables } from 'chart.js';
import { DataTable } from '../core/api';

Chart.register(...registerables);

/** Small chart for a tool result: first column as labels, last numeric column as values. */
@Component({
  selector: 'app-data-chart',
  template: `<div class="h-44"><canvas #c></canvas></div>`,
})
export class DataChart implements AfterViewInit, OnDestroy {
  @Input({ required: true }) table!: DataTable;
  @ViewChild('c') canvas!: ElementRef<HTMLCanvasElement>;
  private chart?: Chart;

  ngAfterViewInit() {
    const labels = this.table.rows.map((r) => String(r[0]));
    const values = this.table.rows.map((r) => Number(r[r.length - 1]));
    this.chart = new Chart(this.canvas.nativeElement, {
      type: this.table.chart === 'line' ? 'line' : 'bar',
      data: {
        labels,
        datasets: [{ data: values, backgroundColor: '#818cf8', borderColor: '#6366f1', borderRadius: 6, tension: 0.35, fill: false, pointRadius: 2 }],
      },
      options: {
        maintainAspectRatio: false,
        indexAxis: this.table.chart === 'bar' && labels.some((l) => l.length > 12) ? 'y' : 'x',
        plugins: { legend: { display: false } },
        scales: { x: { grid: { display: false }, ticks: { font: { size: 10 } } }, y: { grid: { color: '#eef0f6' }, ticks: { font: { size: 10 } } } },
      },
    });
  }

  ngOnDestroy() { this.chart?.destroy(); }
}
