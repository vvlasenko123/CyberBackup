import { describe, expect, it } from 'vitest';
import { parseCredentials } from './labDetailText';

describe('parseCredentials', () => {
    it.each([
        ['guest / guest', { login: 'guest', password: 'guest' }],
        ['admin:Secr3t!', { login: 'admin', password: 'Secr3t!' }],
        ['Логин: student, пароль: neo-123', { login: 'student', password: 'neo-123' }],
        ['login=root password=toor', { login: 'root', password: 'toor' }],
    ])('splits %s', (raw, expected) => expect(parseCredentials(raw)).toEqual(expected));

    it('keeps free text as is', () => {
        expect(parseCredentials('Спросите у преподавателя на паре')).toBeNull();
        expect(parseCredentials('https://stand.example.test')).toBeNull();
    });
});
