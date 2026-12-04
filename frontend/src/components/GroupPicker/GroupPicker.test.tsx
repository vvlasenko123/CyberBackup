import { useState } from 'react';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import GroupPicker, { type GroupPickerOption } from './GroupPicker';

const groups: GroupPickerOption[] = [
    { id: 'g1', name: 'РИ-101' }, { id: 'g2', name: 'РИ-102' }, { id: 'g3', name: 'БИБ-01' },
];

function Controlled({ initial = [], withAll = true, onEscapeOutside, onSubmit }: {
    initial?: string[]; withAll?: boolean; onEscapeOutside?: () => void; onSubmit?: () => void;
}) {
    const [selected, setSelected] = useState<string[]>(initial);
    return <form onSubmit={event => { event.preventDefault(); onSubmit?.(); }}
        onKeyDown={event => { if (event.key === 'Escape') onEscapeOutside?.(); }}>
        <span id="label">Группы</span>
        <GroupPicker label="Группы" labelledBy="label" options={groups} selected={selected} onChange={setSelected}
            allOption={withAll ? { label: 'Все группы', selected: selected.length === 0, onSelect: () => setSelected([]) } : undefined} />
        <output aria-label="Выбор">{selected.join(',')}</output>
        <button type="button">Дальше</button>
    </form>;
}

const toggle = () => screen.getByRole('button', { name: /^Группы/ });
const chosen = () => screen.getByRole('status', { name: 'Выбор' }).textContent;

describe('GroupPicker', () => {
    it('opens a list with search, marks several groups and shows them as chips', async () => {
        render(<Controlled />);
        const user = userEvent.setup();
        expect(toggle()).toHaveAccessibleName('Группы Все группы');
        await user.click(toggle());
        expect(toggle()).toHaveAttribute('aria-expanded', 'true');
        const list = screen.getByRole('listbox', { name: 'Группы' });
        expect(within(list).getByRole('option', { name: 'Все группы' })).toHaveAttribute('aria-selected', 'true');
        expect(screen.getByRole('combobox', { name: 'Поиск группы' })).toHaveFocus();
        await user.click(within(list).getByRole('option', { name: 'РИ-101' }));
        await user.click(within(list).getByRole('option', { name: 'БИБ-01' }));
        expect(chosen()).toBe('g1,g3');
        expect(within(list).getByRole('option', { name: 'Все группы' })).toHaveAttribute('aria-selected', 'false');
        expect(screen.getByText('Выбрано: 2')).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Готово' }));
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
        expect(toggle()).toHaveFocus();
        const chips = screen.getByRole('list', { name: 'Группы' });
        expect(within(chips).getAllByRole('listitem').map(item => item.textContent)).toEqual(['РИ-101', 'БИБ-01']);
        await user.click(screen.getByRole('button', { name: 'Убрать группу РИ-101' }));
        expect(chosen()).toBe('g3');
    });

    it('filters by the search text and says when nothing is found', async () => {
        render(<Controlled />);
        const user = userEvent.setup();
        await user.click(toggle());
        await user.keyboard('биб');
        const list = screen.getByRole('listbox');
        expect(within(list).getAllByRole('option').map(option => option.textContent)).toEqual(['БИБ-01']);
        await user.keyboard('{Enter}');
        expect(chosen()).toBe('g3');
        await user.clear(screen.getByRole('combobox', { name: 'Поиск группы' }));
        await user.keyboard('zzz');
        expect(screen.getByText('Ничего не найдено')).toBeInTheDocument();
    });

    it('works from the keyboard: arrows move, Enter marks without submitting the form, Escape closes only the list', async () => {
        const outside = vi.fn();
        const submit = vi.fn();
        render(<Controlled initial={['g2']} onEscapeOutside={outside} onSubmit={submit} />);
        const user = userEvent.setup();
        await user.click(screen.getByRole('button', { name: 'Дальше' }));
        await user.tab({ shift: true });
        expect(toggle()).toHaveFocus();
        await user.keyboard('{ArrowDown}');
        const search = screen.getByRole('combobox', { name: 'Поиск группы' });
        expect(search).toHaveFocus();
        const activeName = () => document.getElementById(search.getAttribute('aria-activedescendant') ?? '')?.textContent;
        expect(activeName()).toBe('Все группы');
        await user.keyboard('{ArrowDown}{ArrowDown}{ArrowDown}{ArrowDown}');
        expect(activeName()).toBe('БИБ-01');
        await user.keyboard('{ArrowUp}{Enter}');
        expect(chosen()).toBe('');
        await user.keyboard('{ArrowUp}{Enter}');
        expect(chosen()).toBe('g1');
        expect(submit).not.toHaveBeenCalled();
        await user.keyboard('{ArrowUp}{Enter}');
        expect(chosen()).toBe('');
        await user.keyboard('{Escape}');
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
        expect(toggle()).toHaveFocus();
        expect(outside).not.toHaveBeenCalled();
    });

    it('closes on a click outside and when focus leaves with Tab', async () => {
        render(<Controlled />);
        const user = userEvent.setup();
        await user.click(toggle());
        await user.click(document.body);
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
        await user.click(toggle());
        await user.tab();
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
    });

    it('does not open when disabled and never touches the clipboard', async () => {
        const { rerender } = render(<GroupPicker label="Группы" options={groups} selected={['g1']} onChange={vi.fn()} disabled />);
        const user = userEvent.setup();
        // user-event подменяет буфер обмена своим — следим за ним
        const writeText = vi.spyOn(navigator.clipboard, 'writeText');
        await user.click(screen.getByRole('button', { name: 'Группы: РИ-101' }));
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
        rerender(<GroupPicker label="Группы" options={groups} selected={['g1']} onChange={vi.fn()} />);
        await user.click(within(screen.getByRole('list', { name: 'Группы' })).getByText('РИ-101'));
        expect(screen.getByRole('listbox')).toBeInTheDocument();
        await user.click(screen.getByRole('option', { name: 'РИ-102' }));
        expect(writeText).not.toHaveBeenCalled();
    });
});
