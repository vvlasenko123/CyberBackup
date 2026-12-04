import React, { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import './CalendarPage.css';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { ConfirmDialog } from '../../components/Dialog/ConfirmDialog';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import DateTimeField from '../../components/DateTimeField/DateTimeField';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { useApiResource } from '../../hooks/useApiResource';
import { useIsDesktop } from '../../hooks/useIsDesktop';
import { MobileCalendar } from './MobileCalendar';
import { DesktopCalendar } from './DesktopCalendar';
import { CALENDAR_TEXT, EVENT_TYPE_COLORS, EVENT_TYPE_LABELS, type EventType } from './calendarMeta';
import { CalendarHeader, CalendarLayout, CalendarLegend, NearestDeadlineSkeleton } from './CalendarSkeleton';
import { NearestDeadline } from './NearestDeadline';

export interface CalendarEvent {
    id: string;
    userId: string;
    title: string;
    eventType: EventType;
    status: 0 | 1 | 2;
    startsAtUtc: string;
    endsAtUtc: string;
    notifyAtUtc?: string;
    createdAtUtc: string;
    updatedAtUtc: string;
    /** Есть только у сроков сдачи (С11): запись не событие, а срок работы, ведёт на её карточку */
    laboratoryId?: string;
}

/** Срок сдачи работы из GET /calendar/deadlines */
export interface LabDeadline {
    laboratoryId: string;
    title: string;
    block: string;
    deadlineAtUtc: string;
}

/** Срок показывается в сетке как запись календаря без автора: её нельзя удалить, она ведёт на работу. */
const deadlineEvent = (deadline: LabDeadline): CalendarEvent => ({
    id: `deadline-${deadline.laboratoryId}`,
    userId: '',
    title: deadline.title,
    eventType: 3,
    status: 0,
    startsAtUtc: deadline.deadlineAtUtc,
    endsAtUtc: deadline.deadlineAtUtc,
    createdAtUtc: deadline.deadlineAtUtc,
    updatedAtUtc: deadline.deadlineAtUtc,
    laboratoryId: deadline.laboratoryId,
});

const toLocalInput = (d: Date) => {
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
};

export const CalendarPage: React.FC = () => {
    const isDesktop = useIsDesktop();
    const role = localStorage.getItem('user_role') || 'student';
    const currentUserId = localStorage.getItem('user_id') || '';
    const canCreate = role === 'admin' || role === 'teacher';
    const isAdmin = role === 'admin';

    // Удалённые на месте события скрываются до следующей загрузки списка
    const [removedIds, setRemovedIds] = useState<ReadonlySet<string>>(new Set());
    const request = useApiResource<CalendarEvent[]>('/public/calendar/events', CALENDAR_TEXT.loadError);
    // Сроки — отдельный запрос: если он не удался, события всё равно видны (частичная загрузка)
    const deadlines = useApiResource<LabDeadline[]>('/public/calendar/deadlines', CALENDAR_TEXT.deadlinesError);
    const [searchParams, setSearchParams] = useSearchParams();
    const onlyDeadlines = searchParams.get('only') === 'deadlines';
    const toggleDeadlines = () => {
        const next = new URLSearchParams(searchParams);
        if (onlyDeadlines) next.delete('only'); else next.set('only', 'deadlines');
        setSearchParams(next, { replace: true });
    };
    const loading = request.loading || deadlines.loading;
    const events = useMemo(() => {
        const own = onlyDeadlines ? [] : (request.data ?? []).filter(event => !removedIds.has(event.id));
        return [...(deadlines.data ?? []).map(deadlineEvent), ...own];
    }, [request.data, deadlines.data, removedIds, onlyDeadlines]);
    const canDelete = (event: CalendarEvent) => !event.laboratoryId && (isAdmin || (canCreate && event.userId === currentUserId));
    const [showModal, setShowModal] = useState(false);
    const [submitting, setSubmitting] = useState(false);
    const [formError, setFormError] = useState<string | null>(null);
    const [form, setForm] = useState({
        title: '',
        eventType: 0 as EventType,
        startsAtUtc: '',
        endsAtUtc: '',
        notifyAtUtc: '',
    });

    const openModal = (date?: Date) => {
        const now = date ?? new Date();
        const later = new Date(now.getTime() + 60 * 60 * 1000);
        setForm({
            title: '',
            eventType: 0,
            startsAtUtc: toLocalInput(now),
            endsAtUtc: toLocalInput(later),
            notifyAtUtc: '',
        });
        setFormError(null);
        setShowModal(true);
    };

    // Удаление — через общий Dialog (А7); сбой больше не теряется молча
    const [pendingDeleteId, setPendingDeleteId] = useState<string | null>(null);
    const [deleting, setDeleting] = useState(false);
    const [deleteError, setDeleteError] = useState<ApiErrorInfo | null>(null);
    const pendingEvent = events.find(event => event.id === pendingDeleteId) ?? null;

    const handleDeleteEvent = (id: string, e: React.MouseEvent) => {
        e.stopPropagation();
        setDeleteError(null);
        setPendingDeleteId(id);
    };

    const confirmDeleteEvent = async () => {
        if (!pendingDeleteId || deleting) return;
        setDeleting(true);
        setDeleteError(null);
        try {
            await axiosInstance.delete(`/public/calendar/event/${pendingDeleteId}`);
            setRemovedIds(prev => new Set(prev).add(pendingDeleteId));
            setPendingDeleteId(null);
        } catch (err) {
            setDeleteError(parseApiError(err, { fallback: 'Не удалось удалить событие. Проверьте соединение и попробуйте снова.' }));
        } finally {
            setDeleting(false);
        }
    };

    const handleSubmit = async (e: React.FormEvent) => {
        e.preventDefault();
        setSubmitting(true);
        setFormError(null);
        try {
            await axiosInstance.post('/public/calendar/event', {
                title: form.title,
                eventType: form.eventType,
                startsAtUtc: new Date(form.startsAtUtc).toISOString(),
                endsAtUtc: new Date(form.endsAtUtc).toISOString(),
                ...(form.notifyAtUtc && { notifyAtUtc: new Date(form.notifyAtUtc).toISOString() }),
            });
            request.reload();
            setShowModal(false);
        } catch (err: any) {
            setFormError(err?.response?.data?.message || 'Не удалось создать событие');
        } finally {
            setSubmitting(false);
        }
    };

    return (
        <div className={`cal-page${!isDesktop ? ' cal-page--mobile' : ''}`}>
            <CalendarHeader canCreate={canCreate} onCreate={() => openModal()} />
            <CalendarLegend onlyDeadlines={onlyDeadlines} onToggleDeadlines={toggleDeadlines} />
            <ErrorBanner className="cal-error-banner" error={request.error} onRetry={request.reload} />
            <ErrorBanner className="cal-error-banner" error={deadlines.error} onRetry={deadlines.reload} />

            <CalendarLayout aside={deadlines.loading && !deadlines.data
                ? <NearestDeadlineSkeleton />
                : <NearestDeadline deadlines={deadlines.data ?? []} />}>

            {!isDesktop ? (
                <MobileCalendar
                    events={events}
                    loading={loading}
                    canCreate={canCreate}
                    canDelete={canDelete}
                    onCreate={openModal}
                    onDelete={handleDeleteEvent}
                    labels={EVENT_TYPE_LABELS}
                    colors={EVENT_TYPE_COLORS}
                />
            ) : (
                <DesktopCalendar
                    events={events}
                    loading={loading}
                    canDelete={canDelete}
                    onDelete={handleDeleteEvent}
                    colors={EVENT_TYPE_COLORS}
                />
            )}
            </CalendarLayout>

            {pendingEvent && (
                <ConfirmDialog title="Удалить событие?" danger busy={deleting} error={deleteError}
                    description={`«${pendingEvent.title}» исчезнет из календаря у всех, кто его видит.`}
                    confirmLabel="Удалить" busyLabel="Удаляем…"
                    onConfirm={() => void confirmDeleteEvent()} onCancel={() => setPendingDeleteId(null)} />
            )}

            {showModal && (
                <div className="cal-modal-overlay" onClick={() => setShowModal(false)}>
                    <div className="cal-modal" onClick={e => e.stopPropagation()}>
                        <h3 className="cal-modal__title">Новое событие</h3>
                        <form onSubmit={handleSubmit} className="cal-modal__form">
                            <label className="cal-modal__field">
                                <span className="cal-modal__label">Название *</span>
                                <input
                                    className="cal-modal__input"
                                    type="text"
                                    value={form.title}
                                    onChange={e => setForm(f => ({ ...f, title: e.target.value }))}
                                    placeholder="Введите название"
                                    required
                                />
                            </label>
                            <div className="cal-modal__field">
                                <span className="cal-modal__label" id="cal-modal-type">Тип события</span>
                                <div className="cal-modal__type" style={{ '--cal-type-color': EVENT_TYPE_COLORS[form.eventType] } as React.CSSProperties}>
                                    <CustomSelect
                                        aria-labelledby="cal-modal-type"
                                        value={String(form.eventType)}
                                        onChange={value => setForm(f => ({ ...f, eventType: Number(value) as EventType }))}
                                        options={(Object.entries(EVENT_TYPE_LABELS) as [string, string][]).map(([value, label]) => ({ value, label }))}
                                    />
                                </div>
                            </div>
                            <div className="cal-modal__field">
                                <label className="cal-modal__label" htmlFor="cal-modal-start">Начало *</label>
                                <DateTimeField
                                    id="cal-modal-start"
                                    inputClassName="cal-modal__input"
                                    value={form.startsAtUtc}
                                    onChange={value => setForm(f => ({ ...f, startsAtUtc: value }))}
                                    required
                                />
                            </div>
                            <div className="cal-modal__field">
                                <label className="cal-modal__label" htmlFor="cal-modal-end">Конец *</label>
                                <DateTimeField
                                    id="cal-modal-end"
                                    inputClassName="cal-modal__input"
                                    value={form.endsAtUtc}
                                    onChange={value => setForm(f => ({ ...f, endsAtUtc: value }))}
                                    required
                                />
                            </div>
                            <div className="cal-modal__field">
                                <label className="cal-modal__label" htmlFor="cal-modal-notify">Напомнить</label>
                                <DateTimeField
                                    id="cal-modal-notify"
                                    inputClassName="cal-modal__input"
                                    value={form.notifyAtUtc}
                                    onChange={value => setForm(f => ({ ...f, notifyAtUtc: value }))}
                                    clearable
                                />
                            </div>
                            {formError && <p className="cal-modal__error">{formError}</p>}
                            <div className="cal-modal__actions">
                                <button
                                    type="button"
                                    className="cal-modal__cancel"
                                    onClick={() => setShowModal(false)}
                                >
                                    Отмена
                                </button>
                                <button
                                    type="submit"
                                    className="cal-modal__submit"
                                    disabled={submitting}
                                >
                                    {submitting ? 'Создание...' : 'Создать'}
                                </button>
                            </div>
                        </form>
                    </div>
                </div>
            )}
        </div>
    );
};

export default CalendarPage;
