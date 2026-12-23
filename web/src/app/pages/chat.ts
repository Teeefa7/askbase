import { Component, ElementRef, inject, input, OnInit, signal, ViewChild, effect } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, ChatMessage, ChunkView, Citation, ConversationSummary } from '../core/api';
import { renderAnswer } from '../core/markdown';
import { DataChart } from './data-chart';

const TOOL_LABELS: Record<string, string> = {
  search_documents: 'Searched documents',
  get_sales_summary: 'Queried sales data',
  get_top_products: 'Queried top products',
};

@Component({
  selector: 'app-chat',
  imports: [FormsModule, RouterLink, DecimalPipe, DataChart],
  template: `
  <div class="flex h-full">
    <!-- conversations -->
    <section class="flex w-64 shrink-0 flex-col border-r border-slate-200 bg-white">
      <div class="p-3"><button class="btn-primary w-full justify-center" (click)="newChat()">+ New chat</button></div>
      <div class="px-4 pb-1 text-xs font-semibold uppercase tracking-wide text-slate-400">Recent</div>
      <ul class="flex-1 overflow-y-auto px-2 text-sm">
        @for (c of conversations(); track c.id) {
          <li><a [routerLink]="['/c', c.id]" class="block truncate rounded-lg px-3 py-2 hover:bg-slate-100" [class.bg-indigo-50]="c.id === conversationId()" [class.text-indigo-700]="c.id === conversationId()">{{ c.title }}</a></li>
        } @empty { <li class="px-3 py-2 text-slate-400">No chats yet</li> }
      </ul>
    </section>

    <!-- messages -->
    <section class="flex min-w-0 flex-1 flex-col bg-slate-50">
      <div #scroller class="flex-1 overflow-y-auto">
        <div class="mx-auto max-w-3xl px-6 py-8">
          @if (messages().length === 0) {
            <div class="pt-10 text-center">
              <h1 class="text-3xl font-semibold tracking-tight text-slate-900">Ask your company's knowledge</h1>
              <p class="mt-2 text-slate-500">Answers come from your documents and sales database, with sources for every fact.</p>
              <div class="mt-8 grid grid-cols-2 gap-3 text-left">
                @for (s of suggestions; track s.q) {
                  <button class="card p-4 text-sm hover:border-indigo-300 hover:shadow" (click)="send(s.q)">
                    <div class="font-medium text-slate-800">{{ s.q }}</div><div class="mt-1 text-xs text-slate-400">{{ s.hint }}</div>
                  </button>
                }
              </div>
            </div>
          }
          @for (m of messages(); track $index) {
            @if (m.role === 'user') {
              <div class="mb-6 flex justify-end"><div class="max-w-[80%] rounded-2xl rounded-br-sm bg-indigo-600 px-4 py-2.5 text-white">{{ m.content }}</div></div>
            } @else {
              <div class="mb-8 flex gap-3">
                <div class="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-gradient-to-br from-violet-500 to-indigo-500 text-xs font-bold text-white">AB</div>
                <div class="min-w-0 flex-1">
                  @if (m.tools.length) {
                    <div class="mb-2 flex flex-wrap gap-1.5">
                      @for (t of m.tools; track $index) {
                        <span class="badge bg-slate-200/70 text-slate-600" [title]="t.arguments">
                          <svg viewBox="0 0 24 24" class="mr-1 h-3.5 w-3.5" fill="none" stroke="currentColor" stroke-width="2"><circle cx="11" cy="11" r="6"/><path d="M20 20l-4-4"/></svg>
                          {{ label(t.name) }} · {{ t.rows }} {{ t.name === 'search_documents' ? 'passages' : 'rows' }}</span>
                      }
                    </div>
                  }
                  <div class="answer card px-5 py-4" (click)="onAnswerClick($event, m)" [innerHTML]="html(m)"></div>
                  @if (m.streaming && !m.content) { <div class="mt-2 flex gap-1 pl-2"><span class="dot"></span><span class="dot"></span><span class="dot"></span></div> }
                  @for (t of m.tables; track $index) {
                    <div class="card mt-3 p-4">
                      <div class="mb-2 text-sm font-semibold text-slate-700">{{ t.title }}</div>
                      @if (t.chart && t.rows.length > 1) { <app-data-chart [table]="t" /> }
                      <table class="mt-2 w-full text-sm">
                        <thead><tr>@for (c of t.columns; track c) { <th class="th !px-2 !py-1.5" [class.!text-right]="isNum(t.rows[0]?.[$index])">{{ c }}</th> }</tr></thead>
                        <tbody>
                          @for (r of t.rows.slice(0, 8); track $index) {
                            <tr class="border-t border-slate-100">@for (v of r; track $index; let ci = $index) { <td class="td !px-2 !py-1.5" [class.text-right]="isNum(v)">{{ cell(t.columns[ci], v) }}</td> }</tr>
                          }
                        </tbody>
                      </table>
                    </div>
                  }
                  @if (m.citations.length) {
                    <div class="mt-3 grid grid-cols-2 gap-2">
                      @for (c of m.citations; track c.ref) {
                        <button class="card flex gap-2 p-3 text-left text-xs hover:border-indigo-300" (click)="openSource(c)">
                          <span class="cite shrink-0">{{ c.ref }}</span>
                          <span class="min-w-0"><span class="block truncate font-semibold text-slate-700">{{ c.document }} · p. {{ c.page }}</span>
                          <span class="line-clamp-2 text-slate-500">{{ c.snippet }}</span></span>
                        </button>
                      }
                    </div>
                  }
                  @if (!m.streaming && m.model) { <div class="mt-2 text-[11px] text-slate-400">{{ m.model }} · {{ (m.ms ?? 0) / 1000 | number: '1.1-1' }} s</div> }
                </div>
              </div>
            }
          }
          @if (error()) { <div class="rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-700">{{ error() }}</div> }
        </div>
      </div>
      <form class="mx-auto w-full max-w-3xl px-6 pb-6" (ngSubmit)="send(draft)">
        <div class="card flex items-end gap-2 p-2 focus-within:border-indigo-400">
          <textarea name="q" [(ngModel)]="draft" rows="1" placeholder="Ask about a policy, a process, or your sales numbers…" (keydown.enter)="onEnter($event)"
            class="max-h-40 flex-1 resize-none bg-transparent px-2 py-2 text-sm outline-none"></textarea>
          <button class="btn-primary" [disabled]="busy() || !draft.trim()">{{ busy() ? 'Thinking…' : 'Ask' }}</button>
        </div>
        <p class="mt-2 text-center text-[11px] text-slate-400">Answers can be wrong. Check the sources before acting on them.</p>
      </form>
    </section>

    <!-- source viewer -->
    @if (source(); as s) {
      <section class="flex w-96 shrink-0 flex-col border-l border-slate-200 bg-white">
        <div class="flex items-center justify-between border-b border-slate-200 px-4 py-3">
          <div><div class="text-sm font-semibold text-slate-800">{{ s.document }}</div><div class="text-xs text-slate-500">Page {{ s.page }}</div></div>
          <button class="text-slate-400 hover:text-slate-700" (click)="source.set(null)">✕</button>
        </div>
        <div class="flex-1 overflow-y-auto whitespace-pre-line p-4 text-sm leading-relaxed text-slate-700">{{ s.text }}</div>
        <a routerLink="/documents" class="border-t border-slate-200 px-4 py-3 text-xs text-indigo-600">Open in documents →</a>
      </section>
    }
  </div>`,
  styles: [`
    :host { display:block; height:100%; }
    .dot { width:6px; height:6px; border-radius:50%; background:#94a3b8; animation: b 1s infinite; } .dot:nth-child(2){animation-delay:.15s} .dot:nth-child(3){animation-delay:.3s}
    @keyframes b { 0%,100%{opacity:.3} 50%{opacity:1} }
  `],
})
export class ChatPage implements OnInit {
  private api = inject(Api);
  private router = inject(Router);
  id = input<string>();
  @ViewChild('scroller') scroller?: ElementRef<HTMLDivElement>;

