import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { Icon, type IconName } from '../../components/Icon';
import { Dialog } from '../../components/Dialog/Dialog';
import { logoutRequest } from '../../features/auth/session';
import './MorePage.css';

const MORE_TEXT = {
    student: 'Студент',
    profile: 'Открыть профиль',
    sections: 'Разделы',
    logout: 'Выйти из аккаунта',
    logoutTitle: 'Выйти из аккаунта?',
    logoutBody: 'Чтобы вернуться, войдите снова по почте и паролю.',
    logoutConfirm: 'Выйти',
    cancel: 'Остаться',
} as const;

/** Пункты меню «Ещё» (макет 127) — разделы студента, которых нет в нижней панели. */
const MORE_ITEMS: { path: string; label: string; icon: IconName }[] = [
    { path: '/progress', label: 'Мой прогресс', icon: 'trending' },
    { path: '/statement', label: 'Ведомость', icon: 'table' },
    { path: '/questions', label: 'Вопросы', icon: 'messageSquare' },
    { path: '/calendar', label: 'Календарь', icon: 'calendar' },
    { path: '/forum', label: 'Форум', icon: 'forum' },
];

const initials = (name: string) => name.split(/\s+/).filter(Boolean).slice(0, 2).map(part => part[0]!.toUpperCase()).join('') || '?';

/** Меню «Ещё» нижней навигации студента на телефоне (CB-23, макет 127). */
export default function MorePage() {
    const navigate = useNavigate();
    const name = localStorage.getItem('user_name') || '';
    const [confirmLogout, setConfirmLogout] = useState(false);

    const logout = () => {
        void logoutRequest().catch(() => { /* Локальная сессия уже очищена. */ });
        navigate('/login');
    };

    return (
        <div className="more-page">
            {/* Заголовок «Ещё» — в общей шапке (Header), второй не дублируем */}
            <Link to="/profile" className="more-page__profile" aria-label={`${MORE_TEXT.profile}: ${name || MORE_TEXT.student}`}>
                <span className="more-page__avatar" aria-hidden="true">{initials(name)}</span>
                <span className="more-page__who">
                    <span className="more-page__name">{name || MORE_TEXT.student}</span>
                    <span className="more-page__role">{MORE_TEXT.student}</span>
                </span>
                <Icon name="chevronRight" size={20} />
            </Link>

            <nav aria-label={MORE_TEXT.sections}>
                <ul className="more-page__list">
                    {MORE_ITEMS.map(item => (
                        <li key={item.path}>
                            <Link to={item.path} className="more-page__item">
                                <span className="more-page__icon" aria-hidden="true"><Icon name={item.icon} size={22} /></span>
                                <span>{item.label}</span>
                            </Link>
                        </li>
                    ))}
                </ul>
            </nav>

            <button type="button" className="more-page__logout" onClick={() => setConfirmLogout(true)}>
                {MORE_TEXT.logout}
            </button>

            {confirmLogout && (
                <Dialog title={MORE_TEXT.logoutTitle} description={MORE_TEXT.logoutBody} role="alertdialog" size="sm"
                    onClose={() => setConfirmLogout(false)}
                    footer={<>
                        <button type="button" className="more-page__dialog-cancel" onClick={() => setConfirmLogout(false)} data-autofocus>
                            {MORE_TEXT.cancel}
                        </button>
                        <button type="button" className="more-page__dialog-confirm" onClick={logout}>{MORE_TEXT.logoutConfirm}</button>
                    </>}>
                    {null}
                </Dialog>
            )}
        </div>
    );
}
