# Implementation Plan — Jellyfin ABR Plugin

## Reference Documents

- `ABR_OUTPUT_FORMAT_SPEC.md` — Output format specification (directory structure,
  manifests, API contract, encoding pipeline requirements)

---

## Overview

This plugin enables ABR (Adaptive Bitrate) playback in Jellyfin for
pre-transcoded CMAF content. It consists of three components:

1. **Server Plugin** (C# .NET) — Discovers `.abr/` sidecar directories, serves
   manifests and segments via API endpoints, signals ABR availability to clients.
2. **Client Player** (JavaScript) — Shaka Player wrapper injected into
   jellyfin-web that claims playback for ABR-enabled items.
3. **Test Harness** — Dockerized Jellyfin instance, sample CMAF content
   generator, and end-to-end validation tooling.

---

## Phase 1: Project Scaffolding & Test Harness

### 1.1 Repository Structure

```
jellyfin-hls-encoding/
  ABR_OUTPUT_FORMAT_SPEC.md
  IMPLEMENTATION_PLAN.md
  docker/
    docker-compose.yml            # Jellyfin + plugin dev environment
    Dockerfile.plugin-build       # Builds the C# plugin
    jellyfin-config/              # Persisted Jellyfin config (gitignored contents)
    media/                        # Test media library mount point
  scripts/
    generate-test-content.sh      # Creates sample CMAF ABR content from a test video
    install-plugin.sh             # Copies built plugin DLL into Jellyfin's plugin dir
    validate-abr-structure.sh     # Validates .abr/ directory against spec
  src/
    server/                       # C# server plugin
      Jellyfin.Plugin.Abr/
        Jellyfin.Plugin.Abr.csproj
        Plugin.cs
        Configuration/
          PluginConfiguration.cs
          configPage.html
        Api/
          AbrController.cs
        Discovery/
          AbrDiscoveryService.cs
          AbrMediaSourceProvider.cs
        Manifest/
          ManifestRewriter.cs
    client/                       # JavaScript client player
      shaka-abr-player.js         # Shaka Player wrapper (injected into jellyfin-web)
      loader.js                   # Bootstrap script injected via File Transformation
  tests/
    server/
      Jellyfin.Plugin.Abr.Tests/
        Jellyfin.Plugin.Abr.Tests.csproj
        Discovery/
          AbrDiscoveryServiceTests.cs
        Manifest/
          ManifestRewriterTests.cs
        Api/
          AbrControllerTests.cs
    client/
      shaka-abr-player.test.js
    e2e/
      playwright.config.ts
      tests/
        abr-playback.spec.ts     # E2E: item with ABR plays via Shaka
        fallback-playback.spec.ts # E2E: item without ABR plays normally
        quality-switching.spec.ts # E2E: ABR switches between qualities
```

### 1.2 Docker Test Environment

**Goal:** One command (`docker compose up`) gives you a running Jellyfin
instance with the plugin installed and test media available.

#### `docker/docker-compose.yml`

```yaml
services:
  jellyfin:
    image: jellyfin/jellyfin:latest
    container_name: jellyfin-abr-dev
    ports:
      - "8096:8096"
    volumes:
      # Jellyfin config (persists between restarts)
      - ./jellyfin-config/config:/config
      - ./jellyfin-config/cache:/cache
      # Test media library
      - ./media:/media
      # Plugin output — built DLL gets placed here
      - ./jellyfin-config/plugins/Jellyfin.Plugin.Abr:/config/plugins/Jellyfin.Plugin.Abr
    environment:
      - JELLYFIN_PublishedServerUrl=http://localhost:8096
    restart: unless-stopped

  # Optional: file-transformation plugin (for JS injection method)
  # If not using file-transformation, the plugin falls back to
  # direct index.html modification.
```

#### Plugin Build Container (`docker/Dockerfile.plugin-build`)

Separate build container so developers don't need .NET SDK locally:

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY src/server/ .
RUN dotnet publish Jellyfin.Plugin.Abr/Jellyfin.Plugin.Abr.csproj \
    -c Release -o /out

FROM scratch AS export
COPY --from=build /out/*.dll /
```

Usage: `docker build -f docker/Dockerfile.plugin-build -o docker/jellyfin-config/plugins/Jellyfin.Plugin.Abr src/server/`

### 1.3 Test Content Generator

**`scripts/generate-test-content.sh`**

Generates a valid `.abr/` sidecar directory from any input video. Used to
populate `docker/media/` with test content.

Requirements:
- FFmpeg with libx264 and AAC support
- Shaka Packager (preferred) OR ffmpeg fMP4 output mode

What it produces:
```
docker/media/movies/Big Buck Bunny (2008)/
  Big Buck Bunny (2008).mp4           # Original (can be a short clip)
  Big Buck Bunny (2008).abr/
    master.m3u8
    manifest.mpd
    video/1080p/  (init.mp4, playlist.m3u8, seg-*.m4s)
    video/480p/   (init.mp4, playlist.m3u8, seg-*.m4s)
    audio/en/     (init.mp4, playlist.m3u8, seg-*.m4s)
```

The script should:
1. Accept input video path and output directory as arguments
2. Encode 2 video qualities (1080p, 480p) — enough to test ABR switching
3. Extract one audio track
4. Package as CMAF with aligned segments
5. Generate both HLS and DASH manifests
6. Validate output with `scripts/validate-abr-structure.sh`

### 1.4 ABR Structure Validator

**`scripts/validate-abr-structure.sh`**

Validates a `.abr/` directory against the spec. Checks:
- Required files exist (`master.m3u8`, `manifest.mpd`, at least one video quality, at least one audio track)
- Segment naming follows `seg-NNNNN.m4s` convention
- Init segments exist for each quality/language
- HLS playlists parse correctly (segment count matches files on disk)
- Segment counts match between video and audio tracks
- DASH MPD references valid paths

Exit code 0 = valid, non-zero = prints specific violations.

### 1.5 Deliverables — Phase 1

- [ ] Repository structure created
- [ ] `docker-compose.yml` boots Jellyfin and mounts media + plugin volumes
- [ ] `Dockerfile.plugin-build` compiles the C# plugin
- [ ] `generate-test-content.sh` produces valid ABR content from a test video
- [ ] `validate-abr-structure.sh` validates the generated content
- [ ] `install-plugin.sh` copies built DLL into the Docker volume and restarts Jellyfin
- [ ] README with quickstart instructions

---

## Phase 2: Server Plugin — Discovery & API

### 2.1 Plugin Skeleton

**`Plugin.cs`**

```csharp
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public override string Name => "ABR Playback";
    public override Guid Id => Guid.Parse("XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX");

    public Plugin(IApplicationPaths appPaths, IXmlSerializer serializer)
        : base(appPaths, serializer) { }

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.configPage.html"
            }
        };
    }
}
```

**`PluginConfiguration.cs`**

```csharp
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Whether ABR playback is enabled globally.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Sidecar directory suffix. Default: ".abr"
    /// </summary>
    public string SidecarSuffix { get; set; } = ".abr";

    /// <summary>
    /// Whether to inject the Shaka Player client script.
    /// Disable if using an external player client.
    /// </summary>
    public bool InjectClientScript { get; set; } = true;

    /// <summary>
    /// Preferred manifest format for clients: "hls" or "dash".
    /// The info endpoint exposes both, but this controls the default.
    /// </summary>
    public string PreferredFormat { get; set; } = "hls";
}
```

### 2.2 ABR Discovery Service

**`Discovery/AbrDiscoveryService.cs`**

Runs as `IHostedService`. On startup and library scan events, discovers
`.abr/` directories and builds an in-memory index.

```
IHostedService
  ├─ On startup: scan all library paths for *.abr/ directories
  ├─ On library scan event: re-scan affected paths
  └─ Maintains: Dictionary<Guid, AbrItemInfo> (itemId → ABR metadata)
```

**`AbrItemInfo` model:**

```csharp
public class AbrItemInfo
{
    public Guid ItemId { get; set; }
    public string AbrDirectoryPath { get; set; }     // Filesystem path to .abr/
    public bool HasHls { get; set; }                  // master.m3u8 exists
    public bool HasDash { get; set; }                 // manifest.mpd exists
    public List<VideoQuality> VideoQualities { get; set; }
    public List<AudioTrack> AudioTracks { get; set; }
}
```

Key behaviors:
- Resolves Jellyfin item ID from the parent media file path
- Parses `master.m3u8` to extract quality/bandwidth/codec metadata
- Caches results — only re-parses when filesystem mtime changes
- Thread-safe concurrent dictionary for lookups

### 2.3 ABR Media Source Provider

**`Discovery/AbrMediaSourceProvider.cs`**

Implements `IMediaSourceProvider`. When Jellyfin asks "what sources does this
item have?", this provider returns ABR sources alongside the original file.

```csharp
public class AbrMediaSourceProvider : IMediaSourceProvider
{
    public string Name => "ABR";

    public Task<IEnumerable<MediaSourceInfo>> GetMediaSources(
        BaseItem item, CancellationToken cancellationToken)
    {
        // 1. Look up item in AbrDiscoveryService's index
        // 2. If not found, return empty (no ABR for this item)
        // 3. If found, return one MediaSourceInfo per video quality
        //    with Protocol = MediaProtocol.Http
        //    and Path = /api/abr/{itemId}/master.m3u8
    }
}
```

Note: The media source provider tells Jellyfin "this item has additional
sources." The actual playback is handled by the injected Shaka Player on
the client side. The media source provider is primarily for Jellyfin's
internal bookkeeping and for clients that query available sources.

### 2.4 API Controller

**`Api/AbrController.cs`**

Implements the endpoints defined in `ABR_OUTPUT_FORMAT_SPEC.md` Section 4.

```csharp
[ApiController]
[Route("api/abr")]
public class AbrController : ControllerBase
{
    // GET /api/abr/{itemId}/info
    //   → Returns AbrItemInfo as JSON (qualities, audio tracks, availability)
    //   → 404 if no ABR content for this item
    //   → Used by client JS in canPlayItem() check

    // GET /api/abr/{itemId}/master.m3u8
    //   → Reads pre-generated master.m3u8 from disk
    //   → Rewrites relative paths to /api/abr/{itemId}/... URLs
    //   → Returns with Content-Type: application/vnd.apple.mpegurl

    // GET /api/abr/{itemId}/manifest.mpd
    //   → Same as above but for DASH
    //   → Returns with Content-Type: application/dash+xml

    // GET /api/abr/{itemId}/video/{quality}/playlist.m3u8
    //   → Reads variant playlist, rewrites segment URLs
    //   → Returns with Content-Type: application/vnd.apple.mpegurl

    // GET /api/abr/{itemId}/video/{quality}/init.mp4
    // GET /api/abr/{itemId}/video/{quality}/seg-{number}.m4s
    //   → Streams file from disk
    //   → Sets Cache-Control: immutable for segments

    // GET /api/abr/{itemId}/audio/{lang}/playlist.m3u8
    // GET /api/abr/{itemId}/audio/{lang}/init.mp4
    // GET /api/abr/{itemId}/audio/{lang}/seg-{number}.m4s
    //   → Same pattern as video
}
```

### 2.5 Manifest Rewriter

**`Manifest/ManifestRewriter.cs`**

Responsible for transforming relative paths in pre-generated manifests into
API-routed URLs. This is the abstraction layer that makes the future switch
to direct filesystem serving trivial.

```csharp
public class ManifestRewriter
{
    // Rewrites HLS master playlist paths
    // Input:  "video/1080p/playlist.m3u8"
    // Output: "/api/abr/{itemId}/video/1080p/playlist.m3u8"
    public string RewriteHlsMaster(string content, Guid itemId, string baseUrl);

    // Rewrites HLS variant/audio playlist segment paths
    // Input:  "seg-00001.m4s"
    // Output: "/api/abr/{itemId}/video/1080p/seg-00001.m4s"
    public string RewriteHlsPlaylist(string content, Guid itemId,
                                      string trackType, string trackName,
                                      string baseUrl);

    // Rewrites DASH MPD paths
    // Input:  initialization="video/1080p/init.mp4"
    // Output: initialization="/api/abr/{itemId}/video/1080p/init.mp4"
    public string RewriteDashMpd(string content, Guid itemId, string baseUrl);
}
```

The `baseUrl` parameter defaults to `/api/abr` but can be overridden in
plugin configuration for direct-serving scenarios.

### 2.6 Deliverables — Phase 2

- [ ] Plugin compiles and loads in Jellyfin (visible in admin dashboard)
- [ ] Configuration page allows enabling/disabling the plugin
- [ ] Discovery service finds `.abr/` directories on library scan
- [ ] `/api/abr/{itemId}/info` returns correct metadata for test content
- [ ] `/api/abr/{itemId}/master.m3u8` returns rewritten HLS manifest
- [ ] `/api/abr/{itemId}/manifest.mpd` returns rewritten DASH manifest
- [ ] Segment endpoints stream correct files with proper Content-Type headers
- [ ] Unit tests pass for discovery, manifest rewriting, and API responses

### 2.7 Verification

```bash
# After building and installing the plugin in Docker:

# 1. Check plugin loaded
curl http://localhost:8096/api/abr/{itemId}/info | jq .

# 2. Check HLS manifest serves and rewrites correctly
curl http://localhost:8096/api/abr/{itemId}/master.m3u8

# 3. Check a segment streams
curl -I http://localhost:8096/api/abr/{itemId}/video/1080p/seg-00000.m4s
# Should return Content-Type: video/mp4, 200 OK

# 4. Validate manifest with Apple's mediastreamvalidator (if on macOS)
mediastreamvalidator http://localhost:8096/api/abr/{itemId}/master.m3u8
```

---

## Phase 3: Client Player — Shaka Integration

### 3.1 Loader Script

**`src/client/loader.js`**

Injected into jellyfin-web via File Transformation plugin (preferred) or
direct `index.html` modification (fallback).

Responsibilities:
1. Lazy-load Shaka Player library (only when needed)
2. Register `ShakaAbrPlayer` with Jellyfin's plugin manager
3. Avoid loading Shaka on pages where playback won't happen

```javascript
// loader.js — injected into jellyfin-web
(function() {
    'use strict';

    const ABR_API_BASE = '/api/abr';
    let shakaLoaded = false;
    let shakaLoadPromise = null;

    function loadShaka() {
        if (shakaLoadPromise) return shakaLoadPromise;
        shakaLoadPromise = new Promise((resolve, reject) => {
            const script = document.createElement('script');
            // Shaka Player served from plugin's embedded resources
            // or a CDN (configurable)
            script.src = '/api/abr/static/shaka-player.compiled.js';
            script.onload = () => { shakaLoaded = true; resolve(); };
            script.onerror = reject;
            document.head.appendChild(script);
        });
        return shakaLoadPromise;
    }

    // ... ShakaAbrPlayer class definition
    // ... Registration with pluginManager
})();
```

### 3.2 Shaka ABR Player

**`src/client/shaka-abr-player.js`**

Full player implementation conforming to Jellyfin's `PluginType.MediaPlayer`
interface. Must implement all methods that `playbackManager` expects.

**Required interface methods** (derived from `htmlVideoPlayer/plugin.js`):

```
Core playback:
  play(options)              → Start playback with options.url, options.item
  stop(destroyPlayer)        → Stop playback, optionally destroy
  destroy()                  → Full cleanup

State queries:
  currentSrc()               → Current manifest URL
  canPlayMediaType(type)     → Returns true for 'video'
  canPlayItem(item, opts)    → Async check against /api/abr/{id}/info
  currentTime()              → Current playback position in seconds
  duration()                 → Total duration in seconds
  paused()                   → Boolean
  isMuted()                  → Boolean
  volume()                   → 0.0 - 1.0
  bufferedRanges()           → Array of {start, end} in seconds

Controls:
  pause()                    → Pause
  unpause()                  → Resume
  setVolume(val)             → Set volume
  setMute(mute)              → Mute/unmute
  seek(positionTicks)        → Seek to position
  setPlaybackRate(rate)      → Playback speed

Tracks:
  setAudioStreamIndex(idx)   → Switch audio track (language)
  setSubtitleStreamIndex(idx)→ Switch subtitle track
  getSubtitleOffset()        → Current subtitle offset
  setSubtitleOffset(offset)  → Adjust subtitle timing

Device profile:
  getDeviceProfile()         → Returns supported codecs/containers

Events (emitted via Jellyfin Events system):
  'timeupdate', 'playing', 'pause', 'unpause', 'volumechange',
  'waiting', 'error', 'click', 'dblclick', 'beginFetch', 'endFetch'
```

**ABR-specific behavior:**

```javascript
async canPlayItem(item, playOptions) {
    // Cache info responses to avoid repeated API calls
    try {
        const resp = await fetch(`${ABR_API_BASE}/${item.Id}/info`);
        if (!resp.ok) return false;
        const info = await resp.json();
        return info.available === true;
    } catch {
        return false;
    }
}

async play(options) {
    await loadShaka();

    const video = this._ensureVideoElement(options);
    this._player = new shaka.Player();
    await this._player.attach(video);

    this._player.configure({
        abr: {
            enabled: true,
            defaultBandwidthEstimate: 2_000_000
        },
        streaming: {
            bufferingGoal: 30,
            rebufferingGoal: 2,
            bufferBehind: 30
        }
    });

    // Prefer HLS (broader compat), fall back to DASH
    const manifestUrl = `${ABR_API_BASE}/${options.item.Id}/master.m3u8`;
    await this._player.load(manifestUrl);
}
```

### 3.3 Client Script Injection

Two supported injection methods (plugin auto-detects which to use):

**Method A: File Transformation Plugin (preferred)**

The C# plugin registers a transformation via reflection that injects a
`<script>` tag into `index.html` responses. Non-destructive, survives
Jellyfin updates.

**Method B: Direct index.html modification (fallback)**

If File Transformation is not installed, the plugin modifies
`index.html` on disk to add the script tag. Same pattern used by
intro-skipper and jellyscrub plugins.

The C# plugin serves the client JS files via an embedded resource endpoint:

```
GET /api/abr/static/loader.js
GET /api/abr/static/shaka-abr-player.js
GET /api/abr/static/shaka-player.compiled.js
```

### 3.4 Deliverables — Phase 3

- [ ] `loader.js` injects into jellyfin-web and registers the player
- [ ] Shaka Player lazy-loads only when an ABR item is selected
- [ ] `canPlayItem()` correctly identifies ABR vs non-ABR items
- [ ] ABR items play through Shaka with adaptive quality switching
- [ ] Non-ABR items fall through to default HtmlVideoPlayer unchanged
- [ ] Audio track switching works (language selection)
- [ ] Basic transport controls work (play, pause, seek, volume)
- [ ] Player emits all required events for Jellyfin's playback UI

### 3.5 Verification

Manual in Docker environment:
1. Open Jellyfin web UI at `http://localhost:8096`
2. Navigate to test movie with ABR content
3. Play → Verify Shaka Player loads (check browser DevTools network tab
   for `shaka-player.compiled.js` and `master.m3u8` requests)
4. Verify ABR switching by throttling network in DevTools
5. Navigate to a movie WITHOUT ABR content
6. Play → Verify default player handles it (no Shaka requests)

---

## Phase 4: End-to-End Testing

### 4.1 Playwright E2E Tests

Automated browser tests against the Dockerized Jellyfin instance.

**`tests/e2e/tests/abr-playback.spec.ts`**
- Boot Jellyfin via Docker Compose (or assume running)
- Navigate to ABR-enabled movie
- Click play
- Assert: network requests to `/api/abr/` endpoints
- Assert: video element is playing (currentTime advances)
- Assert: Shaka Player instance exists on window/DOM

**`tests/e2e/tests/fallback-playback.spec.ts`**
- Navigate to movie WITHOUT ABR content
- Click play
- Assert: NO requests to `/api/abr/` endpoints
- Assert: video plays via default player

**`tests/e2e/tests/quality-switching.spec.ts`**
- Play ABR movie
- Throttle network to low bandwidth
- Assert: player switches to lower quality (check Shaka's
  `getVariantTracks()` for active track changes)
- Remove throttle
- Assert: player switches back to higher quality

### 4.2 CI Pipeline

```yaml
# .github/workflows/ci.yml (or equivalent)
jobs:
  build-plugin:
    # Build C# plugin
    # Run unit tests

  e2e:
    needs: build-plugin
    # Start Docker Compose
    # Wait for Jellyfin healthy
    # Generate test content (or use pre-committed fixtures)
    # Run Playwright tests
    # Upload test artifacts (screenshots, videos on failure)
```

### 4.3 Deliverables — Phase 4

- [ ] Playwright tests pass for ABR playback, fallback, and quality switching
- [ ] CI pipeline builds plugin and runs all tests
- [ ] Test fixtures (small ABR content) committed or generated in CI

---

## Phase 5: Polish & Hardening

### 5.1 Error Handling

- Graceful fallback if `.abr/` directory is corrupt or incomplete
- Client player falls back to default if Shaka fails to load
- API returns appropriate error codes (404 for missing items, 500 for
  parse failures)
- Logging at appropriate levels (Info for discovery, Warn for fallback,
  Error for failures)

### 5.2 Performance

- Segment responses use `FileStreamResult` with `enableRangeProcessing: true`
- Manifest responses are cached in memory (invalidated on filesystem change)
- Shaka Player bundle is served with long cache headers
- Consider `SendFileAsync` / `PhysicalFile()` for zero-copy segment serving

### 5.3 Configuration UI

Admin dashboard page showing:
- List of items with detected ABR content
- Per-item ABR status (qualities, audio tracks, segment count)
- Global enable/disable toggle
- Sidecar suffix configuration
- Client injection method status

### 5.4 Deliverables — Phase 5

- [ ] Error handling covers all failure modes with graceful fallback
- [ ] Segment serving uses efficient file streaming
- [ ] Configuration page shows ABR inventory
- [ ] Plugin documentation (install, configure, encode content)

---

## Development Workflow

### Quick Start

```bash
# 1. Clone and enter repo
cd jellyfin-hls-encoding

# 2. Generate test content (requires ffmpeg)
./scripts/generate-test-content.sh \
  /path/to/any-video.mp4 \
  docker/media/movies/"Big Buck Bunny (2008)"

# 3. Build the plugin
docker build -f docker/Dockerfile.plugin-build \
  -o docker/jellyfin-config/plugins/Jellyfin.Plugin.Abr \
  src/server/

# 4. Start Jellyfin
docker compose -f docker/docker-compose.yml up -d

# 5. Open http://localhost:8096, complete initial setup, add media library
#    pointing to /media/movies

# 6. Verify plugin loaded: Dashboard → Plugins → "ABR Playback"

# 7. Play the test movie — should use Shaka Player
```

### Rebuild Loop

```bash
# After C# changes:
docker build -f docker/Dockerfile.plugin-build \
  -o docker/jellyfin-config/plugins/Jellyfin.Plugin.Abr \
  src/server/ \
  && docker restart jellyfin-abr-dev

# After client JS changes:
# JS is served from plugin embedded resources, so rebuild plugin.
# OR during development, serve JS from a local dev server and
# override the script URL in plugin config.
```

### Running Tests

```bash
# Unit tests (C#)
dotnet test src/server/

# Unit tests (JS)
npm test --prefix tests/client/

# E2E tests (requires Docker environment running)
npx playwright test --config tests/e2e/playwright.config.ts
```

---

## Dependency Summary

| Dependency | Version | Purpose | License |
|---|---|---|---|
| Jellyfin Server | 10.10+ | Host platform | GPL-2.0 |
| .NET SDK | 9.0 | Plugin compilation | MIT |
| Shaka Player | 4.x | Client-side ABR player | Apache-2.0 |
| File Transformation Plugin | 2.x | JS injection (optional) | GPL-3.0 |
| FFmpeg | 6.x+ | Test content generation | LGPL/GPL |
| Shaka Packager | latest | Test content CMAF packaging (optional) | BSD |
| Playwright | latest | E2E testing | Apache-2.0 |
| Docker + Compose | latest | Dev/test environment | Apache-2.0 |

---

## Risk Register

| # | Risk | Impact | Likelihood | Mitigation |
|---|---|---|---|---|
| 1 | File Transformation plugin not installed | Client JS not injected | Medium | Fallback to direct index.html modification |
| 2 | Jellyfin update changes player plugin interface | Client player breaks | Medium | Pin to known-good jellyfin-web version in tests; interface is stable historically |
| 3 | `canPlayItem()` latency from `/info` API call | Slight delay before play | Low | Cache info responses client-side; preload on item page navigation |
| 4 | Shaka Player bundle size (~300KB) | Page load impact | Low | Lazy-load only on playback; serve gzipped (~80KB) |
| 5 | CORS issues serving segments through API | Playback fails | Low | Controller sets appropriate CORS headers; same-origin by default |
| 6 | Library scan performance with many `.abr/` dirs | Slow scan | Low | Scan is filesystem stat only (check dir exists); no segment parsing at scan time |
| 7 | Segment serving throughput via C# controller | Bottleneck at scale | Low | Phase 1 acceptable; future: static file middleware or reverse proxy |

---

## Open Design Decisions (to resolve during implementation)

1. **Shaka Player delivery**: Embed in plugin DLL as resource, or fetch from
   CDN? Embedding is self-contained but increases plugin size (~300KB).
   CDN requires internet access. **Recommendation: Embed.**

2. **Authentication on API endpoints**: Should `/api/abr/` endpoints require
   Jellyfin auth tokens? Probably yes for security, but adds complexity to
   manifest URL rewriting. **Recommendation: Require auth, pass token via
   query parameter in rewritten manifest URLs (same pattern Jellyfin uses
   for its own HLS endpoints).**

3. **Subtitle support**: The spec has a `subtitle/` directory placeholder.
   Defer to Phase 5 or later — Shaka has native WebVTT/TTML support but
   integration with Jellyfin's subtitle system needs careful design.

4. **Multiple audio codecs per language**: e.g., AAC stereo + EAC3 5.1 for
   the same language. The directory structure supports this by adding codec
   subdirectories (`audio/en-aac/`, `audio/en-eac3/`). Defer to later phase.
