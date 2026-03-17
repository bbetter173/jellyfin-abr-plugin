import { test, expect } from '@playwright/test';
import { loginToJellyfin } from '../helpers/auth';

const JELLYFIN_URL = process.env.JELLYFIN_URL || 'http://localhost:8096';

test.describe('Fallback Playback', () => {
    test.skip(() => !process.env.JELLYFIN_RUNNING, 'Skipping: JELLYFIN_RUNNING not set');

    test('Non-ABR item plays without /api/abr/ requests', async ({ page }) => {
        const token = await loginToJellyfin(page);

        // Get items that do NOT have ABR
        const itemsResp = await page.request.get(`${JELLYFIN_URL}/Items`, {
            headers: { 'X-MediaBrowser-Token': token },
            params: { IncludeItemTypes: 'Movie', Recursive: 'true', Limit: '20' },
        });
        const items = ((await itemsResp.json()).Items || []) as Array<{ Id: string }>;

        let nonAbrItemId: string | null = null;
        for (const item of items) {
            const infoResp = await page.request.get(`${JELLYFIN_URL}/api/abr/${item.Id}/info`, {
                headers: { 'X-MediaBrowser-Token': token },
            });
            if (!infoResp.ok()) {
                nonAbrItemId = item.Id;
                break;
            }
        }

        if (!nonAbrItemId) {
            test.skip();
            return;
        }

        const abrRequests: string[] = [];
        page.on('request', req => {
            if (req.url().includes('/api/abr/') && !req.url().includes('/info')) {
                abrRequests.push(req.url());
            }
        });

        await page.goto(`/web/index.html#!/details?id=${nonAbrItemId}`);
        await page.click('[data-testid="playButton"], .btnPlay');
        await page.waitForTimeout(5_000);

        // Should NOT have ABR manifest requests
        expect(abrRequests.filter(r => r.includes('master.m3u8')).length).toBe(0);
    });
});
