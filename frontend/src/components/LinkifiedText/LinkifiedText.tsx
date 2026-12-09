import { Fragment } from 'react';
import './LinkifiedText.css';

// Только http(s): javascript:, data: и прочие схемы остаются текстом
const URL_PATTERN = /\bhttps?:\/\/[^\s<>"'«»]+/gi;
const TRAILING_PUNCTUATION = /[.,;:!?)\]]+$/;

type Part = string | { href: string };

function splitLinks(text: string): Part[] {
    const parts: Part[] = [];
    let last = 0;
    for (const match of text.matchAll(URL_PATTERN)) {
        const raw = match[0];
        const trailing = raw.match(TRAILING_PUNCTUATION)?.[0] ?? '';
        const href = trailing ? raw.slice(0, -trailing.length) : raw;
        const start = match.index ?? 0;
        if (start > last) parts.push(text.slice(last, start));
        parts.push({ href });
        last = start + href.length;
    }
    if (last < text.length) parts.push(text.slice(last));
    return parts;
}

interface LinkifiedTextProps {
    text: string;
    className?: string;
    /** Тег обёртки: div по умолчанию, p — для абзаца внутри карточки. */
    as?: 'div' | 'p' | 'span';
}

/**
 * Обычный текст пользователя: переносы строк сохраняются (white-space: pre-wrap),
 * адреса http(s) — безопасные <a> в новой вкладке с rel="noopener noreferrer".
 * Без dangerouslySetInnerHTML: всё остальное React экранирует сам.
 */
export function LinkifiedText({ text, className = '', as: Tag = 'div' }: LinkifiedTextProps) {
    return (
        <Tag className={`linkified-text ${className}`.trim()}>
            {splitLinks(text).map((part, i) => typeof part === 'string'
                ? <Fragment key={i}>{part}</Fragment>
                : <a key={i} href={part.href} target="_blank" rel="noopener noreferrer nofollow ugc">{part.href}</a>)}
        </Tag>
    );
}
