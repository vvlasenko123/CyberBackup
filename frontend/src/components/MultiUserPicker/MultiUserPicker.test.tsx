import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import MultiUserPicker from './MultiUserPicker';

const users = [
    { id: 'u1', fullName: 'Анна Иванова', email: 'anna@example.com' },
    { id: 'u2', fullName: 'Борис Петров', email: 'boris@example.com' },
];

const placeTrigger = (top: number) => vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect')
    .mockReturnValue({ top, bottom: top + 40, left: 0, right: 300, width: 300, height: 40, x: 0, y: top, toJSON: () => ({}) });

afterEach(() => vi.restoreAllMocks());

it('names the trigger, the panel and the filter and lets the keyboard pick people (UI-34)', async () => {
    const onAdd = vi.fn().mockResolvedValue(undefined);
    render(<MultiUserPicker users={users} onAdd={onAdd} triggerLabel="Выбрать студентов" />);
    const user = userEvent.setup();
    const trigger = screen.getByRole('button', { name: 'Выбрать студентов' });
    expect(trigger).toHaveAttribute('aria-expanded', 'false');

    await user.click(trigger);
    expect(trigger).toHaveAttribute('aria-expanded', 'true');
    const panel = screen.getByRole('group', { name: 'Выбрать студентов' });
    expect(trigger).toHaveAttribute('aria-controls', panel.id);
    expect(within(panel).getByRole('searchbox', { name: 'Фильтр по имени или почте' })).toHaveFocus();

    const anna = within(panel).getByRole('checkbox', { name: /Анна Иванова/ });
    anna.focus();
    await user.keyboard(' ');
    expect(anna).toHaveAttribute('aria-checked', 'true');
    // Выбор виден и в имени кнопки: видимый текст «Выбрано: 1» входит в доступное имя
    expect(trigger).toHaveAccessibleName('Выбрать студентов, выбрано: 1');

    await user.keyboard('{Escape}');
    expect(screen.queryByRole('group', { name: 'Выбрать студентов' })).not.toBeInTheDocument();
    expect(trigger).toHaveFocus();

    await user.click(trigger);
    await user.click(screen.getByRole('button', { name: 'Добавить выбранных (1)' }));
    expect(onAdd).toHaveBeenCalledWith(['u1']);
});

it('opens above the field and fits the window when there is little room below', async () => {
    placeTrigger(window.innerHeight - 80);
    render(<MultiUserPicker users={users} onAdd={vi.fn()} triggerLabel="Выбрать преподавателей" />);
    await userEvent.setup().click(screen.getByRole('button', { name: 'Выбрать преподавателей' }));
    const panel = screen.getByRole('group', { name: 'Выбрать преподавателей' });
    expect(panel).toHaveClass('mup-panel--up');
    expect(parseInt(panel.style.maxHeight, 10)).toBeLessThanOrEqual(window.innerHeight - 80 - 18);
    // Кнопка добавления — часть панели и не уезжает за край
    expect(within(panel).getByRole('button', { name: 'Добавить выбранных' })).toBeDisabled();
});

it('opens below and limits its height by the space left in the window', async () => {
    placeTrigger(100);
    render(<MultiUserPicker users={users} onAdd={vi.fn()} aria-label="Выбрать участников группы" triggerLabel="Выбрать" />);
    await userEvent.setup().click(screen.getByRole('button', { name: 'Выбрать участников группы' }));
    const panel = screen.getByRole('group', { name: 'Выбрать участников группы' });
    expect(panel).not.toHaveClass('mup-panel--up');
    expect(parseInt(panel.style.maxHeight, 10)).toBeLessThanOrEqual(window.innerHeight - 140 - 18);
});
