import { useEffect, useId, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { usePopoverPlacement } from '../../hooks/usePopoverPlacement';
import './GroupPicker.css';

export type GroupPickerOption = { id: string; name: string };

type Props = {
    options: GroupPickerOption[];
    /** Выбранные группы (идентификаторы). */
    selected: string[];
    onChange: (ids: string[]) => void;
    /** Название поля: подпись списка и кнопки, если нет labelledBy. */
    label: string;
    /** id видимой подписи поля. */
    labelledBy?: string;
    /** Отдельный пункт над группами, например «Все группы». */
    allOption?: { label: string; selected: boolean; onSelect: () => void };
    placeholder?: string;
    loading?: boolean;
    /** Текст, когда групп нет совсем. */
    emptyText?: string;
    disabled?: boolean;
    invalid?: boolean;
    describedBy?: string;
};

const TEXT = {
    search: 'Найти группу',
    searchLabel: 'Поиск группы',
    loading: 'Загрузка групп…',
    nothingFound: 'Ничего не найдено',
    remove: (name: string) => `Убрать группу ${name}`,
    chosen: (count: number) => `Выбрано: ${count}`,
    done: 'Готово',
    placeholder: 'Выберите группы',
};

const POPOVER_HEIGHT = 340;
const ALL_KEY = '__all__';

/**
 * Выбор нескольких групп: поле с выбранными группами-чипами и выпадающий список с поиском и отметками.
 * Клавиатура: ↓/Enter/пробел на поле открывают список, в поиске ↑/↓ — по пунктам, Enter — отметить,
 * Escape — закрыть (только список, не окно вокруг), Tab — уйти дальше. Клик мимо закрывает список.
 */
export default function GroupPicker({
    options, selected, onChange, label, labelledBy, allOption, placeholder = TEXT.placeholder,
    loading = false, emptyText, disabled = false, invalid = false, describedBy,
}: Props) {
    const baseId = useId();
    const [open, setOpen] = useState(false);
    const [query, setQuery] = useState('');
    const [active, setActive] = useState(0);
    const wrapRef = useRef<HTMLDivElement>(null);
    const controlRef = useRef<HTMLDivElement>(null);
    const toggleRef = useRef<HTMLButtonElement>(null);
    const searchRef = useRef<HTMLInputElement>(null);
    const placement = usePopoverPlacement(controlRef, open, POPOVER_HEIGHT);

    const listId = `${baseId}-list`;
    const summaryId = `${baseId}-summary`;
    const optionId = (key: string) => `${baseId}-option-${key}`;

    const chosen = useMemo(() => selected
        .map(id => options.find(option => option.id === id) ?? { id, name: id }), [options, selected]);
    const filtered = useMemo(() => {
        const needle = query.trim().toLocaleLowerCase('ru-RU');
        return needle ? options.filter(option => option.name.toLocaleLowerCase('ru-RU').includes(needle)) : options;
    }, [options, query]);
    // Порядок пунктов для клавиатуры: «Все группы» (без поиска) и найденные группы
    const keys = [...(allOption && !query.trim() ? [ALL_KEY] : []), ...filtered.map(option => option.id)];
    const activeKey = keys[Math.min(active, keys.length - 1)];

    const summary = chosen.length > 0
        ? chosen.map(group => group.name).join(', ')
        : allOption?.selected ? allOption.label : placeholder;

    useEffect(() => {
        if (!open) return;
        const onPointerDown = (event: PointerEvent) => {
            if (wrapRef.current && !wrapRef.current.contains(event.target as Node)) setOpen(false);
        };
        document.addEventListener('pointerdown', onPointerDown);
        return () => document.removeEventListener('pointerdown', onPointerDown);
    }, [open]);

    useEffect(() => {
        if (open) searchRef.current?.focus();
    }, [open]);

    useEffect(() => {
        if (!open || !activeKey) return;
        document.getElementById(`${baseId}-option-${activeKey}`)?.scrollIntoView?.({ block: 'nearest' });
    }, [open, activeKey, baseId]);

    const openList = () => {
        if (disabled) return;
        setQuery('');
        setActive(0);
        setOpen(true);
    };

    const close = (returnFocus: boolean) => {
        setOpen(false);
        setQuery('');
        if (returnFocus) toggleRef.current?.focus();
    };

    const toggle = (key: string) => {
        if (key === ALL_KEY) {
            allOption?.onSelect();
            return;
        }
        onChange(selected.includes(key) ? selected.filter(id => id !== key) : [...selected, key]);
    };

    const onToggleKeyDown = (event: KeyboardEvent<HTMLButtonElement>) => {
        if (!open && (event.key === 'ArrowDown' || event.key === 'ArrowUp')) {
            event.preventDefault();
            openList();
        }
    };

    const onSearchKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
        const last = keys.length - 1;
        if (event.key === 'ArrowDown') {
            event.preventDefault();
            setActive(current => Math.min(current + 1, last));
        } else if (event.key === 'ArrowUp') {
            event.preventDefault();
            setActive(current => Math.max(current - 1, 0));
        } else if (event.key === 'Enter') {
            // Enter в поиске не отправляет форму вокруг, а отмечает пункт
            event.preventDefault();
            if (activeKey) toggle(activeKey);
        } else if (event.key === 'Escape') {
            event.preventDefault();
            event.stopPropagation();
            close(true);
        } else if (event.key === 'Tab') {
            close(false);
        }
    };

    const isChecked = (key: string) => key === ALL_KEY ? Boolean(allOption?.selected) : selected.includes(key);

    const renderOption = (key: string, name: string) => {
        const checked = isChecked(key);
        return <li key={key} id={optionId(key)} role="option" aria-selected={checked}
            className={`gpk-option${checked ? ' gpk-option--checked' : ''}${key === activeKey ? ' gpk-option--active' : ''}${key === ALL_KEY ? ' gpk-option--all' : ''}`}
            // Фокус остаётся в поиске: mousedown не забирает его
            onMouseDown={event => { event.preventDefault(); toggle(key); }}
            onMouseMove={() => { const index = keys.indexOf(key); if (index !== active) setActive(index); }}>
            <span className="gpk-check" aria-hidden="true">
                {checked && <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3">
                    <polyline points="20 6 9 17 4 12" />
                </svg>}
            </span>
            <span className="gpk-option__name">{name}</span>
        </li>;
    };

    return (
        <div className={`gpk${disabled ? ' gpk--disabled' : ''}`} ref={wrapRef}
            onBlur={event => { if (open && !wrapRef.current?.contains(event.relatedTarget as Node | null)) close(false); }}>
            <div ref={controlRef}
                className={`gpk-control${open ? ' gpk-control--open' : ''}${invalid ? ' gpk-control--invalid' : ''}`}
                // Клик по пустому месту поля или по чипу открывает список, как по самой кнопке
                onClick={event => {
                    if (disabled || (event.target as HTMLElement).closest('button')) return;
                    if (open) close(true); else openList();
                }}>
                {chosen.length > 0 && (
                    <ul className="gpk-chips" aria-label={label}>
                        {chosen.map(group => (
                            <li key={group.id} className="gpk-chip">
                                <span className="gpk-chip__name">{group.name}</span>
                                <button type="button" className="gpk-chip__remove" aria-label={TEXT.remove(group.name)} disabled={disabled}
                                    onClick={() => onChange(selected.filter(id => id !== group.id))}>
                                    <svg width="10" height="10" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3"
                                        strokeLinecap="round" aria-hidden="true"><path d="M6 6l12 12M18 6L6 18" /></svg>
                                </button>
                            </li>
                        ))}
                    </ul>
                )}
                <button type="button" ref={toggleRef} className="gpk-toggle" disabled={disabled}
                    aria-haspopup="listbox" aria-expanded={open} aria-controls={open ? listId : undefined}
                    aria-label={labelledBy ? undefined : `${label}: ${summary}`}
                    aria-labelledby={labelledBy ? `${labelledBy} ${summaryId}` : undefined}
                    aria-invalid={invalid || undefined} aria-describedby={describedBy}
                    onClick={() => { if (open) close(true); else openList(); }}
                    onKeyDown={onToggleKeyDown}>
                    <span id={summaryId} className={chosen.length > 0 ? 'gpk-sr-only' : `gpk-toggle__text${allOption?.selected ? '' : ' gpk-toggle__text--placeholder'}`}>
                        {summary}
                    </span>
                    <svg className={`gpk-chevron${open ? ' gpk-chevron--open' : ''}`} width="16" height="16" viewBox="0 0 24 24"
                        fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true"><polyline points="6 9 12 15 18 9" /></svg>
                </button>
            </div>

            {open && (
                <div className={`gpk-popover${placement.up ? ' gpk-popover--up' : ''}`} style={{ maxHeight: placement.maxHeight }}>
                    <input ref={searchRef} className="gpk-search" type="text" role="combobox" value={query}
                        placeholder={TEXT.search} aria-label={TEXT.searchLabel} autoComplete="off"
                        aria-expanded="true" aria-controls={listId} aria-autocomplete="list"
                        aria-activedescendant={activeKey ? optionId(activeKey) : undefined}
                        onChange={event => { setQuery(event.target.value); setActive(0); }}
                        onKeyDown={onSearchKeyDown} />
                    <ul id={listId} className="gpk-list" role="listbox" aria-multiselectable="true" aria-label={label}>
                        {allOption && !query.trim() && renderOption(ALL_KEY, allOption.label)}
                        {filtered.map(option => renderOption(option.id, option.name))}
                    </ul>
                    {loading && <p className="gpk-note" role="status">{TEXT.loading}</p>}
                    {!loading && options.length === 0 && emptyText && <p className="gpk-note">{emptyText}</p>}
                    {!loading && options.length > 0 && filtered.length === 0 && <p className="gpk-note" role="status">{TEXT.nothingFound}</p>}
                    <div className="gpk-footer">
                        <span className="gpk-footer__count">{TEXT.chosen(selected.length)}</span>
                        <button type="button" className="gpk-done" onClick={() => close(true)}>{TEXT.done}</button>
                    </div>
                </div>
            )}
        </div>
    );
}
