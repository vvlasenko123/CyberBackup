import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { AccountShell } from './AccountShell';
import { SHELL_TEXT } from './shellText';

/**
 * Скелетон формы экранов доступа: заголовок, подзаголовок, поля и кнопка на своих местах (без сдвига раскладки).
 * Используется и как заглушка ленивого маршрута, и пока проверяется ссылка из письма
 */
export function RecoveryFormSkeleton({ fields = 1, label = SHELL_TEXT.loading }: { fields?: number; label?: string }) {
    return (
        <SkeletonRegion label={label} className="recovery-skeleton">
            <Skeleton width="70%" height={32} className="recovery-skeleton__title" />
            <Skeleton width="90%" height={16} />
            <Skeleton width="60%" height={16} className="recovery-skeleton__subtitle" />
            {Array.from({ length: fields }, (_, i) => (
                <div className="recovery-skeleton__field" key={i}>
                    <Skeleton width={110} height={14} />
                    <Skeleton height={48} />
                </div>
            ))}
            <Skeleton height={48} className="recovery-skeleton__button" />
        </SkeletonRegion>
    );
}

export default function RecoveryPageFallback({ fields = 1 }: { fields?: number }) {
    return (
        <AccountShell>
            <RecoveryFormSkeleton fields={fields} />
        </AccountShell>
    );
}
