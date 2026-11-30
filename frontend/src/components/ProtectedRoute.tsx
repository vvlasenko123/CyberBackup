import { Navigate } from 'react-router-dom';
import { useEffect, useState, type ReactNode } from 'react';
import { isSessionExpired, refreshSession } from '../features/auth/session';

function ProtectedRoute({ children, allowedRoles }: { children: ReactNode; allowedRoles: string[] }) {
    const [status, setStatus] = useState<'ready' | 'checking' | 'error'>(() =>
        isSessionExpired() ? 'checking' : 'ready');
    const [attempt, setAttempt] = useState(0);
    useEffect(() => {
        if (!localStorage.getItem('token')) return;
        let active = true;
        const restoration = isSessionExpired() ? refreshSession() : Promise.resolve();
        restoration.then(() => {
            if (active) setStatus('ready');
        }).catch(() => {
            if (active) setStatus('error');
        });
        return () => { active = false; };
    }, [attempt]);

    if (!localStorage.getItem('token')) return <Navigate to="/login" />;
    if (status === 'error') return <div role="alert">
        Не удалось продлить сессию. Проверьте соединение.
        <button onClick={() => { setStatus('checking'); setAttempt(value => value + 1); }}>Повторить</button>
    </div>;
    if (status === 'checking') return <div role="status">Продление сессии…</div>;

    const userRole = localStorage.getItem('user_role');
    if (allowedRoles && (!userRole || !allowedRoles.includes(userRole))) {
        return <Navigate to="/unauthorized" />;
    }

    const mustChange = localStorage.getItem('must_change_password') === 'true';
    if (mustChange && window.location.pathname !== '/change-password') {
        return <Navigate to="/change-password" />;
    }

    return <>{children}</>;
}

export default ProtectedRoute;
