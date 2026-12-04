import React, { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { loginRequest } from '../../features/auth/auth';
import { safeReturnPath, SESSION_EXPIRED_REASON } from '../../features/auth/session';
import { EyeIcon, EyeOffIcon } from '../../components/Icons';
import { Input } from '../../components/Input/Input';
import { fieldError, parseApiError, UNKNOWN_ERROR_CODE, type ApiErrorInfo } from '../../utils/apiError';
import './LoginPage.css';

const SESSION_EXPIRED_NOTICE = 'Сессия истекла. Войдите снова — мы вернём вас на прежнюю страницу.';
const LOGIN_TEXT = {
    emptyFields: 'Заполните все поля',
    failed: 'Не удалось войти. Повторите попытку',
    trace: 'Код обращения',
    forgot: 'Забыли пароль?',
} as const;

const LoginPage: React.FC = () => {
    const navigate = useNavigate();
    const [searchParams] = useSearchParams();
    const returnPath = safeReturnPath(searchParams.get('next'));
    const sessionExpired = searchParams.get('reason') === SESSION_EXPIRED_REASON;
    const [email, setEmail] = useState('');
    const [password, setPassword] = useState('');
    const [showPassword, setShowPassword] = useState(false);
    const [error, setError] = useState('');
    const [errorInfo, setErrorInfo] = useState<ApiErrorInfo | null>(null);
    const [loading, setLoading] = useState(false);

    const handleSubmit = async () => {
        if (loading) return;
        if (!email || !password) {
            setError(LOGIN_TEXT.emptyFields);
            setErrorInfo(null);
            return;
        }
        try {
            setError('');
            setErrorInfo(null);
            setLoading(true);
            const res = await loginRequest(email, password);
            navigate(res.mustChangePassword ? '/change-password' : returnPath ?? '/dashboard', { replace: true });
        } catch (e) {
            const info = parseApiError(e, { fallback: LOGIN_TEXT.failed });
            // Не сетевые ошибки клиента (например, некорректный ответ входа) уже несут понятный текст
            const message = info.code === UNKNOWN_ERROR_CODE && e instanceof Error && e.message ? e.message : info.message;
            setErrorInfo(info);
            setError(message);
        } finally {
            setLoading(false);
        }
    };

    const handleKeyDown = (e: React.KeyboardEvent) => {
        if (e.key === 'Enter') handleSubmit();
    };

    return (
        <div className="login-page">
            <div className="login-shell">
                <div className="login-hero animated-gradient">
                    <div className="login-hero__logo">
                        Neo<span>Lab</span>
                    </div>
                    <div className="login-hero__copy">
                        <p className="login-hero__kicker">Образовательная платформа по кибербезопасности</p>
                        <h2 className="login-hero__title">
                            Все ваши лабораторки, отчёты и прогресс — в одном месте
                        </h2>
                    </div>
                </div>

                <div className="login-form">
                    <div className="login-form__inner">
                        <h1 className="login-form__title">С возвращением</h1>
                        <p className="login-form__subtitle">
                            Войдите, используя логин и пароль, которые вам выдал администратор.
                        </p>

                        <Input
                            label="Email"
                            type="email"
                            placeholder="student@urfu.ru"
                            value={email}
                            onChange={setEmail}
                            error={fieldError(errorInfo, 'email')}
                        />

                        <div className="password-field">
                            <label className="input-label">Пароль</label>
                            <div className="password-input-wrapper">
                                <input
                                    type={showPassword ? 'text' : 'password'}
                                    placeholder="••••••••"
                                    value={password}
                                    onChange={(e) => setPassword(e.target.value)}
                                    onKeyDown={handleKeyDown}
                                    autoComplete="current-password"
                                    className="password-input"
                                    aria-invalid={fieldError(errorInfo, 'password') ? true : undefined}
                                    aria-describedby={fieldError(errorInfo, 'password') ? 'login-password-error' : undefined}
                                />
                                <button
                                    type="button"
                                    className="password-toggle"
                                    aria-label={showPassword ? 'Скрыть пароль' : 'Показать пароль'}
                                    onClick={() => setShowPassword(!showPassword)}
                                >
                                    {showPassword ? <EyeOffIcon size={16} /> : <EyeIcon size={16} />}
                                </button>
                            </div>
                        </div>

                        <div className="login-form__forgot-row">
                            <Link className="login-form__forgot" to="/forgot-password">{LOGIN_TEXT.forgot}</Link>
                        </div>

                        {sessionExpired && !error && (
                            <div className="session-notice" role="status">{SESSION_EXPIRED_NOTICE}</div>
                        )}

                        {fieldError(errorInfo, 'password') && (
                            <div className="input-error" id="login-password-error">{fieldError(errorInfo, 'password')}</div>
                        )}

                        {error && (
                            <div className="error-message" role="alert">
                                {error}
                                {errorInfo?.traceId && errorInfo.status !== null && errorInfo.status >= 500 && (
                                    <span className="error-message__trace">{LOGIN_TEXT.trace}: {errorInfo.traceId}</span>
                                )}
                            </div>
                        )}

                        <button
                            onClick={handleSubmit}
                            disabled={loading}
                            className="submit-button"
                        >
                            {loading ? 'Вход...' : 'Войти'}
                        </button>
                    </div>
                </div>
            </div>
        </div>
    );
};

export default LoginPage;
