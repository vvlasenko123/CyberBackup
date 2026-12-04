import { afterEach, describe, expect, it } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { ConnectionToast } from './ConnectionToast';
import { reportConnection } from '../../utils/apiError';

afterEach(() => reportConnection('restored'));

describe('ConnectionToast', () => {
    it('appears on connection loss and hides after recovery', () => {
        render(<ConnectionToast />);
        expect(screen.queryByRole('status')).not.toBeInTheDocument();
        act(() => reportConnection('lost'));
        expect(screen.getByRole('status')).toHaveTextContent('Нет связи с сервером');
        act(() => reportConnection('restored'));
        expect(screen.queryByRole('status')).not.toBeInTheDocument();
    });

    it('explains a slow server and can be dismissed', async () => {
        render(<ConnectionToast />);
        act(() => reportConnection('slow'));
        expect(screen.getByRole('status')).toHaveTextContent('Сервер отвечает медленно');
        await userEvent.setup().click(screen.getByRole('button', { name: 'Скрыть сообщение о связи' }));
        expect(screen.queryByRole('status')).not.toBeInTheDocument();
    });

    it('follows the browser online and offline events', () => {
        render(<ConnectionToast />);
        act(() => { window.dispatchEvent(new Event('offline')); });
        expect(screen.getByRole('status')).toBeInTheDocument();
        act(() => { window.dispatchEvent(new Event('online')); });
        expect(screen.queryByRole('status')).not.toBeInTheDocument();
    });
});
