import { AttachmentCard } from '../../components/AttachmentCard/AttachmentCard';
import { FileTypeIcon } from '../../components/AttachmentCard/FileTypeIcon';
import { formatFileSize } from '../../utils/files';
import { QuestionDetailSkeleton, QuestionsBackButton } from '../QuestionsPage/QuestionsSkeleton';
import React, { useState, useEffect, useCallback, useRef } from 'react';
import { Link, useParams, useNavigate } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { Icon } from '../../components/Icon';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { parseApiError, UPLOAD_TIMEOUT_MS, type ApiErrorInfo } from '../../utils/apiError';
import { QuestionLabCard, type QuestionLaboratory } from '../../features/questions/QuestionLabCard';
import '../QuestionsPage/QuestionsPage.css';
import { LinkifiedText } from '../../components/LinkifiedText/LinkifiedText';

const DETAIL_TEXT = {
    loadFailed: 'Не удалось загрузить вопрос',
    sendFailed: 'Не удалось отправить сообщение',
    closeFailed: 'Не удалось закрыть вопрос. Попробуйте ещё раз.',
    backToList: 'К списку вопросов',
    attachHint: 'До 5 файлов по 10 МБ: JPG, PNG, GIF, PDF, DOCX',
    tooMany: 'Можно прикрепить до 5 файлов',
    badFiles: (names: string[]) => `Выберите непустые JPG, PNG, GIF, PDF или DOCX до 10 МБ. Не подошли: ${names.join(', ')}`,
    dropHere: 'Отпустите, чтобы прикрепить файлы',
    uploading: (percent: number) => `Загрузка ${percent}%`,
    remove: (name: string) => `Удалить ${name}`,
} as const;

/** Ограничения вложений — как на сервере (QuestionService): до 5 файлов по 10 МБ, JPG, PNG, GIF, PDF, DOCX. */
const MAX_ATTACHMENTS = 5;
const MAX_ATTACHMENT_SIZE = 10 * 1024 * 1024;
const ATTACHMENT_EXTENSION = /\.(jpe?g|png|gif|pdf|docx)$/i;
const ATTACHMENT_ACCEPT = '.jpg,.jpeg,.png,.gif,.pdf,.docx';

/** Ключ идемпотентности отправки: один на черновик, повтор после сбоя идёт с тем же ключом. */
const newIdempotencyKey = () => (typeof crypto !== 'undefined' && 'randomUUID' in crypto
    ? crypto.randomUUID()
    : `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 12)}`);

const QuestionStatus = {
    Open: 0,
    Answered: 1,
    Closed: 2,
} as const;
type QuestionStatus = typeof QuestionStatus[keyof typeof QuestionStatus];

interface QuestionAttachmentDto {
    id: string;
    fileName: string;
    contentType: string;
    sizeBytes: number;
}

interface QuestionReplyDto {
    attachments?: QuestionAttachmentDto[];
    id: string;
    senderFullName: string;
    isFromTeacher: boolean;
    content: string;
    createdAtUtc: string;
}

interface QuestionDetailDto {
    id: string;
    studentFullName: string;
    studentGroupName: string | null;
    laboratoryId?: string | null;
    laboratoryTitle: string | null;
    laboratory?: QuestionLaboratory | null;
    description: string;
    status: QuestionStatus;
    createdAtUtc: string;
    messages: QuestionReplyDto[];
}


function formatTime(iso: string): string {
    const d = new Date(iso);
    return d.toLocaleString('ru-RU', {
        day: '2-digit', month: '2-digit', year: 'numeric',
        hour: '2-digit', minute: '2-digit',
    });
}

function StatusBadge({ status }: { status: QuestionStatus }) {
    const map: Record<QuestionStatus, { cls: string; label: string }> = {
        [QuestionStatus.Open]: { cls: 'qst-badge--open', label: 'Открыт' },
        [QuestionStatus.Answered]: { cls: 'qst-badge--answered', label: 'Отвечен' },
        [QuestionStatus.Closed]: { cls: 'qst-badge--closed', label: 'Закрыт' },
    };
    const { cls, label } = map[status] ?? { cls: 'qst-badge--open', label: '—' };
    return <span className={`qst-badge ${cls}`}>{label}</span>;
}


