import { useState, useRef, useEffect, useLayoutEffect, useMemo, useId, type KeyboardEvent } from 'react';
import './MultiUserPicker.css';

export interface PickerUser {
    id: string;
    fullName: string;
    email: string;
}

interface Props {
    users: PickerUser[];
    onAdd: (ids: string[]) => Promise<void>;
    accent?: 'student' | 'teacher';
    triggerLabel?: string;
    emptyText?: string;
    searchPlaceholder?: string;
    /** Доступное имя поля; по умолчанию — triggerLabel. */
    'aria-label'?: string;
}

const PICKER_TEXT = {
    selected: (count: number) => `Выбрано: ${count}`,
    filterLabel: 'Фильтр по имени или почте',
} as const;

// Панель не выходит за край окна: отступ от края и минимальная высота, ниже которой лучше открыть вверх
const VIEWPORT_GAP = 12;
const PANEL_OFFSET = 6;
const MIN_PANEL_HEIGHT = 260;
const MAX_PANEL_HEIGHT = 440;

type Placement = { up: boolean; maxHeight: number };

/** Куда открыть панель: вниз, если снизу хватает места, иначе туда, где места больше; высота — по свободному месту. */
function placePanel(trigger: { top: number; bottom: number }, viewportHeight: number): Placement {
    const below = viewportHeight - trigger.bottom - PANEL_OFFSET - VIEWPORT_GAP;
    const above = trigger.top - PANEL_OFFSET - VIEWPORT_GAP;
    const up = below < MIN_PANEL_HEIGHT && above > below;
    return { up, maxHeight: Math.max(160, Math.min(MAX_PANEL_HEIGHT, up ? above : below)) };
}

