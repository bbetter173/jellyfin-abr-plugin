import { test, expect, beforeEach, mock } from "bun:test";
import { readFileSync } from "fs";
import { join } from "path";
import vm from "vm";

const source = readFileSync(join(import.meta.dir, "../../src/client/shaka-abr-player.js"), "utf8");

let currentFetchMock;

function createBrowserGlobals() {
    return {
        window: {
            ApiClient: {
                accessToken: () => 'test-token-123'
            }
        },
        document: {
            createElement: (tag) => {
                if (tag === 'video') {
                    return {
                        play: () => Promise.resolve(),
                        pause: () => {},
                        src: '',
                        currentTime: 0,
                        duration: 0,
                        paused: true,
                        muted: false,
                        volume: 1,
                        playbackRate: 1,
                        buffered: { length: 0, start: () => 0, end: () => 0 }
                    };
                }
                return {};
            },
            querySelector: () => null,
            head: { appendChild: () => {} },
            readyState: 'complete'
        },
        fetch: (...args) => currentFetchMock(...args),
        shaka: {
            Player: class {
                attach() { return Promise.resolve(); }
                load() { return Promise.resolve(); }
                unload() { return Promise.resolve(); }
                destroy() { return Promise.resolve(); }
                configure() {}
                getNetworkingEngine() {
                    return { registerRequestFilter: () => {} };
                }
                getAudioLanguagesAndRoles() {
                    return [{ language: 'en', role: '' }];
                }
                selectAudioLanguage() {}
                addEventListener() {}
            }
        },
        ApiClient: { accessToken: () => 'test-token-123' }
    };
}

function createPlayerContext() {
    const context = vm.createContext(createBrowserGlobals());
    vm.runInContext(source, context);
    return context.ShakaAbrPlayer;
}

let ShakaAbrPlayer;

beforeEach(() => {
    currentFetchMock = mock(() => Promise.resolve({ ok: true, json: () => Promise.resolve({ available: true }) }));
    ShakaAbrPlayer = createPlayerContext();
});

test("canPlayItem returns true for ABR items", async () => {
    currentFetchMock = mock(() => Promise.resolve({
        ok: true,
        json: () => Promise.resolve({ available: true })
    }));
    ShakaAbrPlayer = createPlayerContext();
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    const result = await player.canPlayItem({ Id: 'test-item-1' });
    expect(result).toBe(true);
});

test("canPlayItem returns false for non-ABR items (404)", async () => {
    currentFetchMock = mock(() => Promise.resolve({
        ok: false,
        status: 404
    }));
    ShakaAbrPlayer = createPlayerContext();
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    const result = await player.canPlayItem({ Id: 'test-item-no-abr' });
    expect(result).toBe(false);
});

test("canPlayItem returns false on network error", async () => {
    currentFetchMock = mock(() => Promise.reject(new Error("Network error")));
    ShakaAbrPlayer = createPlayerContext();
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    const result = await player.canPlayItem({ Id: 'error-item' });
    expect(result).toBe(false);
});

test("canPlayItem caches responses", async () => {
    let callCount = 0;
    currentFetchMock = mock(() => {
        callCount++;
        return Promise.resolve({
            ok: true,
            json: () => Promise.resolve({ available: true })
        });
    });
    ShakaAbrPlayer = createPlayerContext();
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    await player.canPlayItem({ Id: 'cached-item' });
    await player.canPlayItem({ Id: 'cached-item' });
    expect(callCount).toBe(1);
});

test("canPlayItem returns false for missing item", async () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    const result = await player.canPlayItem(null);
    expect(result).toBe(false);
});

test("canPlayItem returns false for item without Id", async () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    const result = await player.canPlayItem({});
    expect(result).toBe(false);
});

test("canPlayMediaType returns true for 'video'", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    expect(player.canPlayMediaType('video')).toBe(true);
    expect(player.canPlayMediaType('Video')).toBe(true);
    expect(player.canPlayMediaType('VIDEO')).toBe(true);
});

