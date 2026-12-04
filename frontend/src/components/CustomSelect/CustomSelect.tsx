import { useState, useRef, useEffect, useId, type KeyboardEvent } from 'react';
import { Skeleton } from '../Skeleton/Skeleton';
import './CustomSelect.css';

export interface SelectOption {
    value: string;
    label: string;
    group?: string;
    isAction?: boolean;
}

interface Props {
    value: string;
    onChange: (value: string) => void;
    options: SelectOption[];
    placeholder?: string;
    className?: string;
    disabled?: boolean;
    loading?: boolean;
    id?: string;
    /** Подпись поля. Без неё и без aria-labelledby поле называется текущим значением. */
    'aria-label'?: string;
    'aria-labelledby'?: string;
    /** Ошибка поля и её текст — как у обычного input в форме */
    'aria-invalid'?: boolean;
    'aria-describedby'?: string;
}

const TEXT = {
    loading: 'Загрузка вариантов',
};

// Пауза, после которой набранные буквы начинают новый поиск (как у нативного select)
const TYPEAHEAD_RESET_MS = 500;
const PAGE_STEP = 10;

/**
 * Выпадающий список по паттерну WAI-ARIA «select-only combobox»: фокус всегда на кнопке,
 * активный вариант передаётся через aria-activedescendant.
 */
