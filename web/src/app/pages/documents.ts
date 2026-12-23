import { Component, inject, OnInit, signal } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { Api, DocumentRow } from '../core/api';

@Component({
  selector: 'app-documents',
  imports: [DatePipe, DecimalPipe],
  template: `
  <div class="h-full overflow-y-auto p-8">
    <div class="mb-6 flex items-end justify-between">
      <div><h1 class="text-2xl font-semibold text-slate-900">Documents</h1>
        <p class="text-sm text-slate-500">PDF, Word, text and Markdown files are split into passages and indexed for search.</p></div>
    </div>
    <label class="card mb-6 flex cursor-pointer flex-col items-center justify-center border-2 border-dashed border-slate-300 px-6 py-8 text-center hover:border-indigo-400"
      [class.border-indigo-500]="dragging()" (dragover)="$event.preventDefault(); dragging.set(true)" (dragleave)="dragging.set(false)" (drop)="onDrop($event)">
      <input type="file" class="hidden" accept=".pdf,.docx,.txt,.md" multiple (change)="onPick($event)" />
      <svg viewBox="0 0 24 24" class="mb-2 h-8 w-8 text-indigo-500" fill="none" stroke="currentColor" stroke-width="1.6"><path d="M12 16V4M7 9l5-5 5 5M4 20h16"/></svg>
      <div class="font-medium text-slate-700">{{ uploading() ? 'Indexing…' : 'Drop files here or click to upload' }}</div>
      <div class="text-xs text-slate-400">PDF, DOCX, TXT or MD · up to 10 MB</div>
    </label>
    @if (message()) { <div class="mb-4 rounded-lg border px-3 py-2 text-sm" [class]="messageOk() ? 'border-emerald-200 bg-emerald-50 text-emerald-800' : 'border-red-200 bg-red-50 text-red-700'">{{ message() }}</div> }
    <div class="grid grid-cols-[1fr_380px] gap-6">
      <div class="card overflow-hidden">
        <table class="w-full">
          <thead class="bg-slate-50"><tr><th class="th">Document</th><th class="th">Type</th><th class="th text-right">Pages</th><th class="th text-right">Passages</th><th class="th">Added</th><th class="th"></th></tr></thead>
          <tbody>
            @for (d of docs(); track d.id) {
              <tr class="cursor-pointer border-t border-slate-100 hover:bg-slate-50" [class.bg-indigo-50]="selected()?.id === d.id" (click)="select(d)">
                <td class="td"><div class="font-medium text-slate-800">{{ d.title }}</div><div class="text-xs text-slate-400">{{ d.fileName }} · {{ d.sizeBytes / 1024 | number: '1.0-0' }} KB</div></td>
                <td class="td"><span class="badge" [class]="badge(d.contentType)">{{ d.contentType }}</span></td>
                <td class="td text-right">{{ d.pages }}</td>
                <td class="td text-right">{{ d.chunkCount }}</td>
                <td class="td text-slate-500">{{ d.uploadedAt | date: 'MMM d, HH:mm' }}</td>
                <td class="td text-right"><button class="text-xs text-slate-400 hover:text-red-600" (click)="remove(d, $event)">Delete</button></td>
              </tr>
            }
          </tbody>
        </table>
      </div>
      <div class="card flex max-h-[calc(100vh-260px)] flex-col">
        @if (selected(); as d) {
          <div class="border-b border-slate-200 px-4 py-3"><div class="font-semibold text-slate-800">{{ d.title }}</div>
            <div class="text-xs text-slate-500">{{ chunks().length }} passages · embeddings: {{ d.embeddingModel }}</div></div>
          <ol class="flex-1 space-y-2 overflow-y-auto p-3">
            @for (c of chunks(); track c.id) {
              <li class="rounded-lg bg-slate-50 p-3 text-xs leading-relaxed text-slate-600"><span class="mb-1 block font-semibold text-slate-400">#{{ c.index + 1 }} · page {{ c.page }}</span>{{ c.text }}</li>
            }
          </ol>
        } @else { <div class="grid flex-1 place-items-center p-6 text-sm text-slate-400">Select a document to see how it was split into passages.</div> }
      </div>
    </div>
  </div>`,
})
export class DocumentsPage implements OnInit {
  private api = inject(Api);
  docs = signal<DocumentRow[]>([]);
  selected = signal<DocumentRow | null>(null);
  chunks = signal<{ id: number; page: number; index: number; text: string }[]>([]);
  dragging = signal(false);
  uploading = signal(false);
  message = signal<string | null>(null);
  messageOk = signal(true);

  ngOnInit() { this.refresh(); }
  refresh() { this.api.documents().subscribe((d) => { this.docs.set(d); if (!this.selected() && d.length) this.select(d[0]); }); }
  select(d: DocumentRow) { this.selected.set(d); this.api.chunks(d.id).subscribe((c) => this.chunks.set(c)); }
  badge(t: string) { return t === 'PDF' ? 'bg-red-50 text-red-700' : t === 'DOCX' ? 'bg-blue-50 text-blue-700' : 'bg-slate-100 text-slate-600'; }

  onPick(e: Event) { this.upload(Array.from((e.target as HTMLInputElement).files ?? [])); }
  onDrop(e: DragEvent) { e.preventDefault(); this.dragging.set(false); this.upload(Array.from(e.dataTransfer?.files ?? [])); }

  private upload(files: File[]) {
    if (!files.length) return;
    this.uploading.set(true);
    let left = files.length;
    for (const f of files) {
      this.api.upload(f).subscribe({
        next: (r) => { this.messageOk.set(true); this.message.set(`Indexed "${r.title}": ${r.pages} page(s), ${r.chunkCount} passages.`); },
        error: (e) => { this.messageOk.set(false); this.message.set(e?.error?.errors?.file?.[0] ?? 'Upload failed.'); },
      }).add(() => { if (--left === 0) { this.uploading.set(false); this.refresh(); } });
    }
  }

  remove(d: DocumentRow, e: Event) {
    e.stopPropagation();
    if (!confirm(`Delete "${d.title}" and its passages?`)) return;
    this.api.deleteDocument(d.id).subscribe(() => { if (this.selected()?.id === d.id) this.selected.set(null); this.refresh(); });
  }
}
