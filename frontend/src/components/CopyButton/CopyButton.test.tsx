import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it, vi } from 'vitest';
import CopyButton from './CopyButton';
import { COPY_TEXT } from './copyText';
import { readFileSync } from 'node:fs';
import path from 'node:path';

it('copies the value and announces success', async () => {
    const user = userEvent.setup();
    const writeText = vi.spyOn(navigator.clipboard, 'writeText').mockResolvedValue();
    render(<CopyButton value="abc123" label="ключ стенда" />);

    await user.click(screen.getByRole('button', { name: 'Скопировать ключ стенда' }));

    expect(writeText).toHaveBeenCalledWith('abc123');
    expect(screen.getByRole('button')).toHaveTextContent(COPY_TEXT.copied);
    expect(screen.getByRole('status')).toHaveTextContent('ключ стенда: скопировано');
});

it('explains how to copy manually when the clipboard is unavailable', async () => {
    const user = userEvent.setup();
    vi.spyOn(navigator.clipboard, 'writeText').mockRejectedValue(new Error('denied'));
    render(<CopyButton value="abc123" label="секрет" />);

    await user.click(screen.getByRole('button', { name: 'Скопировать секрет' }));

    expect(await screen.findByText(COPY_TEXT.failed)).toBeInTheDocument();
    expect(screen.getByRole('button')).toHaveTextContent(COPY_TEXT.idle);
});

it('keeps the hidden status inside the button box, so it cannot stretch the page on phones', () => {
    // CB-4: без позиционированного предка скрытый статус вставал по координатам документа, и карточка работы
    // на iPhone и Pixel прокручивалась дальше экрана на пустое серое поле
    const copyButtonCss = readFileSync(path.join(import.meta.dirname, 'CopyButton.css'), 'utf8');
    const rule = (selector: string) => new RegExp(`${selector.replace('.', '\\.')}\\s*\\{[^}]*\\}`).exec(copyButtonCss)?.[0] ?? '';
    expect(rule('.copy-button')).toMatch(/position:\s*relative/);
    expect(rule('.copy-button-sr')).toMatch(/position:\s*absolute/);
});
