import { Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Api, Status } from '../core/api';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
  <div class="flex h-screen">
    <aside class="flex w-60 shrink-0 flex-col bg-slate-950 text-slate-300">
      <div class="flex items-center gap-2.5 px-5 py-5 text-lg font-semibold text-white">
        <span class="grid h-8 w-8 place-items-center rounded-lg bg-gradient-to-br from-violet-500 to-indigo-500 text-sm">
          <svg viewBox="0 0 24 24" class="h-4 w-4" fill="none" stroke="currentColor" stroke-width="2.2"><path d="M4 5h16v11H8l-4 4z"/><path d="M9 10h6"/></svg>
        </span> AskBase
      </div>
      <nav class="flex flex-col gap-1 px-3 text-sm">
        <a routerLink="/" routerLinkActive="bg-slate-800 text-white" [routerLinkActiveOptions]="{ exact: false }" [class.bg-slate-800]="isChat()" [class.text-white]="isChat()" class="nav">
          <svg viewBox="0 0 24 24" class="h-4 w-4" fill="none" stroke="currentColor" stroke-width="1.8"><path d="M4 5h16v11H8l-4 4z"/></svg> Ask</a>
        <a routerLink="/documents" routerLinkActive="bg-slate-800 text-white" class="nav">
          <svg viewBox="0 0 24 24" class="h-4 w-4" fill="none" stroke="currentColor" stroke-width="1.8"><path d="M7 3h7l5 5v13H7z"/><path d="M14 3v5h5"/></svg> Documents</a>
        <a routerLink="/insights" routerLinkActive="bg-slate-800 text-white" class="nav">
          <svg viewBox="0 0 24 24" class="h-4 w-4" fill="none" stroke="currentColor" stroke-width="1.8"><path d="M4 20V10M10 20V4M16 20v-7M22 20H2"/></svg> Data &amp; usage</a>
      </nav>
      <div class="mt-auto px-4 py-4 text-xs">
        @if (status(); as s) {
          <div class="rounded-lg bg-slate-900 p-3">
            <div class="flex items-center gap-2 font-medium text-white">
              <span class="h-2 w-2 rounded-full" [class.bg-emerald-400]="s.mode === 'ai'" [class.bg-amber-400]="s.mode === 'offline'"></span>
              {{ s.mode === 'ai' ? 'AI connected' : 'Offline mode' }}
            </div>
            <div class="mt-1 text-slate-400">{{ s.chatModel ?? 'No chat model set' }}</div>
            <div class="text-slate-500">{{ s.documents }} documents · {{ s.chunks }} passages</div>
          </div>
        }
        <a href="/swagger" class="mt-3 block text-slate-500 hover:text-white">API docs (Swagger)</a>
      </div>
    </aside>
    <main class="min-w-0 flex-1 overflow-hidden"><router-outlet /></main>
  </div>`,
  styles: [`.nav { display:flex; align-items:center; gap:.6rem; border-radius:.5rem; padding:.55rem .75rem; } .nav:hover { background: rgb(30 41 59); color: white; }`],
})
export class Shell implements OnInit {
  private api = inject(Api);
  status = signal<Status | null>(null);
  isChat = () => location.pathname === '/' || location.pathname.startsWith('/c/');
  ngOnInit() { this.api.status().subscribe((s) => this.status.set(s)); }
}
