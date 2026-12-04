import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { MobileActionBar, MobileBackBar } from './MobileUi';
import { stubVisualViewport } from '../../test/helpers/viewport';

describe('MobileUi (CB-23)', () => {
    it('names the back button after the section it returns to', async () => {
        const onBack = vi.fn();
        render(<MobileBackBar label="Лабораторные" onBack={onBack} />);
        await userEvent.setup().click(screen.getByRole('button', { name: 'Назад: Лабораторные' }));
        expect(onBack).toHaveBeenCalledOnce();
    });

    it('pins the action, reserves space for it and hides it while the keyboard is open', () => {
        const viewport = stubVisualViewport(800);
        const { container } = render(<><input aria-label="Флаг" /><MobileActionBar note="Срок прошёл"><button>Загрузить отчёт</button></MobileActionBar></>);
        const bar = screen.getByTestId('mobile-action-bar');
        expect(bar).toHaveTextContent('Срок прошёл');
        expect(container.querySelector('.m-actionbar-spacer--tall')).not.toBeNull();
        expect(screen.getByRole('button', { name: 'Загрузить отчёт' })).toBeVisible();
        screen.getByLabelText('Флаг').focus();
        act(() => viewport.resize(420));
        expect(bar).not.toBeVisible();
    });
});
