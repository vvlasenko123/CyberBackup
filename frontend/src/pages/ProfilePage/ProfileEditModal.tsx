import React, { useCallback, useEffect, useId, useRef, useState } from 'react';
import { Icon } from '../../components/Icon';
import {
    ABOUT_MAX_LENGTH,
    AVATAR_HINT,
    AVATAR_TYPES,
    deleteAvatar,
    describeError,
    normalizeAbout,
    toForm,
    updateMyProfile,
    uploadAvatar,
    validateAvatar,
    validateProfile,
    type Profile,
    type ProfileErrors,
    type ProfileForm,
} from '../../features/profile/profileApi';
import { PROFILE_TEXT as T } from './profileText';

type Props = {
    profile: Profile;
    initials: string;
    avatarUrl: string | null;
    onClose: () => void;
    onSaved: (profile: Profile) => void;
    /** avatarUpdatedAt после загрузки (с самим файлом для мгновенного показа) или null после удаления */
    onAvatarChanged: (avatarUpdatedAt: string | null, file?: File) => void;
};

type AvatarState =
    | { status: 'idle' }
    | { status: 'uploading'; progress: number; file: File; preview: string | null }
    | { status: 'deleting' }
    | { status: 'done'; message: string }
    | { status: 'error'; message: string; retry: { kind: 'upload'; file: File } | { kind: 'delete' } | null };

const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), textarea:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])';

const createPreview = (file: File) => (typeof URL.createObjectURL === 'function' ? URL.createObjectURL(file) : null);
const releasePreview = (url: string | null) => {
    if (url && typeof URL.revokeObjectURL === 'function') URL.revokeObjectURL(url);
};

