# ABR Output Format Specification

## Jellyfin ABR Plugin — CMAF Output Format

This document defines the exact directory structure, manifest formats, and API
contract that the encoding pipeline must produce, and that the Jellyfin ABR
plugin will consume.

---

## 1. Directory Structure

The ABR sidecar directory lives alongside the original media file, using the
convention `<filename>.abr/`.

```
/media/movies/Movie (2020)/
  Movie (2020).mkv                     # Original file (Jellyfin indexes this)
  Movie (2020).abr/                    # ABR sidecar directory
    master.m3u8                        # HLS master playlist
    manifest.mpd                       # DASH MPD manifest
    video/
      1080p/
        init.mp4                       # CMAF video init segment
        playlist.m3u8                  # HLS variant playlist
        seg-00000.m4s                  # CMAF video segments
        seg-00001.m4s
        ...
      720p/
        init.mp4
        playlist.m3u8
        seg-00000.m4s
        ...
      480p/
        init.mp4
        playlist.m3u8
        seg-00000.m4s
        ...
    audio/
      en/
        init.mp4                       # CMAF audio init segment
        playlist.m3u8                  # HLS audio media playlist
        seg-00000.m4s                  # CMAF audio segments
        seg-00001.m4s
        ...
      ja/
        init.mp4
        playlist.m3u8
        seg-00000.m4s
        ...
    subtitle/                          # Optional — future use
      en/
        playlist.m3u8
        ...
```

### Naming Rules

| Component | Pattern | Example |
|---|---|---|
| Sidecar directory | `<original_filename_without_ext>.abr/` | `Movie (2020).abr/` |
| Video quality dirs | Lowercase `<height>p` | `1080p/`, `720p/`, `480p/` |
| Audio language dirs | ISO 639-1 code | `en/`, `ja/`, `fr/` |
| Init segments | `init.mp4` (always) | `video/1080p/init.mp4` |
| Media segments | `seg-<5-digit-zero-padded>.m4s` | `seg-00042.m4s` |
| HLS variant playlists | `playlist.m3u8` (always) | `video/720p/playlist.m3u8` |
| HLS master playlist | `master.m3u8` (always, at root) | `master.m3u8` |
| DASH manifest | `manifest.mpd` (always, at root) | `manifest.mpd` |

### Constraints

- All segments MUST be CMAF-compliant fragmented MP4 (ISO BMFF).
- Video and audio MUST be in separate tracks (no muxed audio in video segments).
- Each video quality directory MUST contain its own `init.mp4` and `playlist.m3u8`.
- Each audio language directory MUST contain its own `init.mp4` and `playlist.m3u8`.
- Segment duration SHOULD be 6 seconds. Tolerance: last segment may be shorter.
- Segment numbering MUST be zero-based and contiguous.
- All manifests use relative paths (relative to the `.abr/` directory root).

---

## 2. HLS Manifests

### 2.1 Master Playlist (`master.m3u8`)

```m3u8
#EXTM3U
#EXT-X-VERSION:7
#EXT-X-INDEPENDENT-SEGMENTS

## Audio Renditions
#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",NAME="English",LANGUAGE="en",DEFAULT=YES,AUTOSELECT=YES,URI="audio/en/playlist.m3u8"
#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",NAME="Japanese",LANGUAGE="ja",DEFAULT=NO,AUTOSELECT=YES,URI="audio/ja/playlist.m3u8"

## Video Variants (highest to lowest)
#EXT-X-STREAM-INF:BANDWIDTH=8000000,AVERAGE-BANDWIDTH=6000000,RESOLUTION=1920x1080,FRAME-RATE=23.976,CODECS="avc1.640028,mp4a.40.2",AUDIO="audio"
video/1080p/playlist.m3u8

#EXT-X-STREAM-INF:BANDWIDTH=4000000,AVERAGE-BANDWIDTH=3000000,RESOLUTION=1280x720,FRAME-RATE=23.976,CODECS="avc1.64001f,mp4a.40.2",AUDIO="audio"
video/720p/playlist.m3u8

#EXT-X-STREAM-INF:BANDWIDTH=2000000,AVERAGE-BANDWIDTH=1500000,RESOLUTION=854x480,FRAME-RATE=23.976,CODECS="avc1.640015,mp4a.40.2",AUDIO="audio"
video/480p/playlist.m3u8
```

**Notes:**
- `#EXT-X-VERSION:7` required for fMP4/CMAF support with `EXT-X-MAP`.
- `CODECS` string includes both video and audio codec identifiers per HLS
  spec (the audio codec comes from the associated `AUDIO` group).
