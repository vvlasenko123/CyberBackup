import { Navigate, useLocation } from 'react-router-dom';
import { useEffect, useState, type ReactNode } from 'react';
import {
    isSessionExpired, loginRedirectPath, refreshSession, SESSION_EXPIRED_REASON, SessionExpiredError,
} from '../features/auth/session';

function ProtectedRoute({ children, allowedRoles }: { children: ReactNode; allowedRoles: string[] }) {
    const location = useLocation();
    const [status, setStatus] = useState<'ready' | 'checking' | 'error' | 'expired'>(() =>
        isSessionExpired() ? 'checking' : 'ready');
    const [attempt, setAttempt] = useState(0);
    useEffect(() => {
        if (!localStorage.getItem('token')) return;
        let active = true;
        const restoration = isSessionExpired() ? refreshSession() : Promise.resolve();
        restoration.then(() => {
            if (active) setStatus('ready');
        }).catch(error => {
            if (active) setStatus(error instanceof SessionExpiredError ? 'expired' : 'error');
        });
        return () => { active = false; };
    }, [attempt]);

    if (!localStorage.getItem('token')) {
        return <Navigate to={loginRedirectPath(status === 'expired' ? SESSION_EXPIRED_REASON : undefined, location)} replace />;
    }
    if (status === 'error') return <div role="alert">
        Не удалось продлить сессию. Проверьте соединение.
        <button onClick={() => { setStatus('checking'); setAttempt(value => value + 1); }}>Повторить</button>
    </div>;
    if (status === 'checking') return <div role="status">Продление сессии…</div>;

    const userRole = localStorage.getItem('user_role');
    if (allowedRoles && (!userRole || !allowedRoles.includes(userRole))) {
        // replace: иначе «Назад» возвращает на запрещённый адрес и снова уводит сюда
        return <Navigate to="/unauthorized" replace />;
    }

    const mustChange = localStorage.getItem('must_change_password') === 'true';
    if (mustChange && window.location.pathname !== '/change-password') {
        return <Navigate to="/change-password" />;
    }

    return <>{children}</>;
}

export default ProtectedRoute;
