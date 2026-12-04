import { describe, expect, it } from 'vitest';
import { isLinkErrorCode, readLinkToken } from './recoveryApi';

const TOKEN = 'AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcd';

describe('readLinkToken', () => {
    it('reads the token from the fragment first', () => {
        expect(readLinkToken(`#token=${TOKEN}`, '?token=other-token-value-123456')).toBe(TOKEN);
    });
    it('falls back to the query string', () => {
        expect(readLinkToken('', `?token=${TOKEN}`)).toBe(TOKEN);
    });
    it.each(['', '#token=', '#token=short', '#token=<script>alert(1)</script>xxxxxxxxxxxx'])('rejects %s', hash => {
        expect(readLinkToken(hash, '')).toBeNull();
    });
});

describe('isLinkErrorCode', () => {
    it('recognises link failures only', () => {
        expect(isLinkErrorCode('auth.link_expired')).toBe(true);
        expect(isLinkErrorCode('auth.rate_limited')).toBe(false);
    });
});
