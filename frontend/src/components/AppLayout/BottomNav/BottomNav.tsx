import { Link, useLocation } from 'react-router-dom';
import { Icon } from '../../Icon';
import { useVirtualKeyboardOpen } from '../../../hooks/useVirtualKeyboardOpen';
import './BottomNav.css';

const BOTTOM_NAV_TEXT = {
    label: 'Основные разделы',
    home: 'Главная',
    labs: 'Лабораторные',
    more: 'Ещё',
} as const;

/** Разделы, которые на телефоне открываются из меню «Ещё» (макет 127): пункт «Ещё» подсвечен и на них. */
const MORE_SECTIONS = ['/more', '/progress', '/statement', '/questions', '/calendar', '/forum', '/profile'];

const inSection = (pathname: string, path: string) => pathname === path || pathname.startsWith(`${path}/`);

const MoreIcon = () => (
    <svg width="22" height="22" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
        <circle cx="8.5" cy="8.5" r="2" /><circle cx="15.5" cy="8.5" r="2" />
        <circle cx="8.5" cy="15.5" r="2" /><circle cx="15.5" cy="15.5" r="2" />
    </svg>
);

const ITEMS = [
    { id: 'home', label: BOTTOM_NAV_TEXT.home, path: '/dashboard', icon: <Icon name="home" size={22} />, active: (p: string) => inSection(p, '/dashboard') },
    { id: 'labs', label: BOTTOM_NAV_TEXT.labs, path: '/labs', icon: <Icon name="lightbulb" size={22} />, active: (p: string) => inSection(p, '/labs') },
    { id: 'more', label: BOTTOM_NAV_TEXT.more, path: '/more', icon: <MoreIcon />, active: (p: string) => MORE_SECTIONS.some(path => inSection(p, path)) },
] as const;

/**
 * Нижняя навигация студента на телефоне (макеты 119, 120, 127, UI Kit 128): «Главная / Лабораторные / Ещё».
 * Стоит в потоке под прокручиваемой областью, поэтому не перекрывает ни контент, ни фокус; отступ снизу — safe-area.
 * Пока открыта экранная клавиатура, панель убирается, чтобы не съедать высоту над полем ввода.
 */
export function BottomNav() {
    const { pathname } = useLocation();
    const keyboardOpen = useVirtualKeyboardOpen();

    return (
        <nav className="bottom-nav" aria-label={BOTTOM_NAV_TEXT.label} hidden={keyboardOpen}>
            {ITEMS.map(item => {
                const current = item.active(pathname);
                return (
                    <Link key={item.id} to={item.path} className={`bottom-nav__item${current ? ' bottom-nav__item--active' : ''}`}
                        aria-current={current ? 'page' : undefined}>
                        <span className="bottom-nav__icon" aria-hidden="true">{item.icon}</span>
                        <span className="bottom-nav__label">{item.label}</span>
                    </Link>
                );
            })}
        </nav>
    );
}
