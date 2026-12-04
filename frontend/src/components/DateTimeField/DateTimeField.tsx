import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import { DayPicker } from 'react-day-picker';
import { ru } from 'react-day-picker/locale';
import 'react-day-picker/style.css';
import { usePopoverPlacement } from '../../hooks/usePopoverPlacement';
import {
    formatValue, joinValue, maskDisplay, maskTime, parseDisplay, parseTime, splitValue, type DateTimeMode,
} from './dateTimeValue';
import './DateTimeField.css';

type Props = {
    /** «2026-12-04T16:40» (дата и время) или «2026-12-04» (только дата), пустая строка — не задано. */
    value: string;
    onChange: (value: string) => void;
    mode?: DateTimeMode;
    id?: string;
    'aria-label'?: string;
    'aria-labelledby'?: string;
    'aria-describedby'?: string;
    'aria-invalid'?: boolean;
    required?: boolean;
    /** Кнопка «Очистить» — для необязательного поля. */
    clearable?: boolean;
    disabled?: boolean;
    /** Время, которое ставится при выборе дня, если время ещё не задано. */
    defaultTime?: string;
    className?: string;
    inputClassName?: string;
};

const TEXT = {
    placeholder: { datetime: 'ДД.ММ.ГГГГ, ЧЧ:ММ', date: 'ДД.ММ.ГГГГ' },
    open: { datetime: 'Выбрать дату и время', date: 'Выбрать дату' },
    dialog: { datetime: 'Выбор даты и времени', date: 'Выбор даты' },
    clear: 'Очистить',
    time: 'Время',
    timePlaceholder: 'ЧЧ:ММ',
    done: 'Готово',
    previousMonth: 'Предыдущий месяц',
    nextMonth: 'Следующий месяц',
};

const POPOVER_HEIGHT = { datetime: 430, date: 360 };

/**
 * Поле даты (и времени) вместо системного `datetime-local`: текст «04.12.2026, 16:40» можно набрать
 * (маска сама ставит точки и двоеточие) или выбрать во всплывающем календаре с полем времени.
 * Календарь открывается щелчком по полю, кнопкой-календарём или ↓; Escape закрывает только его.
 */