- `BANDWIDTH` = peak segment bitrate (bits/sec).
  `AVERAGE-BANDWIDTH` = average across all segments.
- All URIs are relative to the directory containing `master.m3u8`.

### 2.2 Video Variant Playlist (`video/1080p/playlist.m3u8`)

```m3u8
#EXTM3U
#EXT-X-VERSION:7
#EXT-X-TARGETDURATION:6
#EXT-X-PLAYLIST-TYPE:VOD
#EXT-X-MAP:URI="init.mp4"

#EXTINF:6.006,
seg-00000.m4s
#EXTINF:6.006,
seg-00001.m4s
#EXTINF:6.006,
seg-00002.m4s
#EXTINF:4.171,
seg-00003.m4s

#EXT-X-ENDLIST
```

**Notes:**
- `#EXT-X-MAP` references the initialization segment (CMAF header).
- `#EXT-X-PLAYLIST-TYPE:VOD` — content is complete, no further segments.
- `#EXTINF` duration should match actual segment duration to frame accuracy.
- `#EXT-X-TARGETDURATION` = ceiling of the longest segment duration.

### 2.3 Audio Media Playlist (`audio/en/playlist.m3u8`)

```m3u8
#EXTM3U
#EXT-X-VERSION:7
#EXT-X-TARGETDURATION:6
#EXT-X-PLAYLIST-TYPE:VOD
#EXT-X-MAP:URI="init.mp4"

#EXTINF:6.006,
seg-00000.m4s
#EXTINF:6.006,
seg-00001.m4s
#EXTINF:6.006,
seg-00002.m4s
#EXTINF:4.171,
seg-00003.m4s

#EXT-X-ENDLIST
```

**Notes:**
- Audio segment boundaries MUST align with video segment boundaries
  (CMAF requirement for seamless switching).
- Audio segment count MUST equal video segment count.

---

## 3. DASH Manifest (`manifest.mpd`)

```xml
<?xml version="1.0" encoding="UTF-8"?>
<MPD xmlns="urn:mpeg:dash:schema:mpd:2011"
     xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
     xsi:schemaLocation="urn:mpeg:dash:schema:mpd:2011 DASH-MPD.xsd"
     type="static"
     mediaPresentationDuration="PT1H32M24.171S"
     minBufferTime="PT6S"
     profiles="urn:mpeg:dash:profile:isoff-on-demand:2011,urn:mpeg:dash:profile:cmaf:2019">

  <Period id="1" duration="PT1H32M24.171S">

    <!-- Video Adaptation Set -->
    <AdaptationSet id="0"
                   mimeType="video/mp4"
                   contentType="video"
                   segmentAlignment="true"
                   subsegmentAlignment="true"
                   subsegmentStartsWithSAP="1"
                   startWithSAP="1">

      <Representation id="v-1080p"
                       bandwidth="8000000"
                       width="1920"
                       height="1080"
                       frameRate="24000/1001"
                       codecs="avc1.640028">
        <SegmentTemplate timescale="1000"
                         duration="6006"
                         initialization="video/1080p/init.mp4"
                         media="video/1080p/seg-$Number%05d$.m4s"
                         startNumber="0" />
      </Representation>

      <Representation id="v-720p"
                       bandwidth="4000000"
                       width="1280"
                       height="720"
                       frameRate="24000/1001"
                       codecs="avc1.64001f">
        <SegmentTemplate timescale="1000"
                         duration="6006"
                         initialization="video/720p/init.mp4"
                         media="video/720p/seg-$Number%05d$.m4s"
                         startNumber="0" />
      </Representation>

      <Representation id="v-480p"
                       bandwidth="2000000"
                       width="854"
                       height="480"
                       frameRate="24000/1001"
                       codecs="avc1.640015">
        <SegmentTemplate timescale="1000"
                         duration="6006"
                         initialization="video/480p/init.mp4"
                         media="video/480p/seg-$Number%05d$.m4s"
                         startNumber="0" />
      </Representation>

    </AdaptationSet>

    <!-- Audio Adaptation Set: English -->
    <AdaptationSet id="1"
                   mimeType="audio/mp4"
                   contentType="audio"
                   lang="en"
                   segmentAlignment="true"
                   subsegmentAlignment="true"
                   subsegmentStartsWithSAP="1">
      <Label>English</Label>
      <Representation id="a-en"
                       bandwidth="128000"
                       audioSamplingRate="48000"
                       codecs="mp4a.40.2">
        <AudioChannelConfiguration
            schemeIdUri="urn:mpeg:dash:23003:3:audio_channel_configuration:2011"
            value="2" />
        <SegmentTemplate timescale="1000"
                         duration="6006"
                         initialization="audio/en/init.mp4"
                         media="audio/en/seg-$Number%05d$.m4s"
                         startNumber="0" />
      </Representation>
    </AdaptationSet>

    <!-- Audio Adaptation Set: Japanese -->
    <AdaptationSet id="2"
                   mimeType="audio/mp4"
                   contentType="audio"
                   lang="ja"
                   segmentAlignment="true"
                   subsegmentAlignment="true"
                   subsegmentStartsWithSAP="1">
      <Label>Japanese</Label>
      <Representation id="a-ja"
                       bandwidth="128000"
                       audioSamplingRate="48000"
                       codecs="mp4a.40.2">
        <AudioChannelConfiguration
            schemeIdUri="urn:mpeg:dash:23003:3:audio_channel_configuration:2011"
            value="2" />
        <SegmentTemplate timescale="1000"
                         duration="6006"
                         initialization="audio/ja/init.mp4"
                         media="audio/ja/seg-$Number%05d$.m4s"
                         startNumber="0" />
      </Representation>
    </AdaptationSet>

  </Period>
</MPD>
```

