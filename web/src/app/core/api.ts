import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

export interface Citation { ref: number; chunkId: number; documentId: number; document: string; page: number; snippet: string; }
export interface ToolCall { name: string; arguments: string; rows: number; }
export interface DataTable { title: string; columns: string[]; rows: (string | number)[][]; chart: 'bar' | 'line' | null; }
export interface ChatMessage {
  role: 'user' | 'assistant';
  content: string;
  citations: Citation[];
  tools: ToolCall[];
  tables: DataTable[];
  model?: string;
  ms?: number;
  streaming?: boolean;
}
export interface ConversationSummary { id: number; title: string; createdAt: string; messages: number; }
export interface DocumentRow { id: number; title: string; fileName: string; contentType: string; sizeBytes: number; pages: number; chunkCount: number; embeddingModel: string; uploadedAt: string; }
export interface Status { mode: 'ai' | 'offline'; provider: string; chatModel: string | null; embeddingModel: string; documents: number; chunks: number; orders: number; questions: number; tokens: number; }
export interface ChunkView { id: number; documentId: number; document: string; page: number; text: string; }

@Injectable({ providedIn: 'root' })
export class Api {
  private http = inject(HttpClient);

  conversations() { return this.http.get<ConversationSummary[]>('/api/conversations'); }
  conversation(id: number) { return this.http.get<{ id: number; title: string; messages: { role: 'user' | 'assistant'; content: string; meta: any }[] }>(`/api/conversations/${id}`); }
  deleteConversation(id: number) { return this.http.delete(`/api/conversations/${id}`); }
  documents() { return this.http.get<DocumentRow[]>('/api/documents'); }
  upload(file: File) { const f = new FormData(); f.append('file', file); return this.http.post<{ id: number; title: string; pages: number; chunkCount: number }>('/api/documents', f); }
  deleteDocument(id: number) { return this.http.delete(`/api/documents/${id}`); }
  chunks(id: number) { return this.http.get<{ id: number; page: number; index: number; text: string }[]>(`/api/documents/${id}/chunks`); }
  chunk(id: number) { return this.http.get<ChunkView>(`/api/chunks/${id}`); }
  status() { return this.http.get<Status>('/api/status'); }
  salesOverview() { return this.http.get<{ revenue12m: number; orders12m: number; byMonth: { month: string; revenue: number }[]; byRegion: { region: string; revenue: number }[] }>('/api/sales/overview'); }

  /** Posts a question and calls onEvent for each server-sent event as it arrives. */
  async ask(question: string, conversationId: number | null, onEvent: (type: string, data: any) => void, signal?: AbortSignal) {
    const res = await fetch('/api/chat', {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ question, conversationId }), signal,
    });
    if (!res.ok || !res.body) throw new Error((await res.json().catch(() => null))?.error ?? `Request failed (${res.status})`);
    const reader = res.body.getReader();
    const decoder = new TextDecoder();
    let buffer = '';
    for (;;) {
      const { done, value } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });
      let i: number;
      while ((i = buffer.indexOf('\n\n')) >= 0) {
        const block = buffer.slice(0, i); buffer = buffer.slice(i + 2);
        const type = /^event: (.*)$/m.exec(block)?.[1];
        const data = /^data: (.*)$/m.exec(block)?.[1];
        if (type && data) onEvent(type, JSON.parse(data));
      }
    }
  }
}