const CustomSelect = ({
    value, onChange, options, placeholder, className, disabled, loading = false,
    id, 'aria-label': ariaLabel, 'aria-labelledby': ariaLabelledBy,
    'aria-invalid': ariaInvalid, 'aria-describedby': ariaDescribedBy,
}: Props) => {
    const [open, setOpen] = useState(false);
    const [activeIndex, setActiveIndex] = useState(-1);
    const wrapRef = useRef<HTMLDivElement>(null);
    const listRef = useRef<HTMLDivElement>(null);
    const buttonRef = useRef<HTMLButtonElement>(null);
    const typeahead = useRef({ query: '', at: 0 });
    const baseId = useId();
    const listId = `${baseId}-listbox`;
    const valueId = `${baseId}-value`;
    const optionId = (index: number) => `${baseId}-option-${index}`;

    // Плоский порядок вариантов совпадает с порядком на экране: сначала без группы, затем по группам
    const ungrouped = options.filter(o => !o.group);
    const groups = [...new Set(options.filter(o => o.group).map(o => o.group!))];
    const ordered = [...ungrouped, ...groups.flatMap(group => options.filter(o => o.group === group))];
    const selectedIndex = ordered.findIndex(o => o.value === value);

    const selectedLabel = options.find(o => o.value === value)?.label ?? placeholder ?? '';
    const isPlaceholder = !value && !options.find(o => o.value === value && o.value !== '');
    const inactive = disabled || loading;
    const expanded = open && !loading;

    useEffect(() => {
        if (!expanded) return;
        const handlePointerDown = (e: PointerEvent) => {
            if (wrapRef.current && !wrapRef.current.contains(e.target as Node)) {
                setOpen(false);
            }
        };
        document.addEventListener('pointerdown', handlePointerDown);
        return () => document.removeEventListener('pointerdown', handlePointerDown);
    }, [expanded]);

    useEffect(() => {
        if (!expanded || activeIndex < 0) return;
        const option = listRef.current?.querySelector<HTMLElement>(`[data-index="${activeIndex}"]`);
        option?.scrollIntoView?.({ block: 'nearest' });
    }, [expanded, activeIndex]);

    const openAt = (index: number) => {
        setActiveIndex(Math.max(0, Math.min(index, ordered.length - 1)));
        setOpen(true);
    };

    const close = () => {
        setOpen(false);
        typeahead.current.query = '';
    };

    const handleSelect = (val: string) => {
        onChange(val);
        close();
    };

    // now — время события клавиатуры (event.timeStamp), чтобы не читать часы во время рендера
    const findByTyping = (char: string, now: number): number => {
        const state = typeahead.current;
        state.query = now - state.at > TYPEAHEAD_RESET_MS ? char : state.query + char;
        state.at = now;
        const query = state.query.toLocaleLowerCase('ru-RU');
        const from = expanded ? activeIndex : selectedIndex;
        // Повтор одной буквы перебирает варианты на неё, как в нативном select
        const sameLetter = [...query].every(c => c === query[0]);
        const start = sameLetter || query.length === 1 ? from + 1 : Math.max(from, 0);
        for (let step = 0; step < ordered.length; step++) {
            const index = (start + step) % ordered.length;
            const label = ordered[index].label.toLocaleLowerCase('ru-RU');
            if (label.startsWith(query) || (sameLetter && label.startsWith(query[0]))) return index;
        }
        // Ничего не нашлось по набранному слову — начинаем поиск заново с последней буквы
        if (state.query.length > 1) {
            state.query = '';
            state.at = -Infinity;
            return findByTyping(char, now);
        }
        return -1;
    };

    const handleKeyDown = (e: KeyboardEvent<HTMLButtonElement>) => {
        if (inactive || ordered.length === 0) return;
        const last = ordered.length - 1;
        const current = activeIndex < 0 ? Math.max(selectedIndex, 0) : activeIndex;
        const isChar = e.key.length === 1 && e.key !== ' ' && !e.ctrlKey && !e.metaKey && !e.altKey;

        if (!expanded) {
            const start = Math.max(selectedIndex, 0);
            const actions: Record<string, () => void> = {
                ArrowDown: () => openAt(start),
                ArrowUp: () => openAt(start),
                Enter: () => openAt(start),
                ' ': () => openAt(start),
                Home: () => openAt(0),
                End: () => openAt(last),
            };
            if (actions[e.key]) {
                e.preventDefault();
                actions[e.key]();
            } else if (isChar) {
                e.preventDefault();
                const found = findByTyping(e.key, e.timeStamp);
                openAt(found < 0 ? start : found);
            }
            return;
        }

        const moves: Record<string, number> = {
            ArrowDown: Math.min(current + 1, last),
            ArrowUp: Math.max(current - 1, 0),
            Home: 0,
            End: last,
            PageDown: Math.min(current + PAGE_STEP, last),
            PageUp: Math.max(current - PAGE_STEP, 0),
        };
        if (e.key === 'ArrowUp' && e.altKey) {
            e.preventDefault();
            handleSelect(ordered[current].value);
        } else if (e.key in moves) {
            e.preventDefault();
            setActiveIndex(moves[e.key]);
        } else if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault();
            handleSelect(ordered[current].value);
        } else if (e.key === 'Escape') {
            // Закрывает только список, а не диалог вокруг него
            e.preventDefault();
            e.stopPropagation();
            close();
        } else if (e.key === 'Tab') {
            close();
        } else if (isChar) {
            e.preventDefault();
            const found = findByTyping(e.key, e.timeStamp);
            if (found >= 0) setActiveIndex(found);
        }
    };

    const renderOption = (opt: SelectOption) => {
        const index = ordered.indexOf(opt);
        return (
            <div
                key={opt.value}
                id={optionId(index)}
                role="option"
                aria-selected={opt.value === value}
                data-index={index}
                className={[
                    'csel-item',
                    opt.value === value ? 'csel-item--active' : '',
                    index === activeIndex ? 'csel-item--focused' : '',
                    opt.isAction ? 'csel-item--action' : '',
                ].filter(Boolean).join(' ')}
                // Фокус остаётся на кнопке: mousedown не забирает его у combobox
                onMouseDown={e => { e.preventDefault(); handleSelect(opt.value); }}
                onMouseMove={() => { if (index !== activeIndex) setActiveIndex(index); }}
            >
                {opt.label}
            </div>
        );
    };

    return (
        <div className={`csel-wrap${className ? ` ${className}` : ''}`} ref={wrapRef}>
            <button
                type="button"
                ref={buttonRef}
                id={id}
                role="combobox"
                aria-haspopup="listbox"
                aria-expanded={expanded}
                aria-controls={expanded ? listId : undefined}
                aria-activedescendant={expanded && activeIndex >= 0 ? optionId(activeIndex) : undefined}
                aria-label={loading ? TEXT.loading : ariaLabel}
                aria-labelledby={loading || ariaLabel ? undefined : [ariaLabelledBy, valueId].filter(Boolean).join(' ')}
                aria-invalid={ariaInvalid || undefined}
                aria-describedby={ariaDescribedBy}
                className={`csel-trigger${expanded ? ' csel-trigger--open' : ''}${disabled ? ' csel-trigger--disabled' : ''}`}
                onClick={() => {
                    if (inactive) return;
                    if (expanded) close();
                    else openAt(Math.max(selectedIndex, 0));
                }}
                onKeyDown={handleKeyDown}
                onBlur={e => {
                    if (!wrapRef.current?.contains(e.relatedTarget as Node | null)) close();
                }}
                disabled={inactive}
                aria-busy={loading}
            >
                <span id={valueId} className={isPlaceholder && !value ? 'csel-placeholder' : ''}>
                    {loading ? <Skeleton width={140} height={16} /> : selectedLabel}
                </span>
                <svg
                    className={`csel-chevron${expanded ? ' csel-chevron--open' : ''}`}
                    width="16" height="16" viewBox="0 0 24 24" aria-hidden="true"
                    fill="none" stroke="currentColor" strokeWidth="2"
                >
                    <polyline points="6 9 12 15 18 9" />
                </svg>
            </button>

            {expanded && (
                <div className="csel-dropdown" role="listbox" id={listId} ref={listRef} tabIndex={-1}
                    // Клик по полосе прокрутки фокусирует список — возвращаем фокус на combobox, чтобы работала клавиатура
                    onFocus={() => buttonRef.current?.focus()}
                    aria-labelledby={ariaLabel ? undefined : ariaLabelledBy || valueId} aria-label={ariaLabel}>
                    {ungrouped.map(renderOption)}
                    {groups.map(group => {
                        const groupLabelId = `${baseId}-group-${groups.indexOf(group)}`;
                        return (
                            <div key={group} role="group" aria-labelledby={groupLabelId}>
                                <div className="csel-group-label" id={groupLabelId}>{group}</div>
                                {options.filter(o => o.group === group).map(renderOption)}
                            </div>
                        );
                    })}
                </div>
            )}
        </div>
    );
};

export default CustomSelect;
