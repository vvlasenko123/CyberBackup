import { useState } from 'react';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import CustomSelect, { type SelectOption } from './CustomSelect';

const options = [{ value: 'one', label: 'Первый' }, { value: 'two', label: 'Второй', group: 'Группа' }];
const many: SelectOption[] = [
    { value: '', label: 'Без группы' },
    { value: 'a', label: 'Альфа' },
    { value: 'b', label: 'Бета' },
    { value: 'b2', label: 'Бизнес' },
    { value: 'g', label: 'Гамма', group: 'Группы' },
    { value: 'new', label: '+ Создать', isAction: true },
];

function ControlledSelect({ items = options, onChange }: { items?: SelectOption[]; onChange?: (value: string) => void }) {
    const [value, setValue] = useState('');
    return <>
        <span id="field-label">Группа студента</span>
        <CustomSelect value={value} onChange={v => { setValue(v); onChange?.(v); }} options={items}
            placeholder="Выберите" aria-labelledby="field-label" />
        <button type="button">Дальше</button>
    </>;
}

const combobox = () => screen.getByRole('combobox');
const activeOption = () => {
    const id = combobox().getAttribute('aria-activedescendant');
    return id ? document.getElementById(id) : null;
};

describe('CustomSelect', () => {
    it('selects an option with the mouse and closes the list', async () => {
        render(<ControlledSelect />);
        const user = userEvent.setup();
        await user.click(screen.getByRole('combobox', { name: 'Группа студента Выберите' }));
        expect(screen.getByRole('group', { name: 'Группа' })).toBeInTheDocument();
        await user.click(screen.getByRole('option', { name: 'Второй' }));
        expect(combobox()).toHaveAccessibleName('Группа студента Второй');
        expect(combobox()).toHaveAttribute('aria-expanded', 'false');
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
    });

    it('closes on an outside click', async () => {
        render(<ControlledSelect />);
        const user = userEvent.setup();
        await user.click(combobox());
        expect(screen.getByRole('listbox')).toBeInTheDocument();
        await user.click(document.body);
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
    });

    it('does not open when disabled', async () => {
        const onChange = vi.fn();
        render(<CustomSelect value="" onChange={onChange} options={options} disabled />);
        const user = userEvent.setup();
        await user.click(combobox());
        await user.keyboard('{ArrowDown}{Enter}');
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
        expect(onChange).not.toHaveBeenCalled();
    });

    it('names itself by its value when no label is given and announces loading', () => {
        const { rerender } = render(<CustomSelect value="one" onChange={vi.fn()} options={options} />);
        expect(combobox()).toHaveAccessibleName('Первый');
        rerender(<CustomSelect value="one" onChange={vi.fn()} options={options} loading />);
        expect(combobox()).toHaveAccessibleName('Загрузка вариантов');
        expect(combobox()).toHaveAttribute('aria-busy', 'true');
    });
});

describe('CustomSelect keyboard', () => {
    it('opens with ArrowDown, moves with arrows, Home and End, and selects with Enter', async () => {
        const onChange = vi.fn();
        render(<ControlledSelect items={many} onChange={onChange} />);
        const user = userEvent.setup();
        await user.tab();
        expect(combobox()).toHaveFocus();

        await user.keyboard('{ArrowDown}');
        expect(combobox()).toHaveAttribute('aria-expanded', 'true');
        expect(combobox()).toHaveAttribute('aria-controls', screen.getByRole('listbox').id);
        // Пустое значение выбрано — активен его вариант
        expect(activeOption()).toHaveTextContent('Без группы');
        expect(screen.getByRole('option', { name: 'Без группы' })).toHaveAttribute('aria-selected', 'true');

        await user.keyboard('{ArrowDown}{ArrowDown}');
        expect(activeOption()).toHaveTextContent('Бета');
        await user.keyboard('{ArrowUp}');
        expect(activeOption()).toHaveTextContent('Альфа');
        await user.keyboard('{End}');
        expect(activeOption()).toHaveTextContent('Гамма');
        await user.keyboard('{ArrowDown}');
        expect(activeOption()).toHaveTextContent('Гамма');
        await user.keyboard('{Home}');
        expect(activeOption()).toHaveTextContent('Без группы');
        await user.keyboard('{ArrowDown}{Enter}');

        expect(onChange).toHaveBeenLastCalledWith('a');
        expect(combobox()).toHaveAttribute('aria-expanded', 'false');
        expect(combobox()).not.toHaveAttribute('aria-activedescendant');
        expect(combobox()).toHaveFocus();
    });

    it('opens with Space and Enter at the selected option and selects with Space', async () => {
        const onChange = vi.fn();
        render(<CustomSelect value="b" onChange={onChange} options={many} />);
        const user = userEvent.setup();
        await user.tab();
        await user.keyboard(' ');
        expect(activeOption()).toHaveTextContent('Бета');
        await user.keyboard('{ArrowDown} ');
        expect(onChange).toHaveBeenCalledWith('b2');
        await user.keyboard('{Enter}');
        expect(screen.getByRole('listbox')).toBeInTheDocument();
    });

    it('moves into groups in visual order', async () => {
        render(<ControlledSelect items={many} />);
        const user = userEvent.setup();
        await user.tab();
        await user.keyboard('{End}{ArrowUp}');
        // Варианты без группы (и действие «+ Создать») показаны выше групп — стрелки идут в том же порядке
        expect(activeOption()).toHaveTextContent('+ Создать');
        expect(screen.getByRole('group', { name: 'Группы' })).toContainElement(screen.getByRole('option', { name: 'Гамма' }));
    });

    it('closes with Escape without changing the value and keeps focus', async () => {
        const onChange = vi.fn();
        const onOuterKeyDown = vi.fn();
        render(<div onKeyDown={e => onOuterKeyDown(e.key)}>
            <CustomSelect value="a" onChange={onChange} options={many} />
        </div>);
        const user = userEvent.setup();
        await user.tab();
        await user.keyboard('{ArrowDown}{ArrowDown}{Escape}');
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
        expect(onChange).not.toHaveBeenCalled();
        expect(combobox()).toHaveFocus();
        // Escape не всплывает до диалога, в котором стоит список
        expect(onOuterKeyDown).not.toHaveBeenCalledWith('Escape');
    });

    it('jumps to options by typed letters and cycles on a repeated letter', async () => {
        const onChange = vi.fn();
        render(<ControlledSelect items={many} onChange={onChange} />);
        const user = userEvent.setup();
        await user.tab();
        await user.keyboard('б');
        expect(combobox()).toHaveAttribute('aria-expanded', 'true');
        expect(activeOption()).toHaveTextContent('Бета');
        await user.keyboard('б');
        expect(activeOption()).toHaveTextContent('Бизнес');
        await user.keyboard('г');
        expect(activeOption()).toHaveTextContent('Гамма');
        await user.keyboard('{Enter}');
        expect(onChange).toHaveBeenLastCalledWith('g');
    });

    it('closes when focus leaves with Tab', async () => {
        render(<ControlledSelect items={many} />);
        const user = userEvent.setup();
        await user.tab();
        await user.keyboard('{ArrowDown}');
        await user.tab();
        expect(screen.getByRole('button', { name: 'Дальше' })).toHaveFocus();
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
    });
});
