import { Fragment } from 'react';

// Только http(s): javascript:, data: и прочие схемы остаются текстом
const URL_PATTERN = /\bhttps?:\/\/[^\s<>"'«»]+/gi;
const TRAILING_PUNCTUATION = /[.,;:!?)\]]+$/;

/**
 * Обычный текст форума: переносы строк сохраняются CSS (white-space: pre-wrap),
 * ссылки — безопасные <a> с rel="noopener noreferrer". Без dangerouslySetInnerHTML.
 */
export function ForumText({ text, className = '' }: { text: string; className?: string }) {
    const parts: Array<string | { href: string; label: string }> = [];
    let last = 0;
    for (const match of text.matchAll(URL_PATTERN)) {
        const raw = match[0];
        const trailing = raw.match(TRAILING_PUNCTUATION)?.[0] ?? '';
        const href = trailing ? raw.slice(0, -trailing.length) : raw;
        const start = match.index ?? 0;
        if (start > last) parts.push(text.slice(last, start));
        parts.push({ href, label: href });
        last = start + href.length;
    }
    if (last < text.length) parts.push(text.slice(last));

    return (
        <div className={`forum-text ${className}`}>
            {parts.map((part, i) => typeof part === 'string'
                ? <Fragment key={i}>{part}</Fragment>
                : <a key={i} href={part.href} target="_blank" rel="noopener noreferrer nofollow ugc">{part.label}</a>)}
        </div>
    );
}
