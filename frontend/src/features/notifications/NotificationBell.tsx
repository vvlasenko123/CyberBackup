import { useRef, useEffect, useState } from 'react';
import { ListSkeleton } from '../../components/Skeleton/Skeleton';
import { Icon } from '../../components/Icon';
import type { AppNotification } from './useNotifications';
import './Notifications.css';

function formatTime(iso: string): string {
    const d = new Date(iso);
    const now = new Date();
    const diffMs = now.getTime() - d.getTime();
    const diffMin = Math.floor(diffMs / 60000);

    if (diffMin < 1)  return 'только что';
    if (diffMin < 60) return `${diffMin} мин. назад`;
    const diffH = Math.floor(diffMin / 60);
    if (diffH < 24)   return `${diffH} ч. назад`;
    return d.toLocaleDateString('ru-RU', { day: '2-digit', month: '2-digit' });
}

interface Props {
    notifications: AppNotification[];
    unreadCount: number;
    onMarkAllRead: () => void;
    loading?: boolean;
}

export function NotificationBell({ notifications, unreadCount, onMarkAllRead, loading = false }: Props) {
    const [open, setOpen] = useState(false);
    const wrapRef = useRef<HTMLDivElement>(null);
    const buttonRef = useRef<HTMLButtonElement>(null);

    // Закрываем панель по клику снаружи и по Escape; после Escape фокус возвращается на колокольчик (UI-20)
    useEffect(() => {
        function handleClick(e: MouseEvent) {
            if (wrapRef.current && !wrapRef.current.contains(e.target as Node)) {
                setOpen(false);
            }
        }
        function handleKey(e: KeyboardEvent) {
            if (e.key !== 'Escape') return;
            setOpen(false);
            buttonRef.current?.focus();
        }
        if (open) {
            document.addEventListener('mousedown', handleClick);
            document.addEventListener('keydown', handleKey);
        }
        return () => {
            document.removeEventListener('mousedown', handleClick);
            document.removeEventListener('keydown', handleKey);
        };
    }, [open]);

    function handleToggle() {
        if (!open && unreadCount > 0) onMarkAllRead();
        setOpen(v => !v);
    }

    return (
        <div className="notif-bell" ref={wrapRef}>
            <button
                ref={buttonRef}
                className="header__icon"
                onClick={handleToggle}
                title="Уведомления"
                aria-label={unreadCount > 0 ? `Уведомления, непрочитанных: ${unreadCount}` : 'Уведомления'}
                aria-expanded={open}
            >
                <Icon name="bell" size={18} />
                {unreadCount > 0 && (
                    <span className="notif-bell__badge">
                        {unreadCount > 99 ? '99+' : unreadCount}
                    </span>
                )}
            </button>

            {open && (
                <div className="notif-panel">
                    <div className="notif-panel__header">
                        <p className="notif-panel__title">Уведомления</p>
                        {notifications.length > 0 && (
                            <button
                                className="notif-panel__mark-read"
                                onClick={onMarkAllRead}
                            >
                                Отметить все прочитанными
                            </button>
                        )}
                    </div>

                    <div className="notif-panel__list">
                        {loading ? <ListSkeleton rows={3} variant="post" /> : notifications.length === 0 ? (
                            <p className="notif-panel__empty">Уведомлений нет</p>
                        ) : (
                            notifications.map(n => (
                                <div
                                    key={n.id}
                                    className={`notif-item${n.read ? '' : ' notif-item--unread'}`}
                                >
                                    <div className={`notif-item__dot${n.read ? ' notif-item__dot--read' : ''}`} />
                                    <div className="notif-item__body">
                                        <p className="notif-item__title">{n.title}</p>
                                        <p className="notif-item__msg">{n.message}</p>
                                        <span className="notif-item__time">{formatTime(n.createdAtUtc)}</span>
                                    </div>
                                </div>
                            ))
                        )}
                    </div>
                </div>
            )}
        </div>
    );
}
