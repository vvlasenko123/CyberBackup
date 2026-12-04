import { ErrorPage } from './ErrorPage/ErrorPage';

const NOT_FOUND_TEXT = {
    title: 'Эта страница не существует.',
    description: 'Возможно, ссылка устарела или в адресе опечатка.',
} as const;

const NotFound = () => (
    <ErrorPage code="404" title={NOT_FOUND_TEXT.title} description={NOT_FOUND_TEXT.description} />
);

export default NotFound;