**Notes:**
- Both HLS and DASH manifests reference the **exact same `.m4s` segment files**.
- DASH `SegmentTemplate` uses `$Number%05d$` to match the `seg-00000.m4s` naming.
- `segmentAlignment="true"` is required for CMAF — all representations within
  an AdaptationSet have aligned segment boundaries.
- Each audio language is a separate `AdaptationSet` with its own `lang` attribute.

---

## 4. API Controller Contract

All endpoints are served by the Jellyfin ABR plugin. `{itemId}` is the
Jellyfin item GUID.

### 4.1 Endpoints

```
GET /api/abr/{itemId}/master.m3u8          → HLS master playlist
GET /api/abr/{itemId}/manifest.mpd         → DASH MPD manifest
GET /api/abr/{itemId}/video/{quality}/init.mp4          → Video init segment
GET /api/abr/{itemId}/video/{quality}/playlist.m3u8     → HLS variant playlist
GET /api/abr/{itemId}/video/{quality}/seg-{number}.m4s  → Video segment
GET /api/abr/{itemId}/audio/{lang}/init.mp4             → Audio init segment
GET /api/abr/{itemId}/audio/{lang}/playlist.m3u8        → Audio media playlist
GET /api/abr/{itemId}/audio/{lang}/seg-{number}.m4s     → Audio segment
GET /api/abr/{itemId}/info                              → ABR metadata (JSON)
```

### 4.2 Manifest Rewriting

When serving `master.m3u8` and `manifest.mpd` through the API controller,
relative paths in the pre-generated manifests MUST be rewritten to use API
URLs. This allows a future switch to direct filesystem URLs with no manifest
format changes — only the rewriting layer changes.

**Example rewrite (HLS):**

Pre-generated (on disk):
```
video/1080p/playlist.m3u8
```

Served via API:
```
/api/abr/{itemId}/video/1080p/playlist.m3u8
```

The controller reads the pre-generated manifest, applies a base-URL prefix,
and returns it. Variant and audio playlists undergo the same rewrite for
their segment references.

**Future extensibility:** To switch to direct filesystem serving, replace the
rewrite prefix with a static file URL (e.g., from Nginx/Caddy). The
pre-generated manifests remain unchanged on disk.

### 4.3 Info Endpoint Response

```json
GET /api/abr/{itemId}/info

{
  "itemId": "a1b2c3d4-...",
  "available": true,
  "formats": ["hls", "dash"],
  "video": {
    "qualities": [
      {
        "label": "1080p",
        "width": 1920,
        "height": 1080,
        "bandwidth": 8000000,
        "codec": "avc1.640028"
      },
      {
        "label": "720p",
        "width": 1280,
        "height": 720,
        "bandwidth": 4000000,
        "codec": "avc1.64001f"
      },
      {
        "label": "480p",
        "width": 854,
        "height": 480,
        "bandwidth": 2000000,
        "codec": "avc1.640015"
      }
    ],
    "segmentDuration": 6.006,
    "segmentCount": 920,
    "totalDuration": 5544.171
  },
  "audio": {
    "tracks": [
      {
        "language": "en",
        "label": "English",
        "default": true,
        "bandwidth": 128000,
        "codec": "mp4a.40.2",
        "channels": 2,
        "sampleRate": 48000
      },
      {
        "language": "ja",
        "label": "Japanese",
        "default": false,
        "bandwidth": 128000,
        "codec": "mp4a.40.2",
        "channels": 2,
        "sampleRate": 48000
      }
    ]
  }
}
```

