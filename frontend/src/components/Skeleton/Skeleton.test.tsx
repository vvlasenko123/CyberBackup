import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { ListSkeleton, Skeleton, SkeletonRegion } from './Skeleton';

// Vitest не обрабатывает CSS (даже ?raw), поэтому стили читаются с диска
const css = readFileSync(resolve(process.cwd(), 'src/components/Skeleton/Skeleton.css'), 'utf8');

// Правило CSS целиком: от селектора до закрывающей скобки первого уровня
function rule(source: string, selector: string) {
    const start = source.indexOf(`${selector} {`);
    expect(start, `правило ${selector}`).toBeGreaterThanOrEqual(0);
    return source.slice(start, source.indexOf('}', start) + 1);
}

function mediaBlock(source: string, query: string) {
    const start = source.indexOf(`@media ${query}`);
    expect(start, `блок @media ${query}`).toBeGreaterThanOrEqual(0);
    let depth = 0;
    for (let i = source.indexOf('{', start); i < source.length; i++) {
        if (source[i] === '{') depth++;
        if (source[i] === '}' && --depth === 0) return source.slice(start, i + 1);
    }
    throw new Error(`незакрытый блок @media ${query}`);
}

describe('Skeleton', () => {
    it('keeps its public API: decorative span with size and extra class', () => {
        const { container } = render(<Skeleton width={120} height={24} className="avatar" />);
        const bone = container.querySelector('span.skeleton.avatar');
        expect(bone).toHaveAttribute('aria-hidden', 'true');
        expect(bone).toHaveStyle({ width: '120px', height: '24px' });
    });

    it('announces loading once through the region, not through every bone', () => {
        render(<SkeletonRegion label="Загрузка списка"><Skeleton /><Skeleton /></SkeletonRegion>);
        const region = screen.getByRole('status', { name: 'Загрузка списка' });
        expect(region).toHaveAttribute('aria-busy', 'true');
        expect(region.querySelectorAll('.skeleton')).toHaveLength(2);
    });

    it('renders list placeholders in the requested layout', () => {
        const { container } = render(<ListSkeleton rows={3} variant="row" />);
        expect(container.querySelectorAll('.skeleton-list-item--row')).toHaveLength(3);
    });
});

describe('Skeleton styles', () => {
    it('animates a shimmer by transform on a pseudo-element instead of pulsing opacity', () => {
        expect(css).not.toMatch(/skeleton-pulse/);
        const shimmer = rule(css, '.skeleton::after');
        expect(shimmer).toMatch(/linear-gradient\(/);
        expect(shimmer).toMatch(/animation:\s*skeleton-shimmer/);
        expect(css).toMatch(/@keyframes skeleton-shimmer\s*{[^}]*transform:\s*translateX\(100%\)/);
        // Блик не выходит за форму заглушки
        expect(rule(css, '.skeleton')).toMatch(/overflow:\s*hidden/);
    });

    it('turns the shimmer off for prefers-reduced-motion and keeps a static placeholder', () => {
        const reduced = mediaBlock(css, '(prefers-reduced-motion: reduce)');
        expect(reduced).toMatch(/\.skeleton::after\s*{[^}]*animation:\s*none/);
        expect(reduced).not.toMatch(/\.skeleton\s*{[^}]*display:\s*none/);
    });

    it('uses theme tokens for the dark surfaces', () => {
        expect(css).toMatch(/--skeleton-base:/);
        expect(css).toMatch(/--skeleton-highlight:/);
        expect(rule(css, '.skeleton')).toMatch(/background:\s*var\(--skeleton-base\)/);
    });
});