function Message({ msg, isTeacherRole, baseUrl }: { msg: QuestionReplyDto; isTeacherRole: boolean; baseUrl: string }) {
    const isMine = isTeacherRole ? msg.isFromTeacher : !msg.isFromTeacher;
    return (
        <div className={`qst-msg ${isMine ? 'qst-msg--mine' : 'qst-msg--theirs'}`}>
            <span className="qst-msg__name">{msg.senderFullName}</span>
            <div className="qst-msg__bubble">
                <LinkifiedText as="span" text={msg.content} />
                {msg.attachments?.map(file => <AttachmentCard key={file.id} file={file} url={`${baseUrl}/attachments/${file.id}`} />)}
            </div>
            <span className="qst-msg__time">{formatTime(msg.createdAtUtc)}</span>
        </div>
    );
}


export default function QuestionDetailPage() {
    const { questionId } = useParams<{ questionId: string }>();
    const navigate = useNavigate();

    const role = localStorage.getItem('user_role');
    const isTeacher = role === 'teacher' || role === 'admin' || role === 'superAdmin';

    const [question, setQuestion] = useState<QuestionDetailDto | null>(null);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<ApiErrorInfo | null>(null);

    const [actionsOpen, setActionsOpen] = useState(false);
    const actionsRef = useRef<HTMLDivElement>(null);
    const actionsToggleRef = useRef<HTMLButtonElement>(null);

    useEffect(() => {
        if (!actionsOpen) return;
        const dismiss = (event: PointerEvent) => {
            if (!actionsRef.current?.contains(event.target as Node)) setActionsOpen(false);
        };
        const escape = (event: KeyboardEvent) => {
            if (event.key === 'Escape') {
                setActionsOpen(false);
                actionsToggleRef.current?.focus();
            }
        };
        document.addEventListener('pointerdown', dismiss);
        document.addEventListener('keydown', escape);
        return () => {
            document.removeEventListener('pointerdown', dismiss);
            document.removeEventListener('keydown', escape);
        };
    }, [actionsOpen]);

    const [files, setFiles] = useState<File[]>([]);
    const fileInputRef = useRef<HTMLInputElement>(null);
    const sendInProgress = useRef(false);
    const idempotencyKey = useRef<string | null>(null);
    const [uploadProgress, setUploadProgress] = useState<number | null>(null);
    const [dragging, setDragging] = useState(false);
    const [msgText, setMsgText] = useState('');
    const [sending, setSending] = useState(false);
    const [closing, setClosing] = useState(false);
    const [closeConfirmOpen, setCloseConfirmOpen] = useState(false);
    const [closeError, setCloseError] = useState<ApiErrorInfo | string>('');
    const closeDialogRef = useRef<HTMLDialogElement>(null);
    const closeInProgress = useRef(false);

    useEffect(() => {
        if (closeConfirmOpen) closeDialogRef.current?.showModal();
    }, [closeConfirmOpen]);
    const [sendError, setSendError] = useState<ApiErrorInfo | string>('');

    const baseUrl = `/public/api/v1/${isTeacher ? 'teacher/' : ''}questions/${questionId}`;

    const content = msgText.trim();
    const hasMessage = Boolean(content) || files.length > 0;
    const isBusy = sending || closing;

    const chatEndRef = useRef<HTMLDivElement>(null);

    // Новая загрузка отменяет предыдущую; при уходе со страницы ответ уже не трогает состояние
    const loadController = useRef<AbortController | null>(null);
    const loadQuestion = useCallback(() => {
        if (!questionId) return;
        loadController.current?.abort();
        const controller = new AbortController();
        loadController.current = controller;
        axiosInstance.get<QuestionDetailDto>(baseUrl, { signal: controller.signal })
            .then(r => { setQuestion(r.data); setError(null); })
            .catch(err => {
                const info = parseApiError(err, { fallback: DETAIL_TEXT.loadFailed });
                if (!info.isCancelled) setError(info);
            })
            .finally(() => { if (!controller.signal.aborted) setLoading(false); });
    }, [questionId, baseUrl]);

    useEffect(() => {
        loadQuestion();
        return () => loadController.current?.abort();
    }, [loadQuestion]);

    useEffect(() => {
        chatEndRef.current?.scrollIntoView({ behavior: 'smooth' });
    }, [question?.messages.length]);

    async function handleSend(e: React.FormEvent) {
        e.preventDefault();
        if (!hasMessage || !questionId || sendInProgress.current || closing) return;
        sendInProgress.current = true;
        setSendError('');
        setSending(true);
        // Повтор того же черновика после сбоя идёт с тем же ключом: сервер не создаст второе сообщение
        idempotencyKey.current ??= newIdempotencyKey();
        const headers = { 'Idempotency-Key': idempotencyKey.current };
        try {
            const url = `${baseUrl}/${isTeacher ? 'reply' : 'message'}`;
            if (files.length) {
                const body = new FormData();
                body.append('content', content);
                files.forEach(file => body.append('files', file));
                setUploadProgress(0);
                await axiosInstance.post(`${url}/attachments`, body, {
                    headers: { ...headers, 'Content-Type': 'multipart/form-data' },
                    timeout: UPLOAD_TIMEOUT_MS,
                    onUploadProgress: event => {
                        if (event.total) setUploadProgress(Math.min(100, Math.round(event.loaded * 100 / event.total)));
                    },
                });
            } else {
                await axiosInstance.post(url, { content }, { headers });
            }
            idempotencyKey.current = null;
            setFiles([]);
            setMsgText('');
            loadQuestion();
        } catch (error) {
            // Текст и файлы остаются в форме — кнопка «Отправить» повторяет отправку
            const info = parseApiError(error, { fallback: DETAIL_TEXT.sendFailed });
            setSendError(info);
            // Вопрос закрыли, пока писали ответ, — показываем актуальный статус
            if (info.code === 'question.closed') loadQuestion();
        } finally {
            setSending(false);
            setUploadProgress(null);
            sendInProgress.current = false;
        }
    }

    /** Черновик изменился — это уже другое сообщение, и ему нужен новый ключ. */
    function changeDraft() {
        idempotencyKey.current = null;
    }

    function addFiles(selected: File[]) {
        if (!selected.length) return;
        if (files.length + selected.length > MAX_ATTACHMENTS) {
            setSendError(DETAIL_TEXT.tooMany);
            return;
        }
        const rejected = selected.filter(file => !ATTACHMENT_EXTENSION.test(file.name) || file.size === 0 || file.size > MAX_ATTACHMENT_SIZE);
        if (rejected.length) {
            setSendError(DETAIL_TEXT.badFiles(rejected.map(file => file.name)));
            return;
        }
        changeDraft();
        setFiles(current => [...current, ...selected]);
        setSendError('');
    }

    function selectFiles(event: React.ChangeEvent<HTMLInputElement>) {
        const selected = Array.from(event.target.files ?? []);
        event.target.value = '';
        addFiles(selected);
    }

    function removeFile(index: number) {
        changeDraft();
        setFiles(current => current.filter((_, i) => i !== index));
    }

    const canAttach = !isBusy && files.length < MAX_ATTACHMENTS;
    const dropHandlers = {
        onDragEnter: (event: React.DragEvent) => {
            if (!canAttach || !event.dataTransfer.types.includes('Files')) return;
            event.preventDefault();
            setDragging(true);
        },
        onDragOver: (event: React.DragEvent) => {
            if (!canAttach || !event.dataTransfer.types.includes('Files')) return;
            event.preventDefault();
            event.dataTransfer.dropEffect = 'copy';
        },
        onDragLeave: (event: React.DragEvent) => {
            if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setDragging(false);
        },
        onDrop: (event: React.DragEvent) => {
            event.preventDefault();
            setDragging(false);
            if (canAttach) addFiles(Array.from(event.dataTransfer.files));
        },
    };

    async function handleClose() {
        if (!questionId || closeInProgress.current || sending) return;
        closeInProgress.current = true;
        setCloseError('');
        setClosing(true);
        try {
            await axiosInstance.post(`${baseUrl}/close`);
            setQuestion(current => current ? { ...current, status: QuestionStatus.Closed } : current);
            setCloseConfirmOpen(false);
            loadQuestion();
        } catch (err) {
            setCloseError(parseApiError(err, { fallback: DETAIL_TEXT.closeFailed }));
        } finally {
            closeInProgress.current = false;
            setClosing(false);
        }
    }

    function handleTextareaInput(e: React.ChangeEvent<HTMLTextAreaElement>) {
        const el = e.target;
        el.style.height = 'auto';
        el.style.height = `${Math.min(el.scrollHeight, 120)}px`;
        setMsgText(el.value);
        changeDraft();
    }

    function handleKeyDown(e: React.KeyboardEvent<HTMLTextAreaElement>) {
        if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') {
            e.preventDefault();
            handleSend(e as unknown as React.FormEvent);
        }
    }

    const isClosed = question?.status === QuestionStatus.Closed;

    return (
        <div className="qst-page">
            <QuestionsBackButton />

            {closeConfirmOpen && <dialog ref={closeDialogRef} className="qst-close-dialog"
                aria-labelledby="close-question-title" aria-describedby="close-question-description"
                onCancel={event => {
                    event.preventDefault();
                    if (!closeInProgress.current) setCloseConfirmOpen(false);
                }}>
                <h2 id="close-question-title">Закрыть вопрос?</h2>
                <p id="close-question-description">Переписка сохранится, но отправлять новые сообщения и файлы будет нельзя.</p>
                <ErrorBanner className="qst-error-banner" error={closeError} />
                <div className="qst-form-actions">
                    <button type="button" className="qst-btn-secondary" autoFocus disabled={closing}
                        onClick={() => setCloseConfirmOpen(false)}>Отмена</button>
                    <button type="button" className="qst-btn-primary" disabled={closing}
                        onClick={() => void handleClose()}>{closing ? 'Закрываем…' : 'Закрыть вопрос'}</button>
                </div>
            </dialog>}

            {loading && <QuestionDetailSkeleton />}
            {!loading && error && (error.status === 404 || error.status === 403
                ? <div className="qst-error" role="alert">
                    {error.message}{' '}
                    <button type="button" className="qst-back" onClick={() => navigate('/questions')}>{DETAIL_TEXT.backToList}</button>
                </div>
                : <ErrorBanner className="qst-error-banner" error={error}
                    onRetry={() => { setError(null); setLoading(true); loadQuestion(); }} />)}

            {!loading && question && (
                <>
                    {/* Header */}
                    <div className="qst-header" style={{ marginTop: 4 }}>
                        <h1 className="qst-detail-title" style={{ margin: 0 }}>
                            {isTeacher
                                ? `${question.studentFullName}${question.studentGroupName ? ` · ${question.studentGroupName}` : ''}`
                                : 'Мой вопрос'}
                        </h1>
                        <StatusBadge status={question.status} />
                    </div>

                    <QuestionLabCard laboratory={question.laboratory} fallbackTitle={question.laboratoryTitle} isTeacher={isTeacher} />

                    {/* Initial question card */}
                    <div className="qst-question-card">
                        <div className="qst-question-card__meta">
                            {isTeacher
                                ? <><strong style={{ color: 'rgba(255,255,255,0.65)' }}>{question.studentFullName}</strong> · </>
                                : ''}
                            {formatTime(question.createdAtUtc)}
                        </div>
                        <div className="qst-question-card__label">ВОПРОС</div>
                        <p className="qst-question-card__text">{question.description}</p>
                    </div>

                    {/* Chat messages */}
                    {question.messages.length > 0 ? (
                        <div className="qst-chat">
                            {question.messages.map(m => (
                                <Message key={m.id} msg={m} isTeacherRole={isTeacher} baseUrl={baseUrl} />
                            ))}
                            <div ref={chatEndRef} />
                        </div>
                    ) : (
                        <div className="qst-chat-empty">
                            {isClosed ? 'Вопрос закрыт без ответа' : 'Сообщений пока нет'}
                        </div>
                    )}

                    <ErrorBanner className="qst-error-banner" error={sendError} />

                    {/* Input bar or closed notice */}
                    {isClosed ? (
                        <div className="qst-closed-notice">
                            <p>Вопрос закрыт — переписка завершена</p>
                            {!isTeacher && (
                                <Link className="qst-closed-notice__new"
                                    to={question?.laboratoryId ? `/questions/new?labId=${encodeURIComponent(question.laboratoryId)}` : '/questions/new'}>
                                    Задать новый вопрос
                                </Link>
                            )}
                        </div>
                    ) : (
                        <form className={`qst-chat-bar${dragging ? ' qst-chat-bar--dragging' : ''}`} onSubmit={handleSend} {...dropHandlers}>
                            {dragging && <div className="qst-drop-overlay" aria-hidden="true">{DETAIL_TEXT.dropHere}</div>}
                            <div className="qst-chat-bar__compose">
                                <div className="qst-chat-bar__hint" id="attachment-hint">{DETAIL_TEXT.attachHint}</div>
                                {files.length > 0 && <ul className="qst-selected-files" aria-label="Прикреплённые файлы">
                                    {files.map((file, index) => <li key={`${file.name}-${index}`}>
                                        <FileTypeIcon name={file.name} />
                                        <span className="qst-selected-files__name" title={file.name}>{file.name}</span>
                                        <span className="qst-selected-files__size">{formatFileSize(file.size)}</span>
                                        <button type="button" disabled={sending} aria-label={DETAIL_TEXT.remove(file.name)}
                                            onClick={() => removeFile(index)}>×</button>
                                    </li>)}
                                </ul>}
                                {uploadProgress !== null && <div className="qst-upload-progress">
                                    <progress max={100} value={uploadProgress} aria-label={DETAIL_TEXT.uploading(uploadProgress)} />
                                    <span aria-live="polite">{DETAIL_TEXT.uploading(uploadProgress)}</span>
                                </div>}
                                <input ref={fileInputRef} type="file" multiple hidden accept={ATTACHMENT_ACCEPT}
                                    aria-label="Вложения" onChange={selectFiles} disabled={isBusy} />
                                <textarea
                                    disabled={isBusy}
                                    className="qst-chat-bar__input"
                                    placeholder="Сообщение…"
                                    aria-label="Сообщение"
                                    title="Ctrl+Enter — отправить"
                                    value={msgText}
                                    onChange={handleTextareaInput}
                                    onKeyDown={handleKeyDown}
                                    maxLength={3000}
                                    rows={1}
                                />
                            </div>
                            <div className="qst-chat-actions" ref={actionsRef}
                                onBlur={event => {
                                    if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setActionsOpen(false);
                                }}>
                                <button ref={actionsToggleRef} type="button" className="qst-chat-actions__toggle"
                                    aria-label="Действия с вопросом" aria-expanded={actionsOpen}
                                    aria-controls="question-actions" disabled={isBusy}
                                    onClick={() => setActionsOpen(open => !open)}>
                                    <Icon name={actionsOpen ? 'x' : 'plus'} size={22} />
                                </button>
                                <div id="question-actions" className={`qst-chat-actions__panel${actionsOpen ? ' qst-chat-actions__panel--open' : ''}`}>
                                    <button type="button" className="qst-chat-bar__close" disabled={isBusy || files.length >= MAX_ATTACHMENTS}
                                        aria-describedby="attachment-hint" onClick={() => {
                                            fileInputRef.current?.click();
                                            setActionsOpen(false);
                                            actionsToggleRef.current?.focus();
                                        }}>Прикрепить</button>
                                    <button type="button" className="qst-chat-bar__close" disabled={isBusy}
                                        title="Закрыть вопрос" onClick={() => {
                                            setActionsOpen(false);
                                            actionsToggleRef.current?.focus();
                                            setCloseError('');
                                            setCloseConfirmOpen(true);
                                        }}>
                                        {closing ? '…' : 'Закрыть'}
                                    </button>
                                </div>
                            </div>
                            <button
                                type="submit"
                                className="qst-chat-bar__send"
                                aria-label={sending ? 'Отправка…' : 'Отправить'}
                                disabled={isBusy || !hasMessage}
                            >
                                <span className="qst-chat-bar__send-label">{sending ? '…' : 'Отправить'}</span>
                                <span className="qst-chat-bar__send-icon" aria-hidden="true">
                                    {sending ? '…' : <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                                        <path d="m5 12 7-7 7 7M12 5v14" />
                                    </svg>}
                                </span>
                            </button>
                        </form>
                    )}
                </>
            )}
        </div>
    );
}
