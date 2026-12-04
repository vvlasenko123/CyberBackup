import { act, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { BottomNav } from './BottomNav';
import { renderPage } from '../../../test/render';
import { stubVisualViewport } from '../../../test/helpers/viewport';

const render = (path: string) => renderPage(<><BottomNav /><input aria-label="Поле" /></>, path);

describe('BottomNav (CB-23)', () => {
    it.each([
        ['/dashboard', 'Главная'],
        ['/labs', 'Лабораторные'],
        ['/labs/lab-1', 'Лабораторные'],
        ['/more', 'Ещё'],
        ['/statement', 'Ещё'],
        ['/questions/q-1', 'Ещё'],
    ])('marks the current section on %s', (path, current) => {
        render(path);
        const nav = screen.getByRole('navigation', { name: 'Основные разделы' });
        expect(nav).toBeVisible();
        expect(screen.getAllByRole('link').map(link => link.textContent)).toEqual(['Главная', 'Лабораторные', 'Ещё']);
        expect(screen.getByRole('link', { current: 'page' })).toHaveTextContent(current);
        expect(screen.getAllByRole('link').filter(link => link.hasAttribute('aria-current'))).toHaveLength(1);
    });

    it('navigates with one tap', async () => {
        render('/dashboard');
        await userEvent.setup().click(screen.getByRole('link', { name: 'Лабораторные' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs');
    });

    it('steps aside while the on-screen keyboard is open', async () => {
        const viewport = stubVisualViewport(800);
        render('/labs');
        const nav = screen.getByRole('navigation');
        screen.getByLabelText('Поле').focus();
        act(() => viewport.resize(450));
        expect(nav).not.toBeVisible();
        screen.getByLabelText('Поле').blur();
        act(() => viewport.resize(800));
        expect(nav).toBeVisible();
    });

    it('ignores a pinch zoom without a focused field', () => {
        const viewport = stubVisualViewport(800);
        render('/labs');
        act(() => viewport.resize(400));
        expect(screen.getByRole('navigation')).toBeVisible();
    });
});
