import { render, screen } from '@testing-library/react';
import { it, expect } from 'vitest';
import { ForumText } from './ForumText';

it('renders markup as text and keeps line breaks', () => {
    const { container } = render(<ForumText text={'<img src=x onerror=alert(1)>\nвторая строка'} />);
    expect(container.querySelector('img')).toBeNull();
    expect(container.textContent).toBe('<img src=x onerror=alert(1)>\nвторая строка');
});

it('links only http(s) urls and keeps punctuation outside', () => {
    render(<ForumText text="Смотри https://example.com/docs?a=1, а javascript:alert(1) — нет." />);
    const link = screen.getByRole('link');
    expect(link).toHaveAttribute('href', 'https://example.com/docs?a=1');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer nofollow ugc');
    expect(link).toHaveAttribute('target', '_blank');
    expect(screen.getAllByRole('link')).toHaveLength(1);
});
