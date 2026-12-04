/// <reference types="vite/client" />

interface ImportMetaEnv {
    readonly VITE_API_BASE_URL?: string;
    /** CB-11: версия сборки в телеметрии фронтенда (например, 1.4.0+abc1234) */
    readonly VITE_APP_VERSION?: string;
    /** CB-11: доля сессий, отправляющих Web Vitals (0..1, по умолчанию 0.2) */
    readonly VITE_TELEMETRY_VITALS_SAMPLE_RATE?: string;
    /** CB-11: доля сессий, отправляющих ошибки JavaScript (0..1, по умолчанию 1) */
    readonly VITE_TELEMETRY_ERROR_SAMPLE_RATE?: string;
}

interface ImportMeta {
    readonly env: ImportMetaEnv;
}