This endpoint serves two purposes:
1. The injected Shaka Player JS calls it to determine if an item has ABR
   content (used in `canPlayItem()`).
2. Future UI can display available qualities/languages to the user.

### 4.4 Response Headers

All segment responses (`init.mp4`, `seg-*.m4s`) MUST include:

```
Content-Type: video/mp4          (for video segments and init)
Content-Type: audio/mp4          (for audio segments and init)
Accept-Ranges: bytes             (enable range requests)
Cache-Control: public, max-age=31536000, immutable  (segments never change)
```

Manifest responses (`master.m3u8`, `manifest.mpd`, `playlist.m3u8`):

```
Content-Type: application/vnd.apple.mpegurl     (for .m3u8)
Content-Type: application/dash+xml              (for .mpd)
Cache-Control: public, max-age=3600             (manifests are stable but may
                                                 be regenerated on re-encode)
```

---

## 5. Encoding Pipeline Output Requirements

The transcoding tool (out of scope for the plugin) must produce output
conforming to this spec. Here is a summary checklist.

### Required Output

- [ ] `.abr/` directory alongside original media file
- [ ] `master.m3u8` at `.abr/` root — valid HLS v7 master playlist
- [ ] `manifest.mpd` at `.abr/` root — valid DASH MPD (static, CMAF profile)
- [ ] At least ONE video quality directory under `video/`
- [ ] At least ONE audio language directory under `audio/`
- [ ] Each quality/language dir contains `init.mp4`, `playlist.m3u8`, and `seg-*.m4s`
- [ ] All segments are CMAF-compliant fMP4
- [ ] Video and audio segments have aligned boundaries
- [ ] Audio is NOT muxed into video segments
- [ ] Segment naming follows `seg-NNNNN.m4s` (5-digit zero-padded, 0-based)

### CMAF Compliance Checklist

- [ ] Each segment starts with a SAP type 1 or 2 (stream access point)
- [ ] Init segments contain `ftyp` + `moov` boxes only
- [ ] Media segments contain `moof` + `mdat` boxes only
- [ ] Single track per init segment (no muxed content)
- [ ] `cmfc` brand present in `ftyp` box (recommended)

### Recommended Encoding Parameters

| Parameter | Recommended Value |
|---|---|
| Segment duration | 6 seconds (GOP-aligned) |
| Keyframe interval | Equal to segment duration |
| Video codec | H.264 High Profile (broadest compat) |
| Audio codec | AAC-LC |
| Audio sample rate | 48000 Hz |
| Audio channels | 2 (stereo) or 6 (5.1) |
| Container | fMP4 / CMAF |

### Example FFmpeg Command (reference, not prescriptive)

```bash
# This is illustrative. Actual pipeline may use Shaka Packager,
# ffmpeg, or any CMAF-compliant packager.

# Step 1: Encode multiple video qualities + separate audio
ffmpeg -i "Movie (2020).mkv" \
  -map 0:v -c:v libx264 -profile:v high -level 4.0 \
    -b:v 6000k -maxrate 8000k -bufsize 12000k \
    -vf "scale=1920:-2" -g 144 -keyint_min 144 -sc_threshold 0 \
    -f mp4 -movflags +frag_keyframe+empty_moov+default_base_moof \
    -an video_1080p.mp4 \
  -map 0:v -c:v libx264 -profile:v high -level 3.1 \
    -b:v 3000k -maxrate 4000k -bufsize 6000k \
    -vf "scale=1280:-2" -g 144 -keyint_min 144 -sc_threshold 0 \
    -f mp4 -movflags +frag_keyframe+empty_moov+default_base_moof \
    -an video_720p.mp4 \
  -map 0:a:0 -c:a aac -b:a 128k -ar 48000 -ac 2 \
    -f mp4 -movflags +frag_keyframe+empty_moov+default_base_moof \
    audio_en.mp4

# Step 2: Package into CMAF segments with Shaka Packager (preferred)
# or use ffmpeg's -hls_segment_type fmp4 output mode

# Step 3: Generate master.m3u8 and manifest.mpd pointing to segments
```

---

## 6. Client-Side Integration Summary

The injected Shaka Player JS follows this flow:

```
1. Item selected for playback
2. JS calls GET /api/abr/{itemId}/info
3. If response.available === true:
     → ShakaAbrPlayer claims the item (canPlayItem returns true)
     → Loads /api/abr/{itemId}/master.m3u8 (or manifest.mpd)
     → Shaka handles ABR switching natively
4. If response.available === false or request fails:
     → ShakaAbrPlayer declines (canPlayItem returns false)
     → HtmlVideoPlayer handles playback as normal
```

This ensures zero impact on items without ABR content.
