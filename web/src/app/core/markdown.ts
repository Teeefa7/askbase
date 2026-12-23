import { marked } from 'marked';

/** Renders the assistant's markdown safely (HTML escaped first) and turns [n] into source pills. */
export function renderAnswer(text: string, refs: Set<number>): string {
  const escaped = text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  const html = marked.parse(escaped, { async: false, gfm: true, breaks: false }) as string;
  return html.replace(/\[(\d{1,2})\]/g, (m, n) => (refs.has(+n) ? `<button class="cite" data-ref="${n}">${n}</button>` : m));
}
