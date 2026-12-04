import type { IconName } from '../../Icon';
import type { UserRole } from '../../../utils/types';

export type NavItem = {
    id: string;
    label: string;
    icon: IconName;
    path: string;
};

export const navigationByRole: Record<UserRole, NavItem[]> = {
    student: [
        { id: 'dashboard', label: 'Главная', icon: 'home', path: '/dashboard' },
        { id: 'labs', label: 'Лабораторные', icon: 'lightbulb', path: '/labs' },
        { id: 'progress', label: 'Мой прогресс', icon: 'trending', path: '/progress' },
        { id: 'statement', label: 'Ведомость', icon: 'table', path: '/statement' },
        { id: 'questions', label: 'Вопросы', icon: 'messageSquare', path: '/questions' },
        { id: 'forum', label: 'Форум', icon: 'forum', path: '/forum' },
        { id: 'calendar', label: 'Календарь', icon: 'calendar', path: '/calendar' },
        { id: 'profile', label: 'Профиль', icon: 'user', path: '/profile' },
    ],

    teacher: [
        { id: 'dashboard', label: 'Главная', icon: 'home', path: '/dashboard' },
        { id: 'review', label: 'Проверка', icon: 'checkCircle', path: '/teacher/reports' },
        { id: 'labs', label: 'Лабораторные', icon: 'lightbulb', path: '/labs' },
        { id: 'questions', label: 'Вопросы студентов', icon: 'messageSquare', path: '/questions' },
        { id: 'forum', label: 'Форум', icon: 'forum', path: '/forum' },
        { id: 'calendar', label: 'Календарь', icon: 'calendar', path: '/calendar' },
        { id: 'statement', label: 'Ведомость', icon: 'table', path: '/statement' },
        { id: 'analytics', label: 'Аналитика', icon: 'trending', path: '/analytics' },
        { id: 'profile', label: 'Профиль', icon: 'user', path: '/profile' },
    ],

    admin: [
        { id: 'dashboard', label: 'Главная', icon: 'home', path: '/dashboard' },
        { id: 'review', label: 'Проверка', icon: 'checkCircle', path: '/teacher/reports' },
        { id: 'users', label: 'Пользователи', icon: 'users', path: '/users' },
        { id: 'groups', label: 'Группы', icon: 'users', path: '/groups' },
        { id: 'analytics', label: 'Аналитика', icon: 'trending', path: '/analytics' },
        { id: 'forum', label: 'Форум', icon: 'forum', path: '/forum' },
        { id: 'calendar', label: 'Календарь', icon: 'calendar', path: '/calendar' },
        { id: 'profile', label: 'Профиль', icon: 'user', path: '/profile' },
    ],
};
