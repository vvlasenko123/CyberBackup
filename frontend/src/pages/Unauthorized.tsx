import { Link } from 'react-router-dom';
import { ErrorPage } from './ErrorPage/ErrorPage';

const UNAUTHORIZED_TEXT = {
    title: 'Доступ запрещён.',
    description: 'У вас нет прав для просмотра этой страницы.',
    switchAccount: 'Войти под другой учётной записью',
} as const;

const Unauthorized = () => (
    <ErrorPage
        code="401"
        title={UNAUTHORIZED_TEXT.title}
        description={UNAUTHORIZED_TEXT.description}
        secondary={<Link to="/logout" className="error-page__secondary">{UNAUTHORIZED_TEXT.switchAccount}</Link>}
    />
);

export default Unauthorized;
