import { defineConfig, devices } from '@playwright/test';

const JELLYFIN_URL = process.env.JELLYFIN_URL || 'http://localhost:8096';

export default defineConfig({
    testDir: './tests',
    timeout: 60_000,
    retries: 1,
    use: {
        baseURL: JELLYFIN_URL,
        trace: 'on-first-retry',
        screenshot: 'only-on-failure',
        video: 'on-first-retry',
    },
    projects: [
        {
            name: 'chromium',
            use: { ...devices['Desktop Chrome'] },
        },
    ],
    // Only run if Jellyfin is actually running
    // Tests will skip gracefully if server unreachable
});
