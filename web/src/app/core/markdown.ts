import { marked } from 'marked';

/**
 * Renders the assistant's markdown safely and turns [n] into source pills. '<' and '&' are escaped first, so the model
 * can't inject HTML; '>' stays so markdown quotes work. Angular's sanitizer then runs on the result, which is why the
 * pills are <sup> elements (buttons and data attributes would be stripped).
 */
export function renderAnswer(text: string, refs: Set<number>): string {
  const escaped = text.replace(/&/g, '&amp;').replace(/</g, '&lt;');
  const html = marked.parse(escaped, { async: false, gfm: true, breaks: false }) as string;
  return html.replace(/\[(\d{1,2})\]/g, (m, n) => (refs.has(+n) ? `<sup class="cite" title="Open source ${n}">${n}</sup>` : m));
}