export const ProfileEditModal: React.FC<Props> = ({ profile, initials, avatarUrl, onClose, onSaved, onAvatarChanged }) => {
    const [form, setForm] = useState<ProfileForm>(() => toForm(profile));
    const [errors, setErrors] = useState<ProfileErrors>({});
    const [saving, setSaving] = useState(false);
    const [submitError, setSubmitError] = useState('');
    const [avatar, setAvatar] = useState<AvatarState>({ status: 'idle' });
    const dialogRef = useRef<HTMLFormElement>(null);
    const fileRef = useRef<HTMLInputElement>(null);
    const phoneRef = useRef<HTMLInputElement>(null);
    const telegramRef = useRef<HTMLInputElement>(null);
    const aboutRef = useRef<HTMLTextAreaElement>(null);
    const mounted = useRef(true);
    const ids = useId();
    const id = (name: string) => `${ids}-${name}`;

    const avatarBusy = avatar.status === 'uploading' || avatar.status === 'deleting';
    const busy = saving || avatarBusy;

    // Фокус внутрь диалога при открытии, блокировка прокрутки фона, возврат фокуса при закрытии
    useEffect(() => {
        mounted.current = true;
        const previouslyFocused = document.activeElement as HTMLElement | null;
        const previousOverflow = document.body.style.overflow;
        document.body.style.overflow = 'hidden';
        fieldRefsPhoneFocus(dialogRef.current);
        return () => {
            mounted.current = false;
            document.body.style.overflow = previousOverflow;
            if (previouslyFocused && document.contains(previouslyFocused)) previouslyFocused.focus();
        };
    }, []);

    // Превью загружаемого файла освобождается при смене состояния и закрытии
    const uploadPreview = avatar.status === 'uploading' ? avatar.preview : null;
    useEffect(() => () => releasePreview(uploadPreview), [uploadPreview]);

    const requestClose = useCallback(() => {
        if (!busy) onClose();
    }, [busy, onClose]);

    const handleKeyDown = (e: React.KeyboardEvent<HTMLFormElement>) => {
        if (e.key === 'Escape') {
            e.stopPropagation();
            requestClose();
            return;
        }
        if (e.key !== 'Tab' || !dialogRef.current) return;
        const focusable = Array.from(dialogRef.current.querySelectorAll<HTMLElement>(FOCUSABLE))
            .filter(el => !el.hidden && el.getAttribute('aria-hidden') !== 'true');
        if (focusable.length === 0) return;
        const first = focusable[0];
        const last = focusable[focusable.length - 1];
        if (e.shiftKey && document.activeElement === first) {
            e.preventDefault();
            last.focus();
        } else if (!e.shiftKey && document.activeElement === last) {
            e.preventDefault();
            first.focus();
        }
    };

    const set = (key: keyof ProfileForm, value: string) => {
        setForm(prev => ({ ...prev, [key]: value }));
        setErrors(prev => ({ ...prev, [key]: undefined }));
    };

    const startUpload = async (file: File) => {
        setAvatar({ status: 'uploading', progress: 0, file, preview: createPreview(file) });
        try {
            const updatedAt = await uploadAvatar(file, {
                onProgress: progress => {
                    if (mounted.current) {
                        setAvatar(prev => (prev.status === 'uploading' ? { ...prev, progress } : prev));
                    }
                },
            });
            onAvatarChanged(updatedAt, file);
            if (mounted.current) setAvatar({ status: 'done', message: T.photoUpdated });
        } catch (error) {
            const described = describeError(error);
            if (mounted.current) {
                setAvatar({
                    status: 'error',
                    message: described.message,
                    retry: described.retryable ? { kind: 'upload', file } : null,
                });
            }
        }
    };

    const startDelete = async () => {
        setAvatar({ status: 'deleting' });
        try {
            await deleteAvatar();
            onAvatarChanged(null);
            if (mounted.current) setAvatar({ status: 'done', message: T.photoDeleted });
        } catch (error) {
            const described = describeError(error);
            if (mounted.current) {
                setAvatar({ status: 'error', message: described.message, retry: described.retryable ? { kind: 'delete' } : null });
            }
        }
    };

    const handleFile = (e: React.ChangeEvent<HTMLInputElement>) => {
        const file = e.target.files?.[0];
        e.target.value = '';
        if (!file) return;
        const error = validateAvatar(file);
        if (error) {
            setAvatar({ status: 'error', message: error, retry: null });
            return;
        }
        void startUpload(file);
    };

    const retryAvatar = () => {
        if (avatar.status !== 'error' || !avatar.retry) return;
        if (avatar.retry.kind === 'upload') void startUpload(avatar.retry.file);
        else void startDelete();
    };

    const focusField = (field: keyof ProfileErrors) => {
        if (field === 'phone') phoneRef.current?.focus();
        else if (field === 'telegram') telegramRef.current?.focus();
        else if (field === 'about') aboutRef.current?.focus();
    };

    const handleSubmit = async (e: React.FormEvent) => {
        e.preventDefault();
        if (saving) return;
        const nextErrors = validateProfile(form);
        const firstInvalid = (['phone', 'telegram', 'about'] as const).find(field => nextErrors[field]);
        if (firstInvalid) {
            setErrors(nextErrors);
            focusField(firstInvalid);
            return;
        }
        setSaving(true);
        setSubmitError('');
        try {
            const saved = await updateMyProfile(form, profile.vk);
            onSaved(saved);
        } catch (error) {
            const described = describeError(error);
            if (!mounted.current) return;
            setSaving(false);
            if (described.field && described.field !== 'avatar') {
                setErrors(prev => ({ ...prev, [described.field as string]: described.message }));
                setSubmitError(T.fixField);
                focusField(described.field);
            } else {
                setSubmitError(T.saveFailed(described.message));
            }
        }
    };

    const aboutLength = normalizeAbout(form.about).length;
    const aboutOver = aboutLength > ABOUT_MAX_LENGTH;
    const shownAvatar = avatar.status === 'uploading' ? (avatar.preview ?? avatarUrl) : avatar.status === 'deleting' ? null : avatarUrl;
    const hasAvatar = Boolean(profile.avatarUpdatedAt);

    const avatarMessage = (() => {
        switch (avatar.status) {
            case 'uploading': return T.photoUploading(avatar.progress);
            case 'deleting': return T.photoDeleting;
            case 'done': return avatar.message;
            case 'error': return avatar.message;
            default: return `${AVATAR_HINT}. ${T.photoSavedImmediately}`;
        }
    })();

    const describedBy = (name: keyof ProfileForm, hint?: boolean) =>
        [errors[name] ? id(`${name}-error`) : null, hint ? id(`${name}-hint`) : null].filter(Boolean).join(' ') || undefined;

    return (
        <div className="profile-modal" role="presentation" onMouseDown={e => e.target === e.currentTarget && requestClose()}>
            <form
                ref={dialogRef}
                className="profile-modal__dialog"
                role="dialog"
                aria-modal="true"
                aria-labelledby={id('title')}
                aria-busy={busy}
                onSubmit={handleSubmit}
                onKeyDown={handleKeyDown}
                noValidate
            >
                <div className="profile-modal__head">
                    <h2 id={id('title')} className="profile-modal__title">{T.modalTitle}</h2>
                    <button type="button" className="profile-modal__close" onClick={requestClose} aria-label={T.close} disabled={busy}>
                        <Icon name="x" size={18} />
                    </button>
                </div>

                <div className="profile-modal__avatar-row">
                    <div className={`profile-avatar profile-avatar--md${avatarBusy ? ' profile-avatar--busy' : ''}`}>
                        {shownAvatar ? <img src={shownAvatar} alt="" width={72} height={72} decoding="async" /> : <span aria-hidden="true">{initials}</span>}
                        {avatar.status === 'uploading' && (
                            <span
                                className="profile-avatar__progress"
                                role="progressbar"
                                aria-label={T.photoUploadingLabel}
                                aria-valuemin={0}
                                aria-valuemax={100}
                                aria-valuenow={avatar.progress}
                                style={{ '--progress': `${avatar.progress * 3.6}deg` } as React.CSSProperties}
                            />
                        )}
                    </div>
                    <div className="profile-modal__avatar-actions">
                        <div className="profile-modal__avatar-buttons">
                            <button
                                type="button"
                                className="profile-btn profile-btn--ghost"
                                onClick={() => fileRef.current?.click()}
                                disabled={avatarBusy}
                                aria-describedby={id('avatar-status')}
                            >
                                <Icon name="upload" size={15} /> {hasAvatar ? T.replacePhoto : T.uploadPhoto}
                            </button>
                            {hasAvatar && (
                                <button type="button" className="profile-btn profile-btn--text profile-btn--danger" onClick={() => void startDelete()} disabled={avatarBusy}>
                                    {T.deletePhoto}
                                </button>
                            )}
                        </div>
                        <span
                            id={id('avatar-status')}
                            className={`profile-field__hint${avatar.status === 'error' ? ' profile-field__hint--error' : ''}${avatar.status === 'done' ? ' profile-field__hint--success' : ''}`}
                            role={avatar.status === 'error' ? 'alert' : 'status'}
                        >
                            {avatar.status === 'error' && <Icon name="alertCircle" size={13} />}
                            {avatarMessage}
                        </span>
                        {avatar.status === 'error' && avatar.retry && (
                            <button type="button" className="profile-btn profile-btn--text profile-modal__retry" onClick={retryAvatar}>
                                {T.retry}
                            </button>
                        )}
                        <input
                            ref={fileRef}
                            type="file"
                            accept={AVATAR_TYPES.join(',')}
                            onChange={handleFile}
                            hidden
                            tabIndex={-1}
                            aria-label={T.photoFileLabel}
                            data-testid="avatar-input"
                        />
                    </div>
                </div>

                <div className="profile-modal__grid">
                    <div className="profile-field">
                        <label className="profile-field__label" htmlFor={id('name')}>{T.fullName}</label>
                        <input id={id('name')} className="profile-field__input" value={profile.fullName} disabled aria-describedby={id('name-hint')} />
                        <span id={id('name-hint')} className="profile-field__hint">{T.fullNameHint}</span>
                    </div>

                    <div className="profile-field">
                        <label className="profile-field__label" htmlFor={id('email')}>{T.email}</label>
                        <input id={id('email')} className="profile-field__input" value={profile.email} disabled aria-describedby={id('email-hint')} />
                        <span id={id('email-hint')} className="profile-field__hint">{T.emailHint}</span>
                    </div>

                    <div className="profile-field">
                        <label className="profile-field__label" htmlFor={id('phone')}>{T.phone}</label>
                        <input
                            ref={phoneRef}
                            id={id('phone')}
                            name="phone"
                            className={`profile-field__input${errors.phone ? ' profile-field__input--error' : ''}`}
                            type="tel"
                            inputMode="tel"
                            autoComplete="tel"
                            placeholder={T.phonePlaceholder}
                            maxLength={32}
                            value={form.phone}
                            onChange={e => set('phone', e.target.value)}
                            aria-invalid={!!errors.phone}
                            aria-describedby={describedBy('phone')}
                        />
                        {errors.phone && <span id={id('phone-error')} className="profile-field__hint profile-field__hint--error">{errors.phone}</span>}
                    </div>

                    <div className="profile-field">
                        <label className="profile-field__label" htmlFor={id('telegram')}>{T.telegram}</label>
                        <input
                            ref={telegramRef}
                            id={id('telegram')}
                            name="telegram"
                            className={`profile-field__input${errors.telegram ? ' profile-field__input--error' : ''}`}
                            autoComplete="off"
                            autoCapitalize="none"
                            spellCheck={false}
                            placeholder={T.telegramPlaceholder}
                            maxLength={64}
                            value={form.telegram}
                            onChange={e => set('telegram', e.target.value)}
                            aria-invalid={!!errors.telegram}
                            aria-describedby={describedBy('telegram')}
                        />
                        {errors.telegram && <span id={id('telegram-error')} className="profile-field__hint profile-field__hint--error">{errors.telegram}</span>}
                    </div>

                    <div className="profile-field profile-field--wide">
                        <label className="profile-field__label" htmlFor={id('about')}>{T.aboutTitle}</label>
                        <textarea
                            ref={aboutRef}
                            id={id('about')}
                            name="about"
                            className={`profile-field__input profile-field__textarea${errors.about || aboutOver ? ' profile-field__input--error' : ''}`}
                            rows={4}
                            placeholder={T.aboutPlaceholder}
                            value={form.about}
                            onChange={e => set('about', e.target.value)}
                            aria-invalid={!!errors.about || aboutOver}
                            aria-describedby={describedBy('about', true)}
                        />
                        <span className={`profile-field__hint profile-field__counter${aboutOver ? ' profile-field__hint--error' : ''}`}>
                            <span id={id('about-error')} className="profile-field__counter-error">{errors.about ?? ''}</span>
                            <span id={id('about-hint')} aria-label={T.aboutCounter(aboutLength, ABOUT_MAX_LENGTH)}>
                                {aboutLength} / {ABOUT_MAX_LENGTH}
                            </span>
                        </span>
                    </div>
                </div>

                {submitError && (
                    <div className="profile-modal__error" role="alert">
                        <Icon name="alertCircle" size={16} />
                        <span>{submitError}</span>
                    </div>
                )}

                <div className="profile-modal__footer">
                    <button type="button" className="profile-btn profile-btn--ghost" onClick={requestClose} disabled={busy}>
                        {T.cancel}
                    </button>
                    <button type="submit" className="profile-btn profile-btn--primary" disabled={saving} aria-disabled={saving}>
                        {saving ? <><span className="profile-spinner" aria-hidden="true" /> {T.saving}</> : T.save}
                    </button>
                </div>
            </form>
        </div>
    );
};

/** Первое редактируемое поле — телефон; если его нет, первый доступный элемент диалога. */
function fieldRefsPhoneFocus(dialog: HTMLFormElement | null) {
    if (!dialog) return;
    const target = dialog.querySelector<HTMLElement>('input[name="phone"]') ?? dialog.querySelector<HTMLElement>(FOCUSABLE);
    target?.focus();
}