const MultiUserPicker = ({
    users,
    onAdd,
    accent = 'student',
    triggerLabel = 'Выбрать из списка',
    emptyText = 'Нет доступных пользователей',
    searchPlaceholder = 'Фильтр по имени или email...',
    'aria-label': ariaLabel,
}: Props) => {
    const [open, setOpen] = useState(false);
    const [placement, setPlacement] = useState<Placement>({ up: false, maxHeight: MAX_PANEL_HEIGHT });
    const triggerRef = useRef<HTMLButtonElement>(null);
    const panelId = useId();
    const [filter, setFilter] = useState('');
    const [selected, setSelected] = useState<Set<string>>(new Set());
    const [submitting, setSubmitting] = useState(false);
    const wrapRef = useRef<HTMLDivElement>(null);

    // Место под панель считается при открытии и при изменении окна: «Добавить выбранных» всегда видна без прокрутки страницы
    useLayoutEffect(() => {
        if (!open) return;
        const measure = () => {
            const rect = triggerRef.current?.getBoundingClientRect();
            if (rect) setPlacement(placePanel(rect, window.innerHeight));
        };
        measure();
        window.addEventListener('resize', measure);
        return () => window.removeEventListener('resize', measure);
    }, [open]);

    useEffect(() => {
        const handleClickOutside = (e: MouseEvent) => {
            if (wrapRef.current && !wrapRef.current.contains(e.target as Node)) {
                setOpen(false);
            }
        };
        document.addEventListener('mousedown', handleClickOutside);
        return () => document.removeEventListener('mousedown', handleClickOutside);
    }, []);

    // Сбрасываем выбор тех, кого уже нет в списке доступных (после добавления)
    useEffect(() => {
        setSelected(prev => {
            const valid = new Set(users.map(u => u.id));
            const next = new Set([...prev].filter(id => valid.has(id)));
            return next.size === prev.size ? prev : next;
        });
    }, [users]);

    const filtered = useMemo(() => {
        const q = filter.trim().toLowerCase();
        if (!q) return users;
        return users.filter(u =>
            u.fullName.toLowerCase().includes(q) || u.email.toLowerCase().includes(q)
        );
    }, [users, filter]);

    const allFilteredSelected = filtered.length > 0 && filtered.every(u => selected.has(u.id));

    const toggle = (id: string) => {
        setSelected(prev => {
            const next = new Set(prev);
            if (next.has(id)) next.delete(id);
            else next.add(id);
            return next;
        });
    };

    const toggleAllFiltered = () => {
        setSelected(prev => {
            const next = new Set(prev);
            if (allFilteredSelected) {
                filtered.forEach(u => next.delete(u.id));
            } else {
                filtered.forEach(u => next.add(u.id));
            }
            return next;
        });
    };

    const closeOnEscape = (event: KeyboardEvent) => {
        if (event.key !== 'Escape' || !open) return;
        event.stopPropagation();
        setOpen(false);
        triggerRef.current?.focus();
    };

    const name = ariaLabel ?? triggerLabel;

    const handleAdd = async () => {
        if (selected.size === 0) return;
        setSubmitting(true);
        try {
            await onAdd([...selected]);
            setSelected(new Set());
            setFilter('');
            setOpen(false);
        } finally {
            setSubmitting(false);
        }
    };

    return (
        <div className={`mup-wrap mup-wrap--${accent}`} ref={wrapRef} onKeyDown={closeOnEscape}>
            <button
                ref={triggerRef}
                type="button"
                className={`mup-trigger${open ? ' mup-trigger--open' : ''}`}
                // Имя поля + видимое состояние: «Выбрать студентов, выбрано: 2»
                aria-label={selected.size > 0 ? `${name}, ${PICKER_TEXT.selected(selected.size).toLocaleLowerCase('ru-RU')}` : name}
                aria-expanded={open}
                aria-controls={open ? panelId : undefined}
                onClick={() => setOpen(o => !o)}
            >
                <span className="mup-trigger-text">
                    {selected.size > 0 ? PICKER_TEXT.selected(selected.size) : triggerLabel}
                </span>
                <svg
                    className={`mup-chevron${open ? ' mup-chevron--open' : ''}`}
                    width="16" height="16" viewBox="0 0 24 24" aria-hidden="true"
                    fill="none" stroke="currentColor" strokeWidth="2"
                >
                    <polyline points="6 9 12 15 18 9" />
                </svg>
            </button>

            {open && (
                <div id={panelId} role="group" aria-label={name}
                    className={`mup-panel${placement.up ? ' mup-panel--up' : ''}`}
                    style={{ maxHeight: placement.maxHeight }}>
                    <div className="mup-panel-search">
                        <input
                            className="mup-filter"
                            type="search"
                            aria-label={PICKER_TEXT.filterLabel}
                            placeholder={searchPlaceholder}
                            value={filter}
                            onChange={e => setFilter(e.target.value)}
                            autoFocus
                        />
                    </div>

                    {filtered.length > 0 && (
                        <button type="button" className="mup-selectall" onClick={toggleAllFiltered}>
                            <span aria-hidden="true" className={`mup-checkbox${allFilteredSelected ? ' mup-checkbox--checked' : ''}`}>
                                {allFilteredSelected && (
                                    <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3">
                                        <polyline points="20 6 9 17 4 12" />
                                    </svg>
                                )}
                            </span>
                            {allFilteredSelected ? 'Снять выделение' : `Выбрать всех (${filtered.length})`}
                        </button>
                    )}

                    <div className="mup-list">
                        {filtered.length === 0 ? (
                            <p className="mup-empty">{emptyText}</p>
                        ) : (
                            filtered.map(u => {
                                const checked = selected.has(u.id);
                                return (
                                    <button
                                        type="button"
                                        role="checkbox"
                                        aria-checked={checked}
                                        key={u.id}
                                        className={`mup-item${checked ? ' mup-item--checked' : ''}`}
                                        onClick={() => toggle(u.id)}
                                    >
                                        <span aria-hidden="true" className={`mup-checkbox${checked ? ' mup-checkbox--checked' : ''}`}>
                                            {checked && (
                                                <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3">
                                                    <polyline points="20 6 9 17 4 12" />
                                                </svg>
                                            )}
                                        </span>
                                        <span className="mup-avatar" aria-hidden="true">{u.fullName[0]?.toUpperCase()}</span>
                                        <span className="mup-info">
                                            <span className="mup-name">{u.fullName}</span>
                                            <span className="mup-email">{u.email}</span>
                                        </span>
                                    </button>
                                );
                            })
                        )}
                    </div>

                    <div className="mup-footer">
                        <button
                            type="button"
                            className="mup-add-btn"
                            disabled={selected.size === 0 || submitting}
                            onClick={handleAdd}
                        >
                            {submitting ? 'Добавление...' : `Добавить выбранных${selected.size > 0 ? ` (${selected.size})` : ''}`}
                        </button>
                    </div>
                </div>
            )}
        </div>
    );
};

export default MultiUserPicker;
