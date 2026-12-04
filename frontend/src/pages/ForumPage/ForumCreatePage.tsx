import { useEffect, useId, useRef, useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { Icon } from '../../components/Icon';
import { fieldError, parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { Skeleton } from '../../components/Skeleton/Skeleton';
import {
    FORUM_LIMITS, createTopic, getLaboratoryOptions, looksLikeFlag,
    type ForumLaboratoryOption,
} from '../../features/forum/forumApi';
import { FORUM_TEXT, TOPIC_DRAFT_KEY, drafts } from './forumCopy';
import './ForumPage.css';

type Draft = { title: string; body: string; laboratoryId: string };
type FieldErrors = Partial<Record<keyof Draft, string>>;

function readDraft(): Draft {
    try {
        const parsed = JSON.parse(drafts.read(TOPIC_DRAFT_KEY) || '{}') as Partial<Draft>;
        return {
            title: typeof parsed.title === 'string' ? parsed.title : '',
            body: typeof parsed.body === 'string' ? parsed.body : '',
            laboratoryId: typeof parsed.laboratoryId === 'string' ? parsed.laboratoryId : '',
        };
    } catch {
        return { title: '', body: '', laboratoryId: '' };
    }
}

function validate(draft: Draft): FieldErrors {
    const errors: FieldErrors = {};
    const title = draft.title.trim();
    const body = draft.body.trim();
    if (title.length < FORUM_LIMITS.titleMin || title.length > FORUM_LIMITS.titleMax) errors.title = FORUM_TEXT.titleTooShort;
    else if (looksLikeFlag(title)) errors.title = FORUM_TEXT.flagInText;
    if (!body) errors.body = FORUM_TEXT.bodyRequired;
    else if (looksLikeFlag(body)) errors.body = FORUM_TEXT.flagInText;
    return errors;
}

export default function ForumCreatePage() {
    const navigate = useNavigate();
    const [draft, setDraft] = useState<Draft>(readDraft);
    const [restored] = useState(() => Boolean(draft.title || draft.body));
    const [errors, setErrors] = useState<FieldErrors>({});
    const [formError, setFormError] = useState<ApiErrorInfo | null>(null);
    const [sending, setSending] = useState(false);
    const sendingRef = useRef(false);
    const [labs, setLabs] = useState<ForumLaboratoryOption[] | null>(null);
    const [labsFailed, setLabsFailed] = useState(false);
    const titleId = useId();
    const bodyId = useId();
    const labId = useId();
    const labLabelId = useId();

    useEffect(() => {
        const controller = new AbortController();
        getLaboratoryOptions(controller.signal)
            .then(setLabs)
            .catch(error => { if (!parseApiError(error).isCancelled) setLabsFailed(true); });
        return () => controller.abort();
    }, []);

    useEffect(() => {
        drafts.write(TOPIC_DRAFT_KEY, draft.title || draft.body || draft.laboratoryId ? JSON.stringify(draft) : '');
    }, [draft]);

    const update = (field: keyof Draft, value: string) => {
        setDraft(prev => ({ ...prev, [field]: value }));
        if (errors[field]) setErrors(prev => ({ ...prev, [field]: undefined }));
    };

    const submit = async (event: FormEvent) => {
        event.preventDefault();
        if (sendingRef.current) return;
        const found = validate(draft);
        setErrors(found);
        if (Object.values(found).some(Boolean)) return;
        sendingRef.current = true;
        setSending(true);
        setFormError(null);
        try {
            const { id } = await createTopic({
                title: draft.title.trim(),
                body: draft.body.trim(),
                laboratoryId: draft.laboratoryId || null,
            });
            drafts.write(TOPIC_DRAFT_KEY, '');
            navigate(`/forum/${id}`, { replace: true });
        } catch (error) {
            const info = parseApiError(error, { fallback: FORUM_TEXT.createError });
            // Ошибки, привязанные к полю, показываем у поля; остальное — баннером с кодом обращения
            const server: FieldErrors = {
                title: fieldError(info, 'title'),
                body: fieldError(info, 'body'),
                laboratoryId: info.code === 'forum.laboratory_invalid' ? info.message : fieldError(info, 'laboratoryId'),
            };
            if (Object.values(server).some(Boolean)) setErrors(prev => ({ ...prev, ...server }));
            else setFormError(info);
        } finally {
            sendingRef.current = false;
            setSending(false);
        }
    };

    const describe = (field: keyof Draft, hintId?: string) =>
        [errors[field] ? `${field}-error` : null, hintId].filter(Boolean).join(' ') || undefined;

    return (
        <div className="forum-page">
            <Link to="/forum" className="forum-back"><Icon name="chevronLeft" size={14} /> {FORUM_TEXT.backToList}</Link>
            <form className="forum-form" onSubmit={submit} noValidate aria-labelledby="forum-create-title">
                <h2 id="forum-create-title" className="forum-topic__title">{FORUM_TEXT.createTitle}</h2>
                <p className="forum-note">{FORUM_TEXT.publicNotice}</p>
                {restored && <p className="forum-hint">{FORUM_TEXT.draftRestored}</p>}

                <div className="forum-field">
                    <label htmlFor={titleId} className="forum-label">{FORUM_TEXT.titleLabel}</label>
                    <input id={titleId} className="forum-input" maxLength={FORUM_LIMITS.titleMax} value={draft.title}
                        placeholder={FORUM_TEXT.titlePlaceholder}
                        aria-invalid={errors.title ? true : undefined} aria-describedby={describe('title')}
                        onChange={event => update('title', event.target.value)} />
                    <div className="forum-form__row">
                        {errors.title ? <p id="title-error" className="forum-field-error">{errors.title}</p> : <span />}
                        <span className="forum-counter">{FORUM_TEXT.counter(draft.title.length, FORUM_LIMITS.titleMax)}</span>
                    </div>
                </div>

                <div className="forum-field">
                    <label htmlFor={labId} id={labLabelId} className="forum-label">{FORUM_TEXT.labLabel}</label>
                    {labs === null && !labsFailed ? (
                        <Skeleton height={44} />
                    ) : (
                        <CustomSelect id={labId} className="forum-select" value={draft.laboratoryId}
                            disabled={labsFailed} aria-invalid={Boolean(errors.laboratoryId)}
                            aria-labelledby={labLabelId} aria-describedby={describe('laboratoryId')}
                            onChange={value => update('laboratoryId', value)}
                            options={[{ value: '', label: FORUM_TEXT.noLab }, ...(labs ?? []).map(option => ({ value: option.id, label: option.title }))]} />
                    )}
                    {labsFailed && <p className="forum-hint">{FORUM_TEXT.labsUnavailable}</p>}
                    {errors.laboratoryId && <p id="laboratoryId-error" className="forum-field-error">{errors.laboratoryId}</p>}
                </div>

                <div className="forum-field">
                    <label htmlFor={bodyId} className="forum-label">{FORUM_TEXT.bodyLabel}</label>
                    <textarea id={bodyId} className="forum-input forum-textarea" rows={8} maxLength={FORUM_LIMITS.bodyMax}
                        value={draft.body} placeholder={FORUM_TEXT.bodyPlaceholder}
                        aria-invalid={errors.body ? true : undefined} aria-describedby={describe('body')}
                        onChange={event => update('body', event.target.value)} />
                    <div className="forum-form__row">
                        {errors.body ? <p id="body-error" className="forum-field-error">{errors.body}</p> : <span />}
                        <span className="forum-counter">{FORUM_TEXT.counter(draft.body.length, FORUM_LIMITS.bodyMax)}</span>
                    </div>
                </div>

                <ErrorBanner error={formError} />
                <div className="forum-form__actions">
                    <Link to="/forum" className="forum-btn forum-btn--secondary">{FORUM_TEXT.cancel}</Link>
                    <button type="submit" className="forum-btn forum-btn--primary" disabled={sending}>
                        {sending ? FORUM_TEXT.publishing : FORUM_TEXT.publish}
                    </button>
                </div>
            </form>
        </div>
    );
}
