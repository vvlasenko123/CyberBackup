import { useState } from 'react';
import { EyeIcon, EyeOffIcon } from '../../components/Icons';
import { RECOVERY_TEXT } from './recoveryText';

interface PasswordFieldProps {
    id: string;
    label: string;
    value: string;
    onChange: (value: string) => void;
    /** Подсказка политики под полем; заменяется ошибкой, если она есть. */
    hint?: string;
    error?: string;
    autoFocus?: boolean;
    disabled?: boolean;
}

/** Поле нового пароля по макету стр. 35: показ пароля по кнопке-глазу, подсказка или ошибка под полем. */
export function PasswordField({ id, label, value, onChange, hint, error, autoFocus, disabled }: PasswordFieldProps) {
    const [visible, setVisible] = useState(false);
    const noteId = `${id}-note`;
    const note = error ?? hint;

    return (
        <div className="password-field recovery-field">
            <label className="input-label" htmlFor={id}>{label}</label>
            <div className="password-input-wrapper">
                <input
                    id={id}
                    type={visible ? 'text' : 'password'}
                    value={value}
                    onChange={event => onChange(event.target.value)}
                    autoComplete="new-password"
                    autoCapitalize="none"
                    autoCorrect="off"
                    spellCheck={false}
                    className={`password-input${error ? ' recovery-input--error' : ''}`}
                    aria-invalid={error ? true : undefined}
                    aria-describedby={note ? noteId : undefined}
                    autoFocus={autoFocus}
                    disabled={disabled}
                />
                <button
                    type="button"
                    className="password-toggle"
                    aria-label={visible ? RECOVERY_TEXT.hidePassword : RECOVERY_TEXT.showPassword}
                    aria-pressed={visible}
                    onClick={() => setVisible(current => !current)}
                >
                    {visible ? <EyeOffIcon size={16} /> : <EyeIcon size={16} />}
                </button>
            </div>
            {note && (
                <p id={noteId} className={error ? 'recovery-note recovery-note--error' : 'recovery-note'}>{note}</p>
            )}
        </div>
    );
}
