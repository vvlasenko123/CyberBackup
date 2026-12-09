import { AttachmentCard } from '../../components/AttachmentCard/AttachmentCard';
import { MANUAL_TEXT, type LabManual } from './labManual';
import './LabManualCard.css';

type Props = {
    manual: LabManual;
    /** Авторизованный маршрут файла: студенческий или преподавательский */
    url: string;
    /** Классы карточки страницы, чтобы методичка выглядела как соседние блоки */
    className: string;
    titleClassName: string;
    headingLevel?: 'h2' | 'h3';
};

/** Блок «Методичка» в карточке работы: имя, размер, «Предпросмотр» и «Скачать». */
export default function LabManualCard({ manual, url, className, titleClassName, headingLevel = 'h3' }: Props) {
    const Heading = headingLevel;
    const titleId = `lab-manual-title-${manual.id}`;

    return <section className={`${className} lab-manual`} aria-labelledby={titleId}>
        <Heading className={titleClassName} id={titleId}>{MANUAL_TEXT.title}</Heading>
        <p className="lab-manual__note">{MANUAL_TEXT.note}</p>
        <AttachmentCard file={manual} url={url} />
    </section>;
}