  conversations = signal<ConversationSummary[]>([]);
  conversationId = signal<number | null>(null);
  messages = signal<ChatMessage[]>([]);
  source = signal<ChunkView | null>(null);
  busy = signal(false);
  error = signal<string | null>(null);
  draft = '';

  suggestions = [
    { q: 'Who has to approve a refund of $1,200?', hint: 'Returns policy' },
    { q: 'What were our sales by region over the last 6 months?', hint: 'Sales database' },
    { q: 'How many vacation days do I get, and can I carry them over?', hint: 'Employee handbook' },
    { q: 'Which 5 products earned the most this year?', hint: 'Sales database' },
  ];

  constructor() {
    effect(() => {
      const id = Number(this.id());
      if (id && id !== this.conversationId() && !this.busy()) this.load(id);
      if (!this.id()) { this.conversationId.set(null); this.messages.set([]); }
    });
  }

  ngOnInit() { this.refreshList(); }
  refreshList() { this.api.conversations().subscribe((c) => this.conversations.set(c)); }

  load(id: number) {
    this.conversationId.set(id);
    this.source.set(null);
    this.api.conversation(id).subscribe((c) => {
      this.messages.set(c.messages.map((m) => ({
        role: m.role, content: m.content, citations: m.meta?.citations ?? [], tools: m.meta?.tools ?? [], tables: m.meta?.tables ?? [], model: m.meta?.model, ms: m.meta?.ms,
      })));
      this.scrollDown();
    });
  }

