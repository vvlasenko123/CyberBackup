import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import './UsersPage.css';

const COLUMNS = ['Пользователь', 'Роль', 'Группа', 'Статус'];

/** Таблица пользователей в разметке итоговой (m07): те же колонки и высоты строк, без скачка после загрузки. */
export function UsersTableSkeleton({ rows = 10 }: { rows?: number }) {
    return <SkeletonRegion className="users-table-card" label="Загрузка пользователей">
        <table className="users-table users-table--m07">
            <thead><tr>{COLUMNS.map(title => <th key={title} scope="col">{title}</th>)}<th /></tr></thead>
            <tbody>
                {Array.from({ length: rows }, (_, i) => <tr key={i}>
                    <td>
                        <span className="users-person__name"><Skeleton text width={170} /></span>
                        <span className="users-person__email"><Skeleton text width={130} /></span>
                    </td>
                    <td><Skeleton width={96} height={24} /></td>
                    <td><Skeleton text width={64} /></td>
                    <td><Skeleton text width={80} /></td>
                    <td><div className="users-row-actions"><Skeleton width={96} height={36} /><Skeleton width={36} height={36} /></div></td>
                </tr>)}
            </tbody>
        </table>
    </SkeletonRegion>;
}

/** Заглушка ленивого чанка: панель вкладок, фильтры и таблица тех же размеров. */
export function UsersPageSkeleton() {
    return <div className="users-page">
        <div className="users-toolbar" aria-hidden="true">
            <div className="users-tabs"><Skeleton width={360} height={40} /></div>
            <div className="users-toolbar__actions"><Skeleton width={170} height={40} /><Skeleton width={210} height={40} /></div>
        </div>
        <div className="users-filters" aria-hidden="true"><Skeleton width={320} height={44} /><Skeleton width={200} height={44} /></div>
        <UsersTableSkeleton />
    </div>;
}
