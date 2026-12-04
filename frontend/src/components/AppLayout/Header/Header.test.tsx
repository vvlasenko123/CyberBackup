import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { expect, it } from 'vitest';
import { Header } from './Header';

const renderAt = (path: string) => render(<MemoryRouter initialEntries={[path]}>
    <Header role="teacher" onRoleChange={() => { }} />
</MemoryRouter>);

it('names the report review screen instead of the generic product title', () => {
    renderAt('/teacher/reports/r1');
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Проверка отчёта');
});

it('keeps the menu section title elsewhere', () => {
    renderAt('/labs/lab-1');
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Лабораторные');
});
