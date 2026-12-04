import { useEffect, useId, useState } from 'react';
import axiosInstance from '../../utils/axiosInstance';
import GroupPicker from '../GroupPicker/GroupPicker';
import './LaboratoryGroups.css';

type Group = { id: string; name: string };
type Props = {
    groupIds: string[];
    restricted: boolean;
    disabled?: boolean;
    invalid?: boolean;
    describedBy?: string;
    /** Класс подписи «Группы», чтобы она совпадала с подписями соседних полей формы */
    labelClassName?: string;
    onChange: (groupIds: string[], restricted: boolean) => void;
};

const TEXT = {
    label: 'Группы',
    all: 'Все группы',
    placeholder: 'Выберите группы',
    unavailable: (id: string) => `Недоступная группа (${id})`,
    loadError: 'Не удалось загрузить группы.',
    retry: 'Повторить',
    empty: 'Нет доступных групп. Обратитесь к администратору.',
    help: 'Выберите хотя бы одну группу.',
};

/** Кому назначить работу: «Все группы» или выбранные группы преподавателя (мастер работы, копирование). */
export default function LaboratoryGroups({ groupIds, restricted, disabled, invalid, describedBy, labelClassName, onChange }: Props) {
    const id = useId();
    const [groups, setGroups] = useState<Group[]>([]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState(false);
    const [attempt, setAttempt] = useState(0);

    useEffect(() => {
        let active = true;
        setLoading(true);
        setError(false);
        axiosInstance.get<Group[]>('/public/api/v1/teacher/groups')
            .then(response => { if (active) setGroups(response.data); })
            .catch(() => { if (active) setError(true); })
            .finally(() => { if (active) setLoading(false); });
        return () => { active = false; };
    }, [attempt]);

    // Сохранённая группа, которой нет в списке (чужая или удалённая), остаётся видна и её можно снять
    const options = [...groups, ...groupIds.filter(groupId => !groups.some(g => g.id === groupId))
        .map(groupId => ({ id: groupId, name: TEXT.unavailable(groupId) }))];

    return (
        <div className="laboratory-groups">
            <span className={labelClassName ?? 'laboratory-groups__label'} id={`${id}-label`}>{TEXT.label}</span>
            <GroupPicker
                label={TEXT.label}
                labelledBy={`${id}-label`}
                options={options}
                selected={restricted ? groupIds : []}
                allOption={{ label: TEXT.all, selected: !restricted, onSelect: () => onChange([], false) }}
                // Снятая последняя группа возвращает работу всем — как раньше
                onChange={selected => onChange(selected, selected.length > 0)}
                placeholder={TEXT.placeholder}
                loading={loading}
                emptyText={error ? undefined : TEXT.empty}
                disabled={disabled}
                invalid={invalid}
                describedBy={describedBy}
            />
            {error && <div className="laboratory-groups__error" role="alert">
                {TEXT.loadError} <button type="button" onClick={() => setAttempt(value => value + 1)} disabled={disabled}>{TEXT.retry}</button>
            </div>}
            {restricted && groupIds.length === 0 && <p className="laboratory-groups-help">{TEXT.help}</p>}
        </div>
    );
}
