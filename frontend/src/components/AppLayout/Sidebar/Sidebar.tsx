import React, { useState } from 'react';
import { useNavigate, useLocation } from 'react-router-dom';
import './Sidebar.css';
import type { User, UserRole } from '../../../utils/types';
import { navigationByRole } from './navigation';
import { Icon } from '../../Icon';
import { isMobileReady } from '../../../utils/mobileReady';
import { useReviewPendingCount } from '../../../features/review/useReviewPendingCount';

/** Пункт меню активен на своём адресе и на вложенных (экран проверки отчёта — внутри «Проверки»). */
const isActivePath = (pathname: string, path: string) => pathname === path || pathname.startsWith(`${path}/`);

type Props = {
    role: UserRole;
    user: User;
    onLogout: () => void;
    open?: boolean;
    onClose?: () => void;
    touchDevice?: boolean;
};

export const Sidebar: React.FC<Props> = ({ role, user, onLogout, open = false, onClose, touchDevice = false }) => {
    const navigate = useNavigate();
    const location = useLocation();
    const nav = navigationByRole[role];
    const [showLogoutConfirm, setShowLogoutConfirm] = useState(false);
    const pendingReviews = useReviewPendingCount(role === 'teacher' || role === 'admin', location.pathname);

    const go = (path: string) => {
        navigate(path);
        onClose?.();
    };

    return (
        <aside className={`sidebar${open ? ' sidebar--open' : ''}`}>
            <div className="sidebar__logo">
                Neo<span>Lab</span>
            </div>

            <button className="sidebar__close" onClick={onClose} aria-label="Закрыть меню">
                <Icon name="x" size={18} />
            </button>

            <nav className="sidebar__nav">
                {nav.map((item) => {
                    const active = isActivePath(location.pathname, item.path);
                    const count = item.id === 'review' ? pendingReviews : null;
                    return (
                        <button
                            key={item.id}
                            className={`sidebar__item ${active ? 'sidebar__item--active' : ''}${touchDevice && !isMobileReady(item.path, role) ? ' sidebar__item--desktop-only' : ''}`}
                            aria-current={active ? 'page' : undefined}
                            onClick={() => go(item.path)}
                        >
                            <Icon
                                name={item.icon}
                                size={18}
                                color={active ? '#ffffff' : '#8A94A6'}
                            />
                            <span>{item.label}</span>
                            {count !== null && count > 0 && (
                                <em className="sidebar__count" aria-label={`ждут проверки: ${count}`}>{count > 99 ? '99+' : count}</em>
                            )}
                            {touchDevice && !isMobileReady(item.path, role) && (
                                <em className="sidebar__badge">ПК</em>
                            )}
                        </button>
                    );
                })}
            </nav>

            <div className="sidebar__footer">
                <button
                    className={`sidebar__user${location.pathname === '/profile' ? ' sidebar__user--active' : ''}`}
                    onClick={() => go('/profile')}
                    title="Открыть профиль"
                >
                    <div className="sidebar__avatar">
                        {user.name ? user.name[0].toUpperCase() : '?'}
                    </div>
                    <div>
                        <div className="sidebar__name">{user.name || 'Пользователь'}</div>
                        <div className="sidebar__role">{role}</div>
                    </div>
                </button>

                <div className="sidebar__logout-wrap">
                    <button className="sidebar__logout" aria-label="Выйти из аккаунта" onClick={() => setShowLogoutConfirm(true)}>
                        <Icon name="logout" size={18} />
                    </button>

                    {showLogoutConfirm && (
                        <div className="sidebar__logout-popup">
                            <p className="sidebar__logout-popup__text">Выйти из аккаунта?</p>
                            <div className="sidebar__logout-popup__actions">
                                <button className="sidebar__logout-popup__yes" onClick={onLogout}>Да</button>
                                <button className="sidebar__logout-popup__no" onClick={() => setShowLogoutConfirm(false)}>Нет</button>
                            </div>
                        </div>
                    )}
                </div>
            </div>
        </aside>
    );
};
