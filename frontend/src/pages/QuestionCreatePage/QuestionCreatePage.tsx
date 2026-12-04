import React, { useState, useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { fieldError, parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { QuestionsBackButton } from '../QuestionsPage/QuestionsSkeleton';
import { QUESTIONS_TEXT } from '../QuestionsPage/questionsText';
import '../QuestionsPage/QuestionsPage.css';

const CREATE_TEXT = {
    descriptionRequired: 'Введите описание вопроса',
    createFailed: 'Не удалось создать вопрос. Попробуйте снова.',
    labsFailed: 'Не удалось загрузить список лабораторных. Вопрос можно отправить и без привязки',
} as const;

interface LabOption {
    id: string;
    title: string;
}

interface PagedResult<T> {
    items: T[];
    totalCount: number;
}

export default function QuestionCreatePage() {
    const navigate = useNavigate();

    const userName = localStorage.getItem('user_name') ?? '';

    const [labs, setLabs]                       = useState<LabOption[]>([]);
    const [labsLoading, setLabsLoading]         = useState(true);
    const [selectedLabId, setSelectedLabId]     = useState('');
    const [description, setDescription]         = useState('');
    const [submitting, setSubmitting]           = useState(false);
    const [error, setError]                     = useState<ApiErrorInfo | string | null>(null);
    const [labsError, setLabsError]             = useState<ApiErrorInfo | null>(null);
    const [labsAttempt, setLabsAttempt]         = useState(0);

    useEffect(() => {
        const controller = new AbortController();
        axiosInstance
            .get<PagedResult<LabOption>>('/public/api/v1/laboratories', {
                params: { page: 1, pageSize: 200 },
                signal: controller.signal,
            })
            .then(r => {
                setLabs(r.data.items);

                // С10: из карточки работы приходит ?labId=<id>; старые ссылки ?lab=<название> ещё понимаем
                const params = new URLSearchParams(window.location.search);
                const preId = params.get('labId');
                const preTitle = params.get('lab');
                const match = preId
                    ? r.data.items.find(l => l.id === preId)
                    : preTitle ? r.data.items.find(l => l.title.toLowerCase() === preTitle.toLowerCase()) : undefined;
                if (match) setSelectedLabId(match.id);
                setLabsError(null);
            })
            .catch(err => {
                const info = parseApiError(err, { fallback: CREATE_TEXT.labsFailed });
                if (!info.isCancelled) setLabsError({ ...info, message: CREATE_TEXT.labsFailed });
            })
            .finally(() => { if (!controller.signal.aborted) setLabsLoading(false); });
        return () => controller.abort();
    }, [labsAttempt]);

    const retryLabs = () => {
        setLabsError(null);
        setLabsLoading(true);
        setLabsAttempt(value => value + 1);
    };

    const descriptionError = typeof error === 'object' ? fieldError(error, 'description') : undefined;


    async function handleSubmit(e: React.FormEvent) {
        e.preventDefault();
        if (submitting) return;
        if (!description.trim()) {
            setError(CREATE_TEXT.descriptionRequired);
            return;
        }
        setError(null);
        setSubmitting(true);
        try {
            // Работа передаётся идентификатором: название сервер берёт из самой работы
            const res = await axiosInstance.post<{ id: string }>('/public/api/v1/questions', {
                laboratoryId: selectedLabId || null,
                description: description.trim(),
            });
            navigate(`/questions/${res.data.id}`);
        } catch (err) {
            // Введённый текст остаётся в форме — его можно отправить ещё раз
            setError(parseApiError(err, { fallback: CREATE_TEXT.createFailed }));
            setSubmitting(false);
        }
    }

    return (
        <div className="qst-page">
            <QuestionsBackButton />

            <div className="qst-create-card">
                <h1 className="qst-create-title">{QUESTIONS_TEXT.createTitle}</h1>

                {typeof error === 'string'
                    ? <div className="qst-error" role="alert">{error}</div>
                    : <ErrorBanner className="qst-error-banner" error={error} />}

                <form onSubmit={handleSubmit}>
                    <div className="qst-form-field">
                        <label className="qst-form-label">{QUESTIONS_TEXT.nameLabel}</label>
                        <input
                            className="qst-form-input"
                            value={userName}
                            readOnly
                        />
                    </div>

                    <div className="qst-form-field">
                        <label className="qst-form-label">{QUESTIONS_TEXT.labLabel}</label>
                        <CustomSelect
                            value={selectedLabId}
                            onChange={setSelectedLabId}
                            disabled={labsLoading}
                            loading={labsLoading}
                            options={[
                                { value: '', label: labsLoading ? 'Загрузка…' : '— Не привязывать к лабораторной —' },
                                ...labs.map(l => ({ value: l.id, label: l.title })),
                            ]}
                        />
                    </div>

                    {labsError && (
                        <ErrorBanner className="qst-error-banner" error={labsError} onRetry={retryLabs} />
                    )}

                    <div className="qst-form-field">
                        <label className="qst-form-label" htmlFor="qst-create-description">{QUESTIONS_TEXT.descriptionLabel}</label>
                        <textarea
                            id="qst-create-description"
                            aria-invalid={descriptionError ? true : undefined}
                            aria-describedby={descriptionError ? 'qst-create-description-error' : undefined}
                            className="qst-form-textarea"
                            placeholder="Опишите ваш вопрос подробно…"
                            value={description}
                            onChange={e => setDescription(e.target.value)}
                            maxLength={3000}
                            required
                        />
                        {descriptionError && (
                            <div className="qst-form-error" id="qst-create-description-error">{descriptionError}</div>
                        )}
                    </div>

                    <div className="qst-form-actions">
                        <button
                            type="button"
                            className="qst-btn-secondary"
                            onClick={() => navigate('/questions')}
                        >
                            Отмена
                        </button>
                        <button
                            type="submit"
                            className="qst-btn-primary"
                            disabled={submitting}
                        >
                            {submitting ? 'Отправка…' : 'Отправить'}
                        </button>
                    </div>
                </form>
            </div>
        </div>
    );
}
