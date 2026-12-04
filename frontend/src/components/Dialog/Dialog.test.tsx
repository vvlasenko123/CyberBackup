import { useState } from 'react';
import { fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { Dialog } from './Dialog';

function Harness({ busy = false, onClose = vi.fn() }: { busy?: boolean; onClose?: () => void }) {
    const [open, setOpen] = useState(false);
    return <>
        <button type="button" onClick={() => setOpen(true)}>Открыть</button>
        {open && <Dialog title="Скопировать работу" description="Новый период" busy={busy}
            onClose={() => { onClose(); setOpen(false); }}
            footer={<><button type="button">Отмена</button><button type="button">Готово</button></>}>
            <input aria-label="Название" data-autofocus />
        </Dialog>}
    </>;
}

describe('Dialog', () => {
    it('labels itself, focuses the marked field and returns focus on close', async () => {
        const user = userEvent.setup();
        render(<Harness />);
        await user.click(screen.getByRole('button', { name: 'Открыть' }));
        const dialog = screen.getByRole('dialog', { name: 'Скопировать работу' });
        expect(dialog).toHaveAttribute('aria-modal', 'true');
        expect(dialog).toHaveAccessibleDescription('Новый период');
        expect(screen.getByLabelText('Название')).toHaveFocus();
        expect(document.body.style.overflow).toBe('hidden');
        await user.keyboard('{Escape}');
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Открыть' })).toHaveFocus();
        expect(document.body.style.overflow).toBe('');
    });

    it('keeps Tab inside the dialog', async () => {
        const user = userEvent.setup();
        render(<Harness />);
        await user.click(screen.getByRole('button', { name: 'Открыть' }));
        screen.getByRole('button', { name: 'Готово' }).focus();
        await user.tab();
        expect(screen.getByRole('button', { name: 'Закрыть' })).toHaveFocus();
        await user.tab({ shift: true });
        expect(screen.getByRole('button', { name: 'Готово' })).toHaveFocus();
    });

    it('closes on backdrop press but not on a press inside the panel', async () => {
        const onClose = vi.fn();
        const user = userEvent.setup();
        render(<Harness onClose={onClose} />);
        await user.click(screen.getByRole('button', { name: 'Открыть' }));
        fireEvent.mouseDown(screen.getByLabelText('Название'));
        expect(onClose).not.toHaveBeenCalled();
        fireEvent.mouseDown(screen.getByRole('dialog').parentElement!);
        expect(onClose).toHaveBeenCalledTimes(1);
    });

    it('stays open while busy', async () => {
        const onClose = vi.fn();
        const user = userEvent.setup();
        render(<Harness busy onClose={onClose} />);
        await user.click(screen.getByRole('button', { name: 'Открыть' }));
        await user.keyboard('{Escape}');
        fireEvent.mouseDown(screen.getByRole('dialog').parentElement!);
        expect(screen.getByRole('button', { name: 'Закрыть' })).toBeDisabled();
        expect(screen.getByRole('dialog')).toHaveAttribute('aria-busy', 'true');
        expect(onClose).not.toHaveBeenCalled();
    });
});