test("canPlayMediaType returns false for non-video types", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    expect(player.canPlayMediaType('audio')).toBe(false);
    expect(player.canPlayMediaType('image')).toBe(false);
    expect(player.canPlayMediaType('')).toBe(false);
    expect(player.canPlayMediaType(null)).toBe(false);
});

test("player has all required interface methods", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    const methods = [
        'play', 'stop', 'destroy', 'currentSrc', 'canPlayMediaType', 'canPlayItem',
        'currentTime', 'duration', 'paused', 'isMuted', 'volume', 'bufferedRanges',
        'pause', 'unpause', 'setVolume', 'setMute', 'seek', 'setPlaybackRate',
        'setAudioStreamIndex', 'getDeviceProfile'
    ];
    for (const method of methods) {
        expect(typeof player[method]).toBe('function');
    }
});

test("player has correct metadata properties", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    expect(player.name).toBe('Shaka ABR Player');
    expect(player.type).toBe('mediaplayer');
    expect(player.id).toBe('shaka-abr-player');
    expect(player.priority).toBe(2);
});

test("state queries return sensible defaults when not playing", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    expect(player.currentSrc()).toBeNull();
    expect(player.currentTime()).toBe(0);
    expect(player.duration()).toBe(0);
    expect(player.paused()).toBe(true);
    expect(player.isMuted()).toBe(false);
    expect(player.volume()).toBe(1);
    expect(player.bufferedRanges()).toEqual([]);
});

test("destroy clears player state", async () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    await player.destroy();
    expect(player.currentSrc()).toBeNull();
    expect(player.paused()).toBe(true);
});

test("stop without destroyPlayer clears current source", async () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    // Simulate having a player
    player._player = { unload: () => Promise.resolve() };
    await player.stop(false);
    expect(player.currentSrc()).toBeNull();
});

test("stop with destroyPlayer calls destroy", async () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._player = { unload: () => Promise.resolve(), destroy: () => Promise.resolve() };
    await player.stop(true);
    expect(player._player).toBeNull();
});

test("play rejects without item Id", async () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    try {
        await player.play({ item: {} });
        expect(true).toBe(false); // should not reach here
    } catch (err) {
        expect(err.message).toContain('Missing item Id');
    }
});

test("play rejects without loadShaka function", async () => {
    const player = new ShakaAbrPlayer('/api/abr', null);
    try {
        await player.play({ item: { Id: 'test' } });
        expect(true).toBe(false); // should not reach here
    } catch (err) {
        expect(err.message).toContain('Shaka loader');
    }
});

test("setVolume clamps values between 0 and 1", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = { volume: 1 };

    player.setVolume(0.5);
    expect(player._videoElement.volume).toBe(0.5);

    player.setVolume(1.5);
    expect(player._videoElement.volume).toBe(1);

    player.setVolume(-0.5);
    expect(player._videoElement.volume).toBe(0);
});

test("setVolume does nothing without video element", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player.setVolume(0.5); // should not throw
    expect(player._videoElement).toBeNull();
});

test("setMute toggles muted state", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = { muted: false };

    player.setMute(true);
    expect(player._videoElement.muted).toBe(true);

    player.setMute(false);
    expect(player._videoElement.muted).toBe(false);
});

test("pause pauses video element", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    let pauseCalled = false;
    player._videoElement = { pause: () => { pauseCalled = true; } };

    player.pause();
    expect(pauseCalled).toBe(true);
});

test("unpause plays video element", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    let playCalled = false;
    player._videoElement = { play: () => { playCalled = true; return Promise.resolve(); } };

    player.unpause();
    expect(playCalled).toBe(true);
});

test("seek sets currentTime in seconds", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = { currentTime: 0 };

    // 10 seconds = 100000000 ticks
    player.seek(100000000);
    expect(player._videoElement.currentTime).toBe(10);
});

