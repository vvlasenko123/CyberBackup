import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { setSession } from '../test/helpers/session';
import { ForumCreateSkeleton, ForumListSkeleton } from '../pages/ForumPage/ForumParts';
import ProfilePageFallback from '../pages/ProfilePage/ProfilePageFallback';
import {
    CalendarFallback, ProgressFallback, QuestionDetailFallback, QuestionFormFallback, QuestionsFallback, StatementFallback,
} from './RouteFallbacks';

// Заглушка ленивого чанка — тот же скелетон, что страница показывает при загрузке данных:
// проверяем, что она объявляет загрузку и собрана из разметки итогового экрана.
describe('route fallbacks', () => {
    it('progress: KPI tiles, overall card, lab rows and ranking rows of the real page', () => {
        const { container } = render(<ProgressFallback />);
        expect(screen.getByRole('status', { name: 'Загрузка общего прогресса' })).toHaveAttribute('aria-busy', 'true');
        expect(container.querySelectorAll('.prog-stats .prog-stat-card')).toHaveLength(3);
        expect(container.querySelectorAll('.prog-lab-item')).toHaveLength(5);
        expect(container.querySelectorAll('.prog-leader-item')).toHaveLength(5);
    });

    it('statement for a student: the admission panel with steps and tiles, then the laboratory table', () => {
        setSession('student');
        const { container } = render(<StatementFallback />);
        expect(screen.getByRole('status', { name: 'Загрузка ведомости' })).toHaveAttribute('aria-busy', 'true');
        expect(container.querySelectorAll('.stmt-hero .stmt-step')).toHaveLength(3);
        expect(container.querySelectorAll('.stmt-hero .stmt-hero__stat')).toHaveLength(2);
        expect(container.querySelectorAll('.stmt-table th')).toHaveLength(3);
    });

    it('statement for a teacher: the toolbar shape without actions and the student × work matrix', () => {
        setSession('teacher');
        const { container } = render(<StatementFallback />);
        expect(screen.getByRole('status', { name: 'Загрузка ведомости группы' })).toHaveAttribute('aria-busy', 'true');
        expect(container.querySelector('.stmt-toolbar')).toHaveAttribute('aria-hidden', 'true');
        expect(screen.queryByRole('button')).not.toBeInTheDocument();
        // Студент, посещаемость, пять работ, баллы и допуск
        expect(container.querySelectorAll('.stmt-matrix thead th')).toHaveLength(9);
    });

    it('calendar on a computer: real header and legend, six weeks of the current month', () => {
        setSession('teacher');
        const { container } = render(<CalendarFallback />);
        expect(screen.getByRole('heading', { name: 'Расписание' })).toBeInTheDocument();
        expect(screen.getByText('Экзамен')).toBeInTheDocument();
        expect(screen.queryByRole('button')).not.toBeInTheDocument();
        expect(screen.getByRole('status', { name: 'Загрузка расписания' })).toHaveAttribute('aria-busy', 'true');
        expect(container.querySelectorAll('.cal-skeleton__cell')).toHaveLength(42);
        expect(container.querySelectorAll('.cal-skeleton__weekdays span')).toHaveLength(7);
    });

    it('calendar on a phone: the stacked months of the mobile calendar', () => {
        vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: true, addEventListener: vi.fn(), removeEventListener: vi.fn() })));
        setSession('student');
        const { container } = render(<CalendarFallback />);
        expect(container.querySelector('.cal-page--mobile')).toBeInTheDocument();
        expect(container.querySelectorAll('.mobile-calendar__skeleton-month')).toHaveLength(3);
        expect(container.querySelector('.cal-page__add-btn')).not.toBeInTheDocument();
    });

    it('questions: student header button shape or teacher filters, then cards', () => {
        setSession('student');
        const { container, unmount } = render(<QuestionsFallback />);
        expect(container.querySelector('.qst-header[aria-hidden="true"] .qst-new-btn')).toHaveTextContent('Задать вопрос');
        expect(screen.getByRole('status', { name: 'Загрузка вопросов' })).toHaveAttribute('aria-busy', 'true');
        unmount();
        setSession('teacher');
        const teacher = render(<QuestionsFallback />);
        expect(teacher.container.querySelectorAll('.qst-filters[aria-hidden="true"] .qst-control--skeleton')).toHaveLength(3);
        expect(teacher.container.querySelectorAll('.qst-card__desc')).toHaveLength(5);
    });

    it('question detail and new question: a working back button and the page skeleton', () => {
        const detail = render(<MemoryRouter><QuestionDetailFallback /></MemoryRouter>);
        expect(screen.getByRole('button', { name: 'Назад к вопросам' })).toBeEnabled();
        expect(screen.getByRole('status', { name: 'Загрузка вопроса' })).toHaveAttribute('aria-busy', 'true');
        detail.unmount();
        const form = render(<MemoryRouter><QuestionFormFallback /></MemoryRouter>);
        expect(screen.getByRole('status', { name: 'Загрузка формы' })).toHaveAttribute('aria-busy', 'true');
        expect(form.container.querySelectorAll('.qst-form-field')).toHaveLength(3);
        expect(screen.getAllByRole('button')).toHaveLength(1);
    });

    it('forum list and new topic: header, toolbar and form fields without actions', () => {
        const list = render(<div className="forum-page"><ForumListSkeleton /></div>);
        expect(list.container.querySelector('.forum-head[aria-hidden="true"]')).toHaveTextContent('Новая тема');
        expect(list.container.querySelectorAll('.forum-toolbar .forum-chip')).toHaveLength(4);
        expect(screen.getByRole('status', { name: 'Загружаем темы' })).toHaveAttribute('aria-busy', 'true');
        expect(screen.queryByRole('button')).not.toBeInTheDocument();
        list.unmount();
        const form = render(<MemoryRouter><ForumCreateSkeleton /></MemoryRouter>);
        expect(screen.getByRole('link', { name: /Ко всем темам/ })).toHaveAttribute('href', '/forum');
        expect(screen.getByRole('status', { name: 'Загружаем форму' })).toHaveAttribute('aria-busy', 'true');
        expect(form.container.querySelectorAll('.forum-field')).toHaveLength(3);
    });

    it('profile: the first frame of the page with the name from the session and a disabled edit button', () => {
        setSession('student');
        const { container } = render(<ProfilePageFallback />);
        expect(screen.getByRole('heading', { name: 'Test User' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Редактировать' })).toBeDisabled();
        expect(screen.getByRole('status', { name: 'Загрузка статистики' })).toHaveAttribute('aria-busy', 'true');
        expect(screen.getByRole('status', { name: 'Загрузка контактов' }).querySelectorAll('.profile-contacts .skeleton')).toHaveLength(3);
        expect(container.querySelectorAll('.profile-main > .profile-card')).toHaveLength(3);
    });
});
