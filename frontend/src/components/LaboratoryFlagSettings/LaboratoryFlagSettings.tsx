import { useId, useState } from 'react';
import FlagSecretPanel from './FlagSecretPanel';
import ForeignFlagAttempts from './ForeignFlagAttempts';
import {
    FLAG_MODE, FLAG_TEXT, flagSettingsErrors,
    type FlagMode, type FlagSettingsValue,
} from './flagSettings';
import './LaboratoryFlagSettings.css';

type Props = {
    value: FlagSettingsValue;
    onChange: (value: FlagSettingsValue) => void;
    disabled?: boolean;
    /** У сохранённой работы уже есть общий флаг — поле можно оставить пустым */
    hasExpectedFlag?: boolean;
    /** Работа сохранена в персональном режиме и у неё есть секрет — показываем секрет и сдачи чужого флага */
    savedPersonalLabId?: string | null;
    /** Показать ошибки всех полей, например после попытки сохранить */
    showErrors?: boolean;
    classNames: { section: string; title: string; label: string; input: string };
};

export default function LaboratoryFlagSettings({
    value, onChange, disabled, hasExpectedFlag = false, savedPersonalLabId, showErrors = false, classNames,
}: Props) {
    const id = useId();
    const [touched, setTouched] = useState<{ expectedFlag?: boolean; flagTemplate?: boolean }>({});
    const errors = flagSettingsErrors(value, hasExpectedFlag);
    const set = <K extends keyof FlagSettingsValue>(key: K, next: FlagSettingsValue[K]) => onChange({ ...value, [key]: next });
    const personal = value.flagMode === FLAG_MODE.personal;
    const expectedFlagError = (showErrors || touched.expectedFlag) ? errors.expectedFlag : undefined;
    const templateError = (showErrors || touched.flagTemplate) ? errors.flagTemplate : undefined;
    const showSecret = Boolean(value.hasFlag && personal && savedPersonalLabId);

    return (
        <section className={`${classNames.section} lab-flag-settings`} aria-labelledby={`${id}-title`}>
            <p className={classNames.title} id={`${id}-title`}>{FLAG_TEXT.section}</p>

            <label className="lab-flag-toggle">
                <input type="checkbox" checked={value.hasFlag} disabled={disabled}
                    onChange={event => set('hasFlag', event.target.checked)} />
                {FLAG_TEXT.hasFlag}
            </label>

            {value.hasFlag && (
                <>
                    <fieldset className="lab-flag-modes" disabled={disabled}>
                        <legend className={classNames.label}>{FLAG_TEXT.modeLegend}</legend>
                        {([
                            [FLAG_MODE.static, FLAG_TEXT.staticMode, FLAG_TEXT.staticHint],
                            [FLAG_MODE.personal, FLAG_TEXT.personalMode, FLAG_TEXT.personalHint],
                        ] as [FlagMode, string, string][]).map(([mode, title, hint]) => (
                            <label key={mode} className={`lab-flag-mode${value.flagMode === mode ? ' lab-flag-mode--active' : ''}`}>
                                <input type="radio" name={`${id}-mode`} value={mode} checked={value.flagMode === mode}
                                    onChange={() => set('flagMode', mode)} aria-describedby={`${id}-mode-${mode}`} />
                                <span className="lab-flag-mode-text">
                                    <span className="lab-flag-mode-title">{title}</span>
                                    <span className="lab-flag-mode-hint" id={`${id}-mode-${mode}`}>{hint}</span>
                                </span>
                            </label>
                        ))}
                    </fieldset>

                    {!personal && (
                        <div className="lab-flag-field">
                            <label className={`${classNames.label}${hasExpectedFlag ? '' : ` ${classNames.label}--required`}`}
                                htmlFor={`${id}-expected`}>
                                {FLAG_TEXT.expectedFlag}
                            </label>
                            <input id={`${id}-expected`} className={`${classNames.input} lab-flag-input`}
                                value={value.expectedFlag} disabled={disabled} autoComplete="off" spellCheck={false}
                                placeholder={hasExpectedFlag ? FLAG_TEXT.expectedFlagKeep : 'NEO{...}'}
                                aria-invalid={Boolean(expectedFlagError)}
                                aria-describedby={expectedFlagError ? `${id}-expected-error` : undefined}
                                onChange={event => set('expectedFlag', event.target.value)}
                                onBlur={() => setTouched(previous => ({ ...previous, expectedFlag: true }))} />
                            {expectedFlagError && <p className="lab-flag-error" id={`${id}-expected-error`}>{expectedFlagError}</p>}
                        </div>
                    )}

                    {personal && (
                        <div className="lab-flag-field">
                            <label className={`${classNames.label} ${classNames.label}--required`} htmlFor={`${id}-template`}>
                                {FLAG_TEXT.template}
                            </label>
                            <input id={`${id}-template`} className={`${classNames.input} lab-flag-input lab-flag-mono`}
                                value={value.flagTemplate} disabled={disabled} autoComplete="off" spellCheck={false}
                                maxLength={100}
                                aria-invalid={Boolean(templateError)}
                                aria-describedby={`${id}-template-hint${templateError ? ` ${id}-template-error` : ''}`}
                                onChange={event => set('flagTemplate', event.target.value)}
                                onBlur={() => setTouched(previous => ({ ...previous, flagTemplate: true }))} />
                            <p className="lab-flag-hint" id={`${id}-template-hint`}>{FLAG_TEXT.templateHint}</p>
                            {templateError && <p className="lab-flag-error" id={`${id}-template-error`}>{templateError}</p>}
                            {!savedPersonalLabId && <p className="lab-flag-note">{FLAG_TEXT.secretAfterSave}</p>}
                        </div>
                    )}

                    {showSecret && savedPersonalLabId && (
                        <>
                            <FlagSecretPanel labId={savedPersonalLabId} />
                            <ForeignFlagAttempts labId={savedPersonalLabId} />
                        </>
                    )}
                </>
            )}
        </section>
    );
}
