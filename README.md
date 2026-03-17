# Jellyfin ABR Plugin

A Jellyfin plugin that enables adaptive bitrate (ABR) playback for pre-transcoded CMAF content. It discovers `.abr/` sidecar directories alongside your media files, serves HLS and DASH manifests via a plugin API, and plays them through an embedded Shaka Player injected into the Jellyfin web client.

Non-ABR items are unaffected. The plugin only activates when a matching `.abr/` directory exists.

## Requirements

- Jellyfin 10.10+
- [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) plugin (required — injects the Shaka Player script into the web UI)
- Docker and Docker Compose (for the dev environment)
- FFmpeg 6.x+ (for generating test content)
- .NET SDK 9.0 (for building without Docker)
- [asdf](https://asdf-vm.com/) + [direnv](https://direnv.net/) (recommended for local development)

## Quick Start

```bash
# 1. Generate test content (requires ffmpeg)
./scripts/generate-test-content.sh /path/to/video.mp4 docker/media/movies/"My Movie (2024)"

# 2. Build the plugin
docker build -f docker/Dockerfile.plugin-build -o docker/jellyfin-config/plugins/Jellyfin.Plugin.Abr .

# 3. Start Jellyfin
docker compose -f docker/docker-compose.yml up -d

# 4. Open http://localhost:8096, complete the setup wizard, then add a media library
#    pointing to /media/movies

# 5. Verify: Dashboard > Plugins > "ABR Playback" should be listed as active
```

After setup, navigate to any movie that has a `.abr/` sidecar directory. Playback will route through Shaka Player automatically.

## Generating ABR Content

The `generate-test-content.sh` script encodes a video into CMAF segments and produces the full `.abr/` directory structure.

```bash
./scripts/generate-test-content.sh <input_video> <output_directory>
```

Example:

```bash
./scripts/generate-test-content.sh /path/to/movie.mp4 docker/media/movies/"Big Buck Bunny (2008)"
```

This creates `docker/media/movies/Big Buck Bunny (2008)/Big Buck Bunny (2008).abr/` containing:

```
Big Buck Bunny (2008).abr/
  master.m3u8          # HLS master playlist (v7)
  manifest.mpd         # DASH MPD
  video/
    1080p/             # ~6 Mbps, H.264 High Profile
      init.mp4
      playlist.m3u8
      seg-00000.m4s
      seg-00001.m4s
      ...
    480p/              # ~1.5 Mbps
      init.mp4
      playlist.m3u8
      seg-00000.m4s
      ...
  audio/
    en/                # AAC-LC, 128 kbps, stereo
      init.mp4
      playlist.m3u8
      seg-00000.m4s
      ...
```

Segments are 6-second CMAF fMP4 with keyframe-aligned GOPs. The script validates the output with `validate-abr-structure.sh` before finishing.

To validate an existing `.abr/` directory manually:

```bash
./scripts/validate-abr-structure.sh /path/to/Movie.abr
```

## Installing the Plugin

After making changes to the plugin source, rebuild and reload with:

```bash
./scripts/install-plugin.sh
```

This builds the plugin via Docker, copies the DLLs into the Jellyfin config directory, and restarts the container.

## Configuration

Plugin settings are in the Jellyfin admin dashboard under **Dashboard > Plugins > ABR Playback > Settings**.

| Setting | Default | Description |
|---------|---------|-------------|
| Enabled | `true` | Enable or disable ABR playback globally |
| Sidecar Suffix | `.abr` | Directory suffix the plugin looks for |
| Inject Client Script | `true` | Register Shaka Player injection with the File Transformation plugin |
| Preferred Format | `hls` | Default manifest format (`hls` or `dash`) |

## Architecture

The plugin has three components:

### 1. Server Plugin (C#)

Located in `src/server/Jellyfin.Plugin.Abr/`.

- **AbrDiscoveryService**: Runs as an `IHostedService`, scans the library on startup and after scans, and maintains an in-memory map of item IDs to `.abr/` directory paths.
- **AbrController**: Exposes `/api/abr/{itemId}/info`, `/api/abr/{itemId}/master.m3u8`, `/api/abr/{itemId}/manifest.mpd`, and `/api/abr/{itemId}/{**path}` for segment serving. All endpoints require authentication. Segments are served with range request support and appropriate cache headers.
- **ManifestRewriter**: Rewrites relative paths in HLS and DASH manifests to API-routed URLs so Shaka can fetch segments through the plugin.
- **AbrMediaSourceProvider**: Implements `IMediaSourceProvider` to signal ABR availability to the Jellyfin media pipeline.

### 2. Client Player (JavaScript)

Located in `src/client/`.

- **loader.js**: Injected into the Jellyfin web UI via the File Transformation plugin mechanism. Checks `/api/abr/{itemId}/info` before playback and activates the ABR player when content is available.
- **shaka-abr-player.js**: Shaka Player wrapper that implements the Jellyfin player interface. Handles quality switching, auth token injection into segment requests, and graceful fallback to the default player on any error.
- **shaka-player.compiled.js**: Shaka Player 4.16.22, embedded in the plugin DLL. Not loaded from a CDN.

### 3. Test Harness

- `docker/docker-compose.yml`: Runs Jellyfin locally with the plugin mounted.
- `docker/Dockerfile.plugin-build`: Multi-stage build that compiles the plugin and exports the DLLs.
- `scripts/generate-test-content.sh`: FFmpeg-based CMAF encoder and packager.
- `scripts/validate-abr-structure.sh`: Validates `.abr/` directory structure against the spec.
- `tests/e2e/`: Playwright tests covering playback, quality switching, and fallback behavior.

### API Endpoints

| Method | Path | Description |
|--------|------|-------------|
| `GET` | `/api/abr/{itemId}/info` | JSON metadata: available qualities, audio tracks, manifest paths |
| `GET` | `/api/abr/{itemId}/master.m3u8` | Rewritten HLS master playlist |
| `GET` | `/api/abr/{itemId}/manifest.mpd` | Rewritten DASH MPD |
| `GET` | `/api/abr/{itemId}/{**path}` | Segment and playlist file serving |

All endpoints require a valid Jellyfin auth token (header or `?api_key=` query param).

## Development

### Prerequisites

Tool versions are pinned in `.tool-versions`. With asdf and direnv installed:

```bash
asdf install          # installs dotnet 9.0.312 and nodejs 25.8.1
direnv allow .        # loads JELLYFIN_URL and PATH_add scripts
```

### Running Tests

```bash
# C# unit tests
dotnet test Jellyfin.Plugin.Abr.sln

# JavaScript unit tests
cd tests/client && bun test

# E2E tests (requires Jellyfin running with test content)
cd tests/e2e && npx playwright test
```

### Rebuild After Changes

```bash
./scripts/install-plugin.sh
```

### Project Structure

```
.
├── docker/
│   ├── docker-compose.yml
│   ├── Dockerfile.plugin-build
│   ├── jellyfin-config/          # gitignored; created on first run
│   └── media/                    # gitignored; put test content here
├── scripts/
│   ├── generate-test-content.sh
│   ├── install-plugin.sh
│   └── validate-abr-structure.sh
├── src/
│   ├── client/
│   │   ├── loader.js
│   │   ├── shaka-abr-player.js
│   │   └── shaka-player.compiled.js
│   └── server/
│       └── Jellyfin.Plugin.Abr/
│           ├── Api/
│           ├── Configuration/
│           ├── Discovery/
│           └── Manifest/
└── tests/
    ├── client/
    ├── e2e/
    └── server/
```

### Pre-commit Hooks

Hooks are configured in `.pre-commit-config.yaml` and run automatically on commit:

```bash
pre-commit install     # one-time setup
pre-commit run --all-files  # run manually
```

Hooks: trailing whitespace, end-of-file fixer, YAML/JSON validation, shellcheck, dotnet format.

### Plugin Details

- **Plugin name**: ABR Playback
- **Plugin GUID**: `a1b2c3d4-1234-5678-abcd-ef0123456789`
- **Shaka Player version**: 4.16.22
- **Target framework**: net9.0
- **Jellyfin compatibility**: 10.10+

## License

GPL-2.0, matching Jellyfin's license.
