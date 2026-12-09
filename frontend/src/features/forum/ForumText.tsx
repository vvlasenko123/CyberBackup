import { LinkifiedText } from '../../components/LinkifiedText/LinkifiedText';

/** Текст форума: общий безопасный вывод ссылок плюс оформление форума (.forum-text). */
export function ForumText({ text, className = '' }: { text: string; className?: string }) {
    return <LinkifiedText text={text} className={`forum-text ${className}`.trim()} />;
}
