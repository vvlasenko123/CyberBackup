import { useEffect, useId, useLayoutEffect, useRef, type ReactNode } from 'react';
import './Dialog.css';

const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), textarea:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])';

const DIALOG_TEXT = { close: 'Закрыть' } as const;

type Props = {
    title: string;
    /** Пояснение под заголовком (связывается через aria-describedby). */
    description?: ReactNode;
    children: ReactNode;
    /** Кнопки внизу окна. */
    footer?: ReactNode;
    onClose: () => void;
    /** Пока идёт запрос, окно не закрывается ни по Escape, ни по фону. */
    busy?: boolean;
    size?: 'sm' | 'md';
    /** Роль для подтверждений — alertdialog. */
    role?: 'dialog' | 'alertdialog';
};

/**
 * Модальное окно: фокус внутрь и обратно, Tab по кругу, Escape и клик по фону закрывают,
 * фон не прокручивается. На телефоне окно прижимается к низу экрана с учётом safe-area.
 */
export function Dialog({ title, description, children, footer, onClose, busy = false, size = 'md', role = 'dialog' }: Props) {
    const ids = useId();
    const panelRef = useRef<HTMLDivElement>(null);
    const busyRef = useRef(busy);
    const closeRef = useRef(onClose);
    useLayoutEffect(() => {
        busyRef.current = busy;
        closeRef.current = onClose;
    });

    useEffect(() => {
        const previouslyFocused = document.activeElement as HTMLElement | null;
        const previousOverflow = document.body.style.overflow;
        document.body.style.overflow = 'hidden';
        const panel = panelRef.current;
        const first = panel?.querySelector<HTMLElement>('[data-autofocus]') ?? panel?.querySelector<HTMLElement>(FOCUSABLE);
        (first ?? panel)?.focus();

        return () => {
            document.body.style.overflow = previousOverflow;
            if (previouslyFocused && document.contains(previouslyFocused)) previouslyFocused.focus();
        };
    }, []);

    const onKeyDown = (event: React.KeyboardEvent<HTMLDivElement>) => {
        if (event.key === 'Escape') {
            event.stopPropagation();
            if (!busyRef.current) closeRef.current();
            return;
        }
        if (event.key !== 'Tab' || !panelRef.current) return;
        const items = Array.from(panelRef.current.querySelectorAll<HTMLElement>(FOCUSABLE));
        if (items.length === 0) return;
        const first = items[0];
        const last = items[items.length - 1];
        if (event.shiftKey && document.activeElement === first) {
            event.preventDefault();
            last.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
            event.preventDefault();
            first.focus();
        }
    };

    return (
        <div className="dialog-backdrop" onMouseDown={event => {
            if (event.target === event.currentTarget && !busyRef.current) closeRef.current();
        }}>
            <div
                ref={panelRef}
                className={`dialog dialog--${size}`}
                role={role}
                aria-modal="true"
                aria-labelledby={`${ids}-title`}
                aria-describedby={description ? `${ids}-description` : undefined}
                aria-busy={busy || undefined}
                tabIndex={-1}
                onKeyDown={onKeyDown}
            >
                <header className="dialog__header">
                    <h2 className="dialog__title" id={`${ids}-title`}>{title}</h2>
                    <button type="button" className="dialog__close" aria-label={DIALOG_TEXT.close}
                        onClick={onClose} disabled={busy}>
                        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"
                            strokeLinecap="round" aria-hidden="true"><path d="M6 6l12 12M18 6L6 18" /></svg>
                    </button>
                </header>
                {description && <p className="dialog__description" id={`${ids}-description`}>{description}</p>}
                <div className="dialog__body">{children}</div>
                {footer && <footer className="dialog__footer">{footer}</footer>}
            </div>
        </div>
    );
}
