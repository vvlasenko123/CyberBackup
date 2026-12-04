import { useEffect, useId, useRef, useState } from 'react';
import './RowMenu.css';

export type RowMenuItem = {
    label: string;
    onSelect: () => void;
    danger?: boolean;
    disabled?: boolean;
};

/**
 * Меню «⋯» действий строки (макеты m07, m13): кнопка по паттерну WAI-ARIA menu button.
 * Открывается кликом или Enter/Пробел/↓, стрелки ходят по пунктам, Escape и клик мимо закрывают
 * и возвращают фокус на кнопку. Работает тапом — без наведения.
 */
export function RowMenu({ label, items }: { label: string; items: RowMenuItem[] }) {
    const [open, setOpen] = useState(false);
    const buttonRef = useRef<HTMLButtonElement>(null);
    const menuRef = useRef<HTMLUListElement>(null);
    const id = useId();

    useEffect(() => {
        if (!open) return;
        menuRef.current?.querySelector<HTMLButtonElement>('button:not(:disabled)')?.focus();
        const onPointer = (event: PointerEvent) => {
            const target = event.target as Node;
            if (!menuRef.current?.contains(target) && !buttonRef.current?.contains(target)) setOpen(false);
        };
        document.addEventListener('pointerdown', onPointer);
        return () => document.removeEventListener('pointerdown', onPointer);
    }, [open]);

    const close = () => {
        setOpen(false);
        buttonRef.current?.focus();
    };

    const onMenuKey = (event: React.KeyboardEvent) => {
        const buttons = Array.from(menuRef.current?.querySelectorAll<HTMLButtonElement>('button:not(:disabled)') ?? []);
        const index = buttons.indexOf(document.activeElement as HTMLButtonElement);
        if (event.key === 'Escape' || event.key === 'Tab') {
            if (event.key === 'Escape') event.preventDefault();
            close();
        } else if (event.key === 'ArrowDown') {
            event.preventDefault();
            buttons[(index + 1) % buttons.length]?.focus();
        } else if (event.key === 'ArrowUp') {
            event.preventDefault();
            buttons[(index - 1 + buttons.length) % buttons.length]?.focus();
        }
    };

    return (
        <div className="row-menu">
            <button ref={buttonRef} type="button" className="row-menu__trigger" aria-label={label}
                aria-haspopup="menu" aria-expanded={open} aria-controls={open ? id : undefined}
                onClick={() => setOpen(value => !value)}
                onKeyDown={event => { if (event.key === 'ArrowDown') { event.preventDefault(); setOpen(true); } }}>
                <span aria-hidden="true">⋯</span>
            </button>
            {open && (
                <ul ref={menuRef} id={id} role="menu" aria-label={label} className="row-menu__list" onKeyDown={onMenuKey}>
                    {items.map(item => (
                        <li key={item.label} role="none">
                            <button type="button" role="menuitem" disabled={item.disabled}
                                className={`row-menu__item${item.danger ? ' row-menu__item--danger' : ''}`}
                                onClick={() => { setOpen(false); item.onSelect(); }}>
                                {item.label}
                            </button>
                        </li>
                    ))}
                </ul>
            )}
        </div>
    );
}
