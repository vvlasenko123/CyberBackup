import { describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { ErrorBanner } from './ErrorBanner';

describe('ErrorBanner', () => {
    it('renders nothing without an error', () => {
        const { container } = render(<ErrorBanner error={null} />);
        expect(container).toBeEmptyDOMElement();
    });

    it('announces the message with the trace id and runs retry', async () => {
        const retry = vi.fn();
        render(<ErrorBanner error={{ message: 'Не удалось загрузить', traceId: 'abc123' }} onRetry={retry} />);
        const alert = screen.getByRole('alert');
        expect(alert).toHaveTextContent('Не удалось загрузить');
        expect(alert).toHaveTextContent('Код обращения: abc123');
        await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
        expect(retry).toHaveBeenCalledOnce();
    });

    it('blocks the retry button while retrying and hides it without an action', () => {
        const { rerender } = render(<ErrorBanner error="Ошибка" onRetry={() => {}} retrying />);
        expect(screen.getByRole('button', { name: 'Повторяем…' })).toBeDisabled();
        rerender(<ErrorBanner error="Ошибка" />);
        expect(screen.queryByRole('button')).not.toBeInTheDocument();
    });
});
