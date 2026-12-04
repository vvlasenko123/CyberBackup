import type { ReactNode } from 'react';
import { SHELL_TEXT } from './shellText';
import '../LoginPage/LoginPage.css';
import './PasswordRecovery.css';

/**
 * Каркас экранов доступа к аккаунту (макеты стр. 26–34): панель с сеткой поверх приглушённого градиента
 * и колонка формы. На узком экране — одна колонка, как у страницы входа
 */
export function AccountShell({ children }: { children: ReactNode }) {
    return (
        <main className="login-page">
            <div className="login-shell">
                <div className="login-hero login-hero--account" aria-hidden="true">
                    <div className="login-hero__logo">Neo<span>Lab</span></div>
                    <div className="login-hero__copy">
                        <p className="login-hero__kicker">{SHELL_TEXT.heroKicker}</p>
                        <p className="login-hero__title">{SHELL_TEXT.heroTitle}</p>
                    </div>
                </div>
                <div className="login-form">
                    <div className="login-form__inner recovery">{children}</div>
                </div>
            </div>
        </main>
    );
}
