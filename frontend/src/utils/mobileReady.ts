import { matchPath } from 'react-router-dom';

export const MOBILE_READY_PATHS = ['/', '/login', '/logout', '/change-password', '/forgot-password', '/reset-password', '/confirm-email', '/unauthorized', '/dashboard', '/profile', '/statement', '/analytics', '/progress', '/questions', '/calendar', '/forum'];

/**
 * CB-23: путь студента «список → работа → сдача отчёта» и меню «Ещё» открыты на телефоне только студенту.
 * Преподаватель и администратор на этих адресах по-прежнему видят экран «только ПК»: их экраны работ —
 * таблицы и формы для десктопа. Порядок важен: `/labs/create` совпал бы с шаблоном `/labs/:labId`.
 */
const STUDENT_MOBILE_PATTERNS = ['/labs', '/labs/:labId', '/labs/:labId/report', '/more'];
const TEACHER_ONLY_LAB_PATHS = ['/labs/create', '/labs/:labId/edit'];

/** Маршруты приложения (App.tsx); всё остальное — страница 404, она доступна и на телефоне. */
export const APP_ROUTE_PATTERNS = [
    '/', '/login', '/change-password', '/forgot-password', '/reset-password', '/confirm-email', '/logout', '/unauthorized', '/dashboard', '/labs', '/labs/create',
    '/labs/:labId', '/labs/:labId/edit', '/labs/:labId/report', '/teacher/reports', '/teacher/reports/:reportId', '/progress',
    '/statement', '/analytics', '/questions', '/questions/new', '/questions/:questionId', '/calendar', '/users', '/users/import', '/groups',
    '/groups/:groupId', '/profile', '/forum', '/forum/new', '/forum/:topicId', '/more',
];

export const isKnownAppPath = (pathname: string): boolean =>
    APP_ROUTE_PATTERNS.some(pattern => matchPath(pattern, pathname) !== null);

const matchesAny = (patterns: string[], pathname: string) => patterns.some(pattern => matchPath(pattern, pathname) !== null);

/** Студенческий маршрут лабораторных, открытый на телефоне. */
export const isStudentMobilePath = (pathname: string): boolean =>
    !matchesAny(TEACHER_ONLY_LAB_PATHS, pathname) && matchesAny(STUDENT_MOBILE_PATTERNS, pathname);

/**
 * Подэкраны работы студента (карточка и сдача отчёта): на телефоне у них своя строка «Назад» и липкая кнопка,
 * поэтому общая шапка и нижняя навигация скрываются, как в макетах 121–126.
 */
export const isStudentLabSubscreen = (pathname: string): boolean =>
    pathname !== '/labs' && pathname !== '/more' && isStudentMobilePath(pathname);

/** Можно ли открыть адрес на телефоне. Роль берётся из сессии; без неё действуют общие правила. */
export const isMobileReady = (pathname: string, role: string | null = null): boolean =>
    MOBILE_READY_PATHS.includes(pathname) || pathname.startsWith('/questions/') || pathname.startsWith('/forum/')
    || (role === 'student' && isStudentMobilePath(pathname))
    || !isKnownAppPath(pathname);
