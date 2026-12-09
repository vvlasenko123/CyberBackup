import React from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import './DesktopOnlyScreen.css';

const MonitorIcon: React.FC = () => (
    <svg
        width="40"
        height="40"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.6"
        strokeLinecap="round"
        strokeLinejoin="round"
        aria-hidden="true"
    >
        <rect x="2" y="3" width="20" height="14" rx="2" />
        <path d="M8 21h8" />
        <path d="M12 17v4" />
    </svg>
);

const DESKTOP_ONLY_TEXT = {
    title: 'Этот раздел открывается на компьютере',
    subtitle: 'Здесь таблицы и формы, которые на телефоне неудобны. Откройте его с ноутбука или компьютера.',
    available: 'С телефона доступны главная, вопросы, форум, календарь, ведомость и профиль.',
    back: 'Назад',
    home: 'Вернуться на главную',
};

const DesktopOnlyScreen: React.FC = () => {
    const navigate = useNavigate();
    const hasSession = !!localStorage.getItem('token');
    // key 'default' — первая запись: экран открыт по прямой ссылке, и «Назад» увёл бы из приложения
    const canGoBack = useLocation().key !== 'default';

    return (
        <div className="desktop-only">
            <div className="desktop-only__card">
                <div className="desktop-only__hero animated-gradient">
                    <div className="desktop-only__logo">
                        Neo<span>Lab</span>
                    </div>
                    <div className="desktop-only__icon">
                        <MonitorIcon />
                    </div>
                </div>

                <div className="desktop-only__body">
                    <p className="desktop-only__kicker">Образовательная платформа по кибербезопасности</p>
                    <h1 className="desktop-only__title">{DESKTOP_ONLY_TEXT.title}</h1>
                    <p className="desktop-only__subtitle">{DESKTOP_ONLY_TEXT.subtitle}</p>
                    {hasSession && (
                        <>
                            <p className="desktop-only__subtitle">{DESKTOP_ONLY_TEXT.available}</p>
                            {canGoBack && (
                                <button type="button" className="desktop-only__back desktop-only__back--secondary" onClick={() => navigate(-1)}>
                                    {DESKTOP_ONLY_TEXT.back}
                                </button>
                            )}
                            <button type="button" className="desktop-only__back" onClick={() => navigate('/dashboard')}>
                                {DESKTOP_ONLY_TEXT.home}
                            </button>
                        </>
                    )}
                </div>
            </div>
        </div>
    );
};

export default DesktopOnlyScreen;
