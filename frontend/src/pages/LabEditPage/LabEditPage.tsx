import { useEffect, useState } from 'react';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { DEFAULT_FLAG_TEMPLATE, FLAG_MODE, type FlagMode } from '../../components/LaboratoryFlagSettings/flagSettings';
import LabWizard from '../../features/labWizard/LabWizard';
import { LabWizardSkeleton } from '../../features/labWizard/LabWizardSkeleton';
import { toLocalInput, toPayload, type Difficulty, type WizardState } from '../../features/labWizard/labWizardModel';
import { applyManualChange, type LabManual, type ManualChange } from '../../features/labManual/labManual';

const EDIT_TEXT = {
    loadError: 'Не удалось загрузить лабораторную работу. Проверьте соединение и попробуйте снова.',
    saveError: 'Не удалось сохранить изменения. Введённое сохранено — попробуйте ещё раз.',
    manualFailed: 'Текст работы сохранён, но методичку изменить не удалось. Попробуйте сохранить ещё раз.',
} as const;

type TeacherLabDetail = {
    groupIds?: string[];
    restrictToGroups?: boolean;
    id: string;
    title: string;
    shortDescription: string;
    description: string;
    narrative: string;
    goal: string;
    environmentUrl: string | null;
    credentials: string | null;
    difficulty: Difficulty;
    block: string;
    maxPoints: number;
    hasFlag: boolean;
    hasExpectedFlag: boolean;
    flagMode?: FlagMode;
    flagTemplate?: string | null;
    hasFlagSecret?: boolean;
    isPublished: boolean;
    sortOrder: number;
    deadlineAtUtc: string | null;
    hints?: { id: string | null; orderNumber: number; title: string | null; text: string; penaltyPoints: number }[];
    manual?: LabManual | null;
};

type Loaded = { state: WizardState; hasExpectedFlag: boolean; personalWithSecret: boolean; blocks: string[]; manual: LabManual | null };

function toState(lab: TeacherLabDetail): WizardState {
    return {
        form: {
            title: lab.title, shortDescription: lab.shortDescription ?? '', block: lab.block, difficulty: lab.difficulty,
            maxPoints: String(lab.maxPoints), description: lab.description ?? '', narrative: lab.narrative ?? '', goal: lab.goal ?? '',
            environmentUrl: lab.environmentUrl ?? '', credentials: lab.credentials ?? '', groupIds: lab.groupIds ?? [],
            restrictToGroups: lab.restrictToGroups ?? false, deadline: toLocalInput(lab.deadlineAtUtc), isPublished: lab.isPublished,
            sortOrder: lab.sortOrder ?? 0,
        },
        // Подсказки приходят с идентификаторами: правка обновляет их, а не удаляет
        hints: (lab.hints ?? []).slice().sort((a, b) => a.orderNumber - b.orderNumber).map(hint => ({
            id: hint.id, key: hint.id ?? `saved-${hint.orderNumber}`, title: hint.title ?? '', text: hint.text, penalty: String(hint.penaltyPoints),
        })),
        flag: {
            hasFlag: lab.hasFlag, flagMode: lab.flagMode ?? FLAG_MODE.static, expectedFlag: '',
            flagTemplate: lab.flagTemplate ?? DEFAULT_FLAG_TEMPLATE,
        },
    };
}

/** Правка работы теми же шагами, что и создание (макет m12). */
const LabEditPage = () => {
    const { labId = '' } = useParams<{ labId: string }>();
    const navigate = useNavigate();
    const location = useLocation();
    // Работа создана, а методичка не загрузилась: мастер создания привёл сюда, чтобы приложить файл снова
    const createdWithoutManual = (location.state as { manualError?: string } | null)?.manualError ?? null;
    const [loaded, setLoaded] = useState<Loaded | null>(null);
    const [loading, setLoading] = useState(true);
    const [loadError, setLoadError] = useState<ApiErrorInfo | null>(null);
    const [attempt, setAttempt] = useState(0);
    const [saving, setSaving] = useState(false);
    const [saveError, setSaveError] = useState<ApiErrorInfo | string | null>(createdWithoutManual);

    useEffect(() => {
        const controller = new AbortController();
        Promise.all([
            axiosInstance.get<TeacherLabDetail>(`/public/api/v1/teacher/laboratories/${labId}`, { signal: controller.signal }),
            axiosInstance.get<string[]>('/public/api/v1/teacher/laboratories/blocks', { signal: controller.signal })
                .catch(() => ({ data: [] as string[] })),
        ]).then(([labRes, blocksRes]) => {
            const lab = labRes.data;
            setLoaded({
                state: toState(lab),
                hasExpectedFlag: lab.hasExpectedFlag,
                personalWithSecret: lab.flagMode === FLAG_MODE.personal && Boolean(lab.hasFlagSecret),
                blocks: blocksRes.data,
                manual: lab.manual ?? null,
            });
            setLoadError(null);
        }).catch(err => {
            const info = parseApiError(err, { fallback: EDIT_TEXT.loadError });
            if (!info.isCancelled && !controller.signal.aborted) setLoadError(info);
        }).finally(() => { if (!controller.signal.aborted) setLoading(false); });
        return () => controller.abort();
    }, [labId, attempt]);

    const save = async (state: WizardState, manual: ManualChange) => {
        if (saving) return false;
        setSaving(true);
        setSaveError(null);
        try {
            await axiosInstance.put(`/public/api/v1/teacher/laboratories/${labId}`, toPayload(state));
            try {
                await applyManualChange(labId, manual);
            } catch (err) {
                const info = parseApiError(err, { fallback: EDIT_TEXT.manualFailed });
                setSaveError({ ...info, message: info.message === EDIT_TEXT.manualFailed ? info.message : `${EDIT_TEXT.manualFailed} ${info.message}` });
                return false;
            }
            navigate(`/labs/${labId}`);
            return true;
        } catch (err) {
            setSaveError(parseApiError(err, { fallback: EDIT_TEXT.saveError }));
            return false;
        } finally {
            setSaving(false);
        }
    };

    if (loading) return <LabWizardSkeleton />;
    if (!loaded) return <div className="lwz-page">
        <ErrorBanner error={loadError ?? EDIT_TEXT.loadError} onRetry={() => { setLoading(true); setAttempt(value => value + 1); }} />
    </div>;

    return <LabWizard mode="edit" labId={labId} initial={loaded.state} hasExpectedFlag={loaded.hasExpectedFlag}
        savedPersonalLabId={loaded.personalWithSecret ? labId : null} blocks={loaded.blocks} initialManual={loaded.manual}
        saving={saving} saveError={saveError} onSave={save} onCancel={() => navigate(`/labs/${labId}`)} />;
};

export default LabEditPage;
