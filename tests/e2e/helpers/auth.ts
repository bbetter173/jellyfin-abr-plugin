import { Page } from '@playwright/test';

const JELLYFIN_URL = process.env.JELLYFIN_URL || 'http://localhost:8096';
const TEST_USER = process.env.JELLYFIN_TEST_USER || 'admin';
const TEST_PASS = process.env.JELLYFIN_TEST_PASS || 'admin';

export async function loginToJellyfin(page: Page): Promise<string> {
    const resp = await page.request.post(`${JELLYFIN_URL}/Users/AuthenticateByName`, {
        headers: {
            'Content-Type': 'application/json',
            'X-Emby-Authorization': 'MediaBrowser Client="Playwright", Device="E2ETest", DeviceId="playwright-e2e", Version="1.0"',
        },
        data: {
            Username: TEST_USER,
            Pw: TEST_PASS,
        },
    });
    const body = await resp.json();
    return body.AccessToken as string;
}

export async function getItemsWithAbr(page: Page, token: string): Promise<string[]> {
    // Search for movie items that might have ABR content
    const resp = await page.request.get(`${JELLYFIN_URL}/Items`, {
        headers: { 'X-MediaBrowser-Token': token },
        params: {
            IncludeItemTypes: 'Movie',
            Recursive: 'true',
            Limit: '10',
        },
    });
    const body = await resp.json();
    const items = (body.Items || []) as Array<{ Id: string }>;

    // Check each item for ABR availability
    const abrItems: string[] = [];
    for (const item of items) {
        const infoResp = await page.request.get(`${JELLYFIN_URL}/api/abr/${item.Id}/info`, {
            headers: { 'X-MediaBrowser-Token': token },
        });
        if (infoResp.ok()) {
            const info = await infoResp.json();
            if (info.available) abrItems.push(item.Id);
        }
    }
    return abrItems;
}
