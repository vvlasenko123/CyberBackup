import { useState } from 'react';
import { fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import DateTimeField from './DateTimeField';
import { formatValue, maskDisplay, parseDisplay } from './dateTimeValue';

function Controlled({ initial = '', mode, clearable, onChange, onEscapeOutside }: {
    initial?: string; mode?: 'datetime' | 'date'; clearable?: boolean; onChange?: (value: string) => void; onEscapeOutside?: () => void;
}) {
    const [value, setValue] = useState(initial);
    return <div onKeyDown={event => { if (event.key === 'Escape') onEscapeOutside?.(); }}>
        <label htmlFor="when">Срок сдачи</label>
        <DateTimeField id="when" value={value} mode={mode} clearable={clearable} defaultTime="23:59"
            onChange={next => { setValue(next); onChange?.(next); }} />
        <output aria-label="Значение">{value}</output>
        <button type="button">Дальше</button>
    </div>;
}

const field = () => screen.getByRole('textbox', { name: 'Срок сдачи' });
const valueOf = () => screen.getByRole('status', { name: 'Значение' }).textContent;

describe('dateTimeValue', () => {
    it('formats, parses and masks values in the Russian way', () => {
        expect(formatValue('2026-12-04T16:40', 'datetime')).toBe('04.12.2026, 16:40');
        expect(formatValue('2026-12-04', 'date')).toBe('04.12.2026');
        expect(formatValue('garbage', 'datetime')).toBe('');
        expect(parseDisplay('4.12.2026, 9:05', 'datetime', null)).toBe('2026-12-04T09:05');
        expect(parseDisplay('04.12.2026', 'datetime', null)).toBeNull();
        expect(parseDisplay('04.12.2026', 'datetime', '23:59')).toBe('2026-12-04T23:59');
        expect(parseDisplay('31.02.2026', 'date', null)).toBeNull();
        expect(parseDisplay('04.12.2026, 24:00', 'datetime', null)).toBeNull();
        expect(parseDisplay('  ', 'date', null)).toBe('');
        expect(maskDisplay('0', '04', 'datetime')).toBe('04.');
        expect(maskDisplay('', '1.', 'date')).toBe('01.');
        expect(maskDisplay('04.12.', '04.12.2026', 'datetime')).toBe('04.12.2026, ');
        expect(maskDisplay('04.12.2026, 16', '04.12.2026, 164', 'datetime')).toBe('04.12.2026, 16:4');
        expect(maskDisplay('04.12.', '04.1', 'datetime')).toBe('04.1');
    });
});

describe('DateTimeField', () => {
    it('shows the value as «ДД.ММ.ГГГГ, ЧЧ:ММ» and accepts typed text only when it is a full date and time', async () => {
        const onChange = vi.fn();
        render(<Controlled initial="2026-12-04T16:40" onChange={onChange} />);
        expect(field()).toHaveValue('04.12.2026, 16:40');
        const user = userEvent.setup();
        await user.clear(field());
        expect(onChange).toHaveBeenLastCalledWith('');
        await user.type(field(), '20122026');
        expect(field()).toHaveValue('20.12.2026, ');
        expect(valueOf()).toBe('');
        await user.type(field(), '1805');
        expect(field()).toHaveValue('20.12.2026, 18:05');
        expect(valueOf()).toBe('2026-12-20T18:05');
    });

    it('returns an unfinished text to the last valid value on leaving the field', async () => {
        render(<Controlled initial="2026-12-04T16:40" />);
        const user = userEvent.setup();
        await user.click(field());
        await user.keyboard('{Escape}');
        fireEvent.change(field(), { target: { value: '33.33' } });
        await user.click(screen.getByRole('button', { name: 'Дальше' }));
        expect(field()).toHaveValue('04.12.2026, 16:40');
        expect(valueOf()).toBe('2026-12-04T16:40');
    });

    it('opens the calendar on click, picks a day with the default time and sets the time', async () => {
        render(<Controlled />);
        const user = userEvent.setup();
        await user.click(field());
        const dialog = screen.getByRole('dialog', { name: 'Выбор даты и времени' });
        // Неделя с понедельника, подписи по-русски
        expect(dialog.querySelector('.rdp-weekday')).toHaveTextContent(/пн/i);
        await user.click(within(dialog).getByRole('button', { name: 'Следующий месяц' }));
        const next = new Date(new Date().getFullYear(), new Date().getMonth() + 1, 15);
        await user.click(within(dialog).getByText('15', { selector: 'button' }));
        const day = `${next.getFullYear()}-${String(next.getMonth() + 1).padStart(2, '0')}-15`;
        expect(valueOf()).toBe(`${day}T23:59`);
        const time = within(dialog).getByRole('textbox', { name: 'Время' });
        expect(time).toHaveValue('23:59');
        await user.clear(time);
        await user.type(time, '0930');
        expect(valueOf()).toBe(`${day}T09:30`);
        await user.type(time, '{Enter}');
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
        expect(field()).toHaveFocus();
        expect(field()).toHaveValue(`15.${String(next.getMonth() + 1).padStart(2, '0')}.${next.getFullYear()}, 09:30`);
    });

    it('opens from the keyboard into the calendar and Escape closes only the calendar', async () => {
        const outside = vi.fn();
        render(<Controlled initial="2026-12-04T16:40" onEscapeOutside={outside} />);
        const user = userEvent.setup();
        await user.click(screen.getByRole('button', { name: 'Дальше' }));
        await user.tab({ shift: true });
        await user.tab({ shift: true });
        expect(field()).toHaveFocus();
        await user.keyboard('{ArrowDown}');
        expect(screen.getByRole('dialog')).toBeInTheDocument();
        expect(document.activeElement).toHaveAttribute('aria-label', expect.stringContaining('4 декабря'));
        await user.keyboard('{ArrowRight}{Enter}');
        expect(valueOf()).toBe('2026-12-05T16:40');
        await user.keyboard('{Escape}');
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
        expect(field()).toHaveFocus();
        expect(outside).not.toHaveBeenCalled();
        await user.keyboard('{Escape}');
        expect(outside).toHaveBeenCalledTimes(1);
    });

    it('closes on a click outside and toggles with the calendar button', async () => {
        render(<Controlled />);
        const user = userEvent.setup();
        const toggle = screen.getByRole('button', { name: 'Выбрать дату и время' });
        await user.click(toggle);
        expect(toggle).toHaveAttribute('aria-expanded', 'true');
        await user.click(document.body);
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
        await user.click(toggle);
        await user.click(toggle);
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });

    it('works as a date-only field and clears an optional value', async () => {
        render(<Controlled initial="2026-11-01" mode="date" clearable />);
        expect(field()).toHaveValue('01.11.2026');
        const user = userEvent.setup();
        await user.click(field());
        const dialog = screen.getByRole('dialog', { name: 'Выбор даты' });
        expect(within(dialog).queryByRole('textbox', { name: 'Время' })).not.toBeInTheDocument();
        await user.click(within(dialog).getByText('20', { selector: 'button' }));
        expect(valueOf()).toBe('2026-11-20');
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
        fireEvent.change(field(), { target: { value: '3.12.2026' } });
        expect(field()).toHaveValue('03.12.2026');
        expect(valueOf()).toBe('2026-12-03');
        await user.click(screen.getByRole('button', { name: 'Очистить' }));
        expect(valueOf()).toBe('');
        expect(field()).toHaveValue('');
        expect(screen.queryByRole('button', { name: 'Очистить' })).not.toBeInTheDocument();
    });
});