test("setPlaybackRate sets playback rate", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = { playbackRate: 1 };

    player.setPlaybackRate(1.5);
    expect(player._videoElement.playbackRate).toBe(1.5);
});

test("setPlaybackRate ignores invalid rates", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = { playbackRate: 1 };

    player.setPlaybackRate(-1);
    expect(player._videoElement.playbackRate).toBe(1);

    player.setPlaybackRate(0);
    expect(player._videoElement.playbackRate).toBe(1);

    player.setPlaybackRate('invalid');
    expect(player._videoElement.playbackRate).toBe(1);
});

test("setAudioStreamIndex selects audio language", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    let selectedLanguage = null;
    let selectedRole = null;
    player._player = {
        getAudioLanguagesAndRoles: () => [
            { language: 'en', role: '' },
            { language: 'es', role: '' }
        ],
        selectAudioLanguage: (lang, role) => {
            selectedLanguage = lang;
            selectedRole = role;
        }
    };

    player.setAudioStreamIndex(1);
    expect(selectedLanguage).toBe('es');
    expect(selectedRole).toBe('');
});

test("setAudioStreamIndex ignores invalid indices", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._player = {
        getAudioLanguagesAndRoles: () => [{ language: 'en', role: '' }],
        selectAudioLanguage: () => { throw new Error('should not be called'); }
    };

    player.setAudioStreamIndex(99); // out of bounds
    // should not throw
});

test("getDeviceProfile returns valid profile", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    const profile = player.getDeviceProfile();

    expect(profile.MaxStreamingBitrate).toBe(100000000);
    expect(profile.DirectPlayProfiles).toBeDefined();
    expect(profile.DirectPlayProfiles.length).toBeGreaterThan(0);
    expect(profile.DirectPlayProfiles[0].Type).toBe('Video');
});

test("bufferedRanges returns empty array when no video element", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    const ranges = player.bufferedRanges();
    expect(ranges).toEqual([]);
});

test("bufferedRanges returns correct format", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = {
        buffered: {
            length: 2,
            start: (i) => i === 0 ? 0 : 10,
            end: (i) => i === 0 ? 5 : 15
        }
    };

    const ranges = player.bufferedRanges();
    expect(ranges.length).toBe(2);
    expect(ranges[0].start).toBe(0);
    expect(ranges[0].end).toBe(50000000); // 5 seconds in ticks
    expect(ranges[1].start).toBe(100000000); // 10 seconds in ticks
    expect(ranges[1].end).toBe(150000000); // 15 seconds in ticks
});

test("currentTime converts from ticks to seconds", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = { currentTime: 5 };

    const ticks = player.currentTime();
    expect(ticks).toBe(50000000); // 5 seconds = 50000000 ticks
});

test("duration converts from ticks to seconds", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = { duration: 120 };

    const ticks = player.duration();
    expect(ticks).toBe(1200000000); // 120 seconds = 1200000000 ticks
});

test("isMuted returns correct state", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = { muted: true };

    expect(player.isMuted()).toBe(true);

    player._videoElement.muted = false;
    expect(player.isMuted()).toBe(false);
});

test("isMuted returns false when no video element", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    expect(player.isMuted()).toBe(false);
});

test("volume returns correct value", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    player._videoElement = { volume: 0.75 };

    expect(player.volume()).toBe(0.75);
});

test("volume returns 1 when no video element", () => {
    const player = new ShakaAbrPlayer('/api/abr', () => Promise.resolve());
    expect(player.volume()).toBe(1);
});

test("constructor accepts custom apiBase", () => {
    const player = new ShakaAbrPlayer('/custom/api', () => Promise.resolve());
    expect(player._apiBase).toBe('/custom/api');
});

test("constructor uses default apiBase", () => {
    const player = new ShakaAbrPlayer(null, () => Promise.resolve());
    expect(player._apiBase).toBe('/api/abr');
});