  newChat() {
    // The URL of a new conversation is set with history.replaceState (no reload of the page), so the router may
    // already think it is on '/'. Clear the view directly as well as navigating.
    this.conversationId.set(null); this.messages.set([]); this.source.set(null); this.error.set(null); this.draft = '';
    this.router.navigate(['/']).then(() => { if (location.pathname !== '/') history.replaceState(null, '', '/'); });
  }
  label(name: string) { return TOOL_LABELS[name] ?? name; }
  isNum(v: unknown) { return typeof v === 'number'; }
  private usd = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD', maximumFractionDigits: 0 });
  private int = new Intl.NumberFormat('en-US');
  /** Money columns as whole dollars, other numbers with thousands separators. */
  cell(column: string, v: unknown) {
    if (typeof v !== 'number') return v;
    return /revenue|amount|usd/i.test(column) ? this.usd.format(v) : this.int.format(v);
  }
  html(m: ChatMessage) { return renderAnswer(m.content, new Set(m.citations.map((c) => c.ref))); }
  onEnter(e: Event) { const k = e as KeyboardEvent; if (!k.shiftKey) { k.preventDefault(); this.send(this.draft); } }

  onAnswerClick(e: MouseEvent, m: ChatMessage) {
    const ref = (e.target as HTMLElement).closest('sup.cite')?.textContent;
    const c = m.citations.find((x) => x.ref === Number(ref));
    if (c) this.openSource(c);
  }

  openSource(c: Citation) { this.api.chunk(c.chunkId).subscribe((s) => this.source.set(s)); }

  async send(question: string) {
    question = question.trim();
    if (!question || this.busy()) return;
    this.draft = '';
    this.error.set(null);
    this.busy.set(true);
    const answer: ChatMessage = { role: 'assistant', content: '', citations: [], tools: [], tables: [], streaming: true };
    this.messages.update((list) => [...list, { role: 'user', content: question, citations: [], tools: [], tables: [] }, answer]);
    this.scrollDown();
    const touch = () => this.messages.update((l) => [...l]);
    try {
      await this.api.ask(question, this.conversationId(), (type, data) => {
        switch (type) {
          case 'conversation':
            if (this.conversationId() !== data.id) { this.conversationId.set(data.id); history.replaceState(null, '', `/c/${data.id}`); }
            break;
          case 'tool': answer.tools.push(data); break;
          case 'delta': answer.content += data.text; break;
          case 'citations': answer.citations = data; break;
          case 'table': answer.tables.push(data); break;
          case 'done': answer.model = data.model; answer.ms = data.ms; break;
        }
        touch();
        this.scrollDown();
      });
    } catch (e: any) {
      this.error.set(e?.message ?? 'Something went wrong.');
    } finally {
      answer.streaming = false;
      touch();
      this.busy.set(false);
      this.refreshList();
    }
  }

  private scrollDown() { setTimeout(() => this.scroller?.nativeElement.scrollTo({ top: 1e9, behavior: 'smooth' })); }
}