export default function DateTimeField({
    value, onChange, mode = 'datetime', id, 'aria-label': ariaLabel, 'aria-labelledby': ariaLabelledBy,
    'aria-describedby': ariaDescribedBy, 'aria-invalid': ariaInvalid, required, clearable = false, disabled = false,
    defaultTime = '09:00', className, inputClassName,
}: Props) {
    const baseId = useId();
    const inputId = id ?? `${baseId}-input`;
    const popoverId = `${baseId}-popover`;
    const [text, setText] = useState(() => formatValue(value, mode));
    // Значение, которое сейчас показано в тексте: новое значение снаружи переписывает текст
    const [shown, setShown] = useState(value);
    if (value !== shown) {
        setShown(value);
        setText(formatValue(value, mode));
    }
    const [open, setOpen] = useState(false);
    const [focusCalendar, setFocusCalendar] = useState(false);
    const [timeText, setTimeText] = useState('');
    const wrapRef = useRef<HTMLDivElement>(null);
    const inputRef = useRef<HTMLInputElement>(null);
    const placement = usePopoverPlacement(wrapRef, open, POPOVER_HEIGHT[mode]);

    const parts = splitValue(value);
    const selectedDate = parts?.date;

    useEffect(() => {
        if (!open) return;
        const onPointerDown = (event: PointerEvent) => {
            if (wrapRef.current && !wrapRef.current.contains(event.target as Node)) setOpen(false);
        };
        document.addEventListener('pointerdown', onPointerDown);
        return () => document.removeEventListener('pointerdown', onPointerDown);
    }, [open]);

    const commit = (next: string) => {
        setShown(next);
        if (next !== value) onChange(next);
    };

    const openPopover = (withFocus: boolean) => {
        if (disabled) return;
        setTimeText(parts?.time ?? '');
        setFocusCalendar(withFocus);
        setOpen(true);
    };

    const close = (returnFocus: boolean) => {
        setOpen(false);
        if (returnFocus) inputRef.current?.focus();
    };

    const onTextChange = (raw: string) => {
        const next = maskDisplay(text, raw, mode);
        setText(next);
        // Дата со временем применяется, когда набрано и время: иначе «04.12.2026» подставило бы время раньше времени
        const parsed = parseDisplay(next, mode, null);
        if (parsed === null) return;
        commit(parsed);
        // Полная дата сразу приводится к общему виду: «3.12.2026» → «03.12.2026»
        if (parsed) setText(formatValue(parsed, mode));
    };

    const onTextBlur = () => {
        const parsed = parseDisplay(text, mode, parts?.time ?? defaultTime);
        if (parsed === null) {
            setText(formatValue(value, mode)); // недописанный текст возвращается к последнему верному значению
            return;
        }
        commit(parsed);
        setText(formatValue(parsed, mode));
    };

    const pickDay = (day: Date) => {
        const time = parseTime(timeText) ?? parts?.time ?? defaultTime;
        const next = joinValue(day, time, mode);
        commit(next);
        setText(formatValue(next, mode));
        if (mode === 'datetime') setTimeText(time);
        if (mode === 'date') close(true);
    };

    const onTimeChange = (raw: string) => {
        const next = maskTime(timeText, raw);
        setTimeText(next);
        const time = parseTime(next);
        if (!time || !selectedDate) return;
        const nextValue = joinValue(selectedDate, time, mode);
        commit(nextValue);
        setText(formatValue(nextValue, mode));
    };

    const onWrapKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
        if (event.key === 'Escape' && open) {
            // Закрывает только календарь, а не окно вокруг поля
            event.preventDefault();
            event.stopPropagation();
            close(true);
        }
    };

    const onInputKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
        if (event.key === 'ArrowDown' && !open) {
            event.preventDefault();
            openPopover(true);
        }
    };

    const clear = () => {
        commit('');
        setText('');
        setTimeText('');
        inputRef.current?.focus();
    };

    return (
        <div ref={wrapRef} className={`dtf${disabled ? ' dtf--disabled' : ''}${className ? ` ${className}` : ''}`}
            onKeyDown={onWrapKeyDown}
            onBlur={event => { if (open && !wrapRef.current?.contains(event.relatedTarget as Node | null)) setOpen(false); }}>
            <div className={`dtf-control${ariaInvalid ? ' dtf-control--invalid' : ''}${clearable && value && !disabled ? ' dtf-control--clearable' : ''}`}>
                <input ref={inputRef} id={inputId} type="text" inputMode="numeric" autoComplete="off" spellCheck={false}
                    className={`dtf-input${inputClassName ? ` ${inputClassName}` : ''}`}
                    value={text} placeholder={TEXT.placeholder[mode]} disabled={disabled} required={required}
                    aria-label={ariaLabel} aria-labelledby={ariaLabelledBy} aria-describedby={ariaDescribedBy}
                    aria-invalid={ariaInvalid || undefined}
                    onChange={event => onTextChange(event.target.value)}
                    onBlur={onTextBlur}
                    onClick={() => { if (!open) openPopover(false); }}
                    onKeyDown={onInputKeyDown} />
                {clearable && value && !disabled && (
                    <button type="button" className="dtf-icon-btn" aria-label={TEXT.clear} title={TEXT.clear} onClick={clear}>
                        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5"
                            strokeLinecap="round" aria-hidden="true"><path d="M6 6l12 12M18 6L6 18" /></svg>
                    </button>
                )}
                <button type="button" className="dtf-icon-btn" disabled={disabled} aria-label={TEXT.open[mode]} title={TEXT.open[mode]}
                    aria-haspopup="dialog" aria-expanded={open} aria-controls={open ? popoverId : undefined}
                    onClick={() => { if (open) close(true); else openPopover(true); }}>
                    <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"
                        strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                        <rect x="3" y="5" width="18" height="16" rx="2" /><path d="M16 3v4M8 3v4M3 10h18" />
                    </svg>
                </button>
            </div>

            {open && (
                <div id={popoverId} role="dialog" aria-label={TEXT.dialog[mode]}
                    className={`dtf-popover${placement.up ? ' dtf-popover--up' : ''}`} style={{ maxHeight: placement.maxHeight }}>
                    <DayPicker
                        mode="single"
                        required
                        locale={ru}
                        weekStartsOn={1}
                        showOutsideDays
                        selected={selectedDate}
                        defaultMonth={selectedDate ?? new Date()}
                        onSelect={pickDay}
                        autoFocus={focusCalendar}
                        labels={{ labelPrevious: () => TEXT.previousMonth, labelNext: () => TEXT.nextMonth }}
                    />
                    {mode === 'datetime' && (
                        <div className="dtf-footer">
                            <label className="dtf-time">
                                <span>{TEXT.time}</span>
                                <input className="dtf-time__input" type="text" inputMode="numeric" autoComplete="off"
                                    value={timeText} placeholder={TEXT.timePlaceholder} maxLength={5}
                                    onChange={event => onTimeChange(event.target.value)}
                                    onKeyDown={event => {
                                        // Enter подтверждает время и закрывает календарь, а не отправляет форму
                                        if (event.key === 'Enter') { event.preventDefault(); close(true); }
                                    }} />
                            </label>
                            <button type="button" className="dtf-done" onClick={() => close(true)}>{TEXT.done}</button>
                        </div>
                    )}
                </div>
            )}
        </div>
    );
}
