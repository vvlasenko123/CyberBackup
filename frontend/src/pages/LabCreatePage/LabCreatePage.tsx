import { useEffect, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import LabWizard from '../../features/labWizard/LabWizard';
import { emptyState, toPayload, type WizardState } from '../../features/labWizard/labWizardModel';
import { applyManualChange, type ManualChange } from '../../features/labManual/labManual';

const CREATE_TEXT = {
    failed: 'Не удалось создать лабораторную работу. Введённое сохранено — попробуйте ещё раз.',
    manualFailed: 'Работа создана, но методичку загрузить не удалось. Приложите файл ещё раз и сохраните.',
} as const;

/** Новая работа по шагам (макет m12); `?group=<id>` из карточки группы сразу назначает её этой группе. */
const LabCreatePage = () => {
    const navigate = useNavigate();
    const [searchParams] = useSearchParams();
    const [initial] = useState(() => emptyState(searchParams.get('group')));
    const [blocks, setBlocks] = useState<string[]>([]);
    const [blocksLoading, setBlocksLoading] = useState(true);
    const [saving, setSaving] = useState(false);
    const [saveError, setSaveError] = useState<ApiErrorInfo | null>(null);

    useEffect(() => {
        const controller = new AbortController();
        axiosInstance.get<string[]>('/public/api/v1/teacher/laboratories/blocks', { signal: controller.signal })
            .then(res => setBlocks(res.data))
            .catch(() => { /* подсказки блоков необязательны */ })
            .finally(() => { if (!controller.signal.aborted) setBlocksLoading(false); });
        return () => controller.abort();
    }, []);

    const save = async (state: WizardState, manual: ManualChange) => {
        if (saving) return false;
        setSaving(true);
        setSaveError(null);
        try {
            const res = await axiosInstance.post<{ id: string }>('/public/api/v1/teacher/laboratories', toPayload(state));
            try {
                await applyManualChange(res.data.id, manual);
            } catch (err) {
                // Работа уже создана: повтор в мастере создал бы дубль, поэтому ведём на правку, где файл приложить снова
                const info = parseApiError(err, { fallback: CREATE_TEXT.manualFailed });
                const manualError = info.message === CREATE_TEXT.manualFailed ? info.message : `${CREATE_TEXT.manualFailed} ${info.message}`;
                navigate(`/labs/${res.data.id}/edit`, { state: { manualError } });
                return true;
            }
            navigate(`/labs/${res.data.id}`);
            return true;
        } catch (err) {
            setSaveError(parseApiError(err, { fallback: CREATE_TEXT.failed }));
            return false;
        } finally {
            setSaving(false);
        }
    };

    return <LabWizard mode="create" labId={null} initial={initial} blocks={blocks} blocksLoading={blocksLoading}
        saving={saving} saveError={saveError} onSave={save} onCancel={() => navigate('/labs')} />;
};

export default LabCreatePage;
