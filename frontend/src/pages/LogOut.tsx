import { useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import { logoutRequest } from '../features/auth/session';

function LogOut() {
    const navigate = useNavigate();

    useEffect(() => {
        void logoutRequest().catch(() => { /* Локальная сессия уже очищена. */ });
        navigate('/login');
    }, [navigate]);

    return null;
}

export default LogOut;
