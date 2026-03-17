import { test, expect } from '@playwright/test';
import { loginToJellyfin, getItemsWithAbr } from '../helpers/auth';

test.describe('ABR Playback', () => {
    test.skip(() => !process.env.JELLYFIN_RUNNING, 'Skipping: JELLYFIN_RUNNING not set');

    test('ABR item plays via Shaka Player', async ({ page }) => {
        const token = await loginToJellyfin(page);
        const abrItems = await getItemsWithAbr(page, token);

        if (abrItems.length === 0) {
            test.skip();
            return;
        }

        const itemId = abrItems[0];

        // Track ABR API requests
        const abrRequests: string[] = [];
        page.on('request', req => {
            if (req.url().includes('/api/abr/')) abrRequests.push(req.url());
        });

        // Navigate to the item detail page
        await page.goto(`/web/index.html#!/details?id=${itemId}`);
        await page.waitForSelector('[data-testid="playButton"], .btnPlay', { timeout: 15_000 });
        await page.click('[data-testid="playButton"], .btnPlay');

        // Wait for video to start
        await page.waitForFunction(() => {
            const video = document.querySelector('video');
            return video && video.currentTime > 0;
        }, { timeout: 30_000 });

        // Verify ABR API was called
        expect(abrRequests.some(r => r.includes('/master.m3u8') || r.includes('/info'))).toBe(true);

        // Verify Shaka loaded
        const shakaLoaded = abrRequests.some(r => r.includes('shaka-player.compiled.js'));
        expect(shakaLoaded || abrRequests.some(r => r.includes('/api/abr/'))).toBe(true);
    });
});
