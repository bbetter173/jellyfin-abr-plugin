#!/usr/bin/env bash
set -euo pipefail

if [[ $# -lt 2 ]]; then
    echo "Usage: $0 <input_video> <output_directory>" >&2
    exit 1
fi
INPUT_VIDEO="$1"
OUTPUT_DIR="$2"

if ! command -v ffmpeg >/dev/null 2>&1; then
    echo "[generate] Error: ffmpeg is required but was not found in PATH." >&2
    exit 1
fi

if ! command -v ffprobe >/dev/null 2>&1; then
    echo "[generate] Error: ffprobe is required but was not found in PATH." >&2
    exit 1
fi

if [[ ! -f "${INPUT_VIDEO}" ]]; then
    echo "[generate] Error: input video does not exist: ${INPUT_VIDEO}" >&2
    exit 1
fi

BASENAME="$(basename "${INPUT_VIDEO}")"
BASENAME_NO_EXT="${BASENAME%.*}"
ABR_DIR="${OUTPUT_DIR}/${BASENAME_NO_EXT}.abr"

mkdir -p "${ABR_DIR}/video/1080p" "${ABR_DIR}/video/480p" "${ABR_DIR}/audio/en"

WORK_DIR="$(mktemp -d)"
trap 'rm -rf "${WORK_DIR}"' EXIT

FRAME_RATE_RAW="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=r_frame_rate -of csv=p=0 "${INPUT_VIDEO}")"
FPS="$(awk -v fr="${FRAME_RATE_RAW}" 'BEGIN { split(fr, a, "/"); if (a[2] == "" || a[2] == 0) print 24; else printf "%.6f", a[1] / a[2] }')"
GOP_SIZE="$(awk -v fps="${FPS}" 'BEGIN { v = int((fps * 6.0) + 0.5); if (v < 24) v = 24; print v }')"

echo "[generate] Encoding source to mezzanine files..."
ffmpeg -y -i "${INPUT_VIDEO}" \
  -map 0:v:0 -c:v libx264 -profile:v high -level:v 4.0 \
    -b:v 5000k -maxrate:v 6500k -bufsize:v 10000k \
    -vf "scale=1920:-2" -g "${GOP_SIZE}" -keyint_min "${GOP_SIZE}" -sc_threshold 0 \
    -an "${WORK_DIR}/video_1080p.mp4" \
  -map 0:v:0 -c:v libx264 -profile:v high -level:v 3.1 \
    -b:v 1200k -maxrate:v 1500k -bufsize:v 3000k \
    -vf "scale=854:-2" -g "${GOP_SIZE}" -keyint_min "${GOP_SIZE}" -sc_threshold 0 \
    -an "${WORK_DIR}/video_480p.mp4" \
  -map 0:a:0 -c:a aac -b:a 128k -ar 48000 -ac 2 \
    -vn "${WORK_DIR}/audio_en.mp4"

echo "[generate] Packaging CMAF HLS renditions..."
ffmpeg -y -i "${WORK_DIR}/video_1080p.mp4" \
  -c copy -f hls -start_number 0 -hls_time 6 -hls_playlist_type vod \
  -hls_segment_type fmp4 -hls_fmp4_init_filename init.mp4 \
  -hls_segment_filename "${ABR_DIR}/video/1080p/seg-%05d.m4s" \
  "${ABR_DIR}/video/1080p/playlist.m3u8"

ffmpeg -y -i "${WORK_DIR}/video_480p.mp4" \
  -c copy -f hls -start_number 0 -hls_time 6 -hls_playlist_type vod \
  -hls_segment_type fmp4 -hls_fmp4_init_filename init.mp4 \
  -hls_segment_filename "${ABR_DIR}/video/480p/seg-%05d.m4s" \
  "${ABR_DIR}/video/480p/playlist.m3u8"

ffmpeg -y -i "${WORK_DIR}/audio_en.mp4" \
  -c copy -f hls -start_number 0 -hls_time 6 -hls_playlist_type vod \
  -hls_segment_type fmp4 -hls_fmp4_init_filename init.mp4 \
  -hls_segment_filename "${ABR_DIR}/audio/en/seg-%05d.m4s" \
  "${ABR_DIR}/audio/en/playlist.m3u8"

WIDTH_1080="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=width -of csv=p=0 "${WORK_DIR}/video_1080p.mp4")"
HEIGHT_1080="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=height -of csv=p=0 "${WORK_DIR}/video_1080p.mp4")"
WIDTH_480="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=width -of csv=p=0 "${WORK_DIR}/video_480p.mp4")"
HEIGHT_480="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=height -of csv=p=0 "${WORK_DIR}/video_480p.mp4")"

cat > "${ABR_DIR}/master.m3u8" <<EOF
#EXTM3U
#EXT-X-VERSION:7
#EXT-X-INDEPENDENT-SEGMENTS
#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",NAME="English",LANGUAGE="en",DEFAULT=YES,AUTOSELECT=YES,URI="audio/en/playlist.m3u8"
#EXT-X-STREAM-INF:BANDWIDTH=6500000,AVERAGE-BANDWIDTH=5000000,RESOLUTION=${WIDTH_1080}x${HEIGHT_1080},CODECS="avc1.640028,mp4a.40.2",AUDIO="audio"
video/1080p/playlist.m3u8
#EXT-X-STREAM-INF:BANDWIDTH=1500000,AVERAGE-BANDWIDTH=1200000,RESOLUTION=${WIDTH_480}x${HEIGHT_480},CODECS="avc1.640015,mp4a.40.2",AUDIO="audio"
video/480p/playlist.m3u8
EOF

DURATION="$(ffprobe -v quiet -show_entries format=duration -of csv=p=0 "${INPUT_VIDEO}")"
ISO_DURATION="$(awk -v s="${DURATION}" 'BEGIN { if (s <= 0) s = 0.001; printf "PT%.3fS", s }')"

SEGMENT_COUNT=0
shopt -s nullglob
segments=("${ABR_DIR}/video/1080p/seg-"*.m4s)
SEGMENT_COUNT="${#segments[@]}"
shopt -u nullglob

if [[ "${SEGMENT_COUNT}" -lt 1 ]]; then
    echo "[generate] Error: no video segments were generated for 1080p." >&2
    exit 1
fi

cat > "${ABR_DIR}/manifest.mpd" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<MPD xmlns="urn:mpeg:dash:schema:mpd:2011"
     xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
     xsi:schemaLocation="urn:mpeg:dash:schema:mpd:2011 DASH-MPD.xsd"
     type="static"
     mediaPresentationDuration="${ISO_DURATION}"
     minBufferTime="PT6S"
     profiles="urn:mpeg:dash:profile:isoff-on-demand:2011,urn:mpeg:dash:profile:cmaf:2019">
  <Period id="1" duration="${ISO_DURATION}">
    <AdaptationSet id="0" mimeType="video/mp4" contentType="video" segmentAlignment="true" subsegmentAlignment="true" subsegmentStartsWithSAP="1" startWithSAP="1">
      <Representation id="v-1080p" bandwidth="6500000" width="${WIDTH_1080}" height="${HEIGHT_1080}" frameRate="${FRAME_RATE_RAW}" codecs="avc1.640028">
        <SegmentTemplate timescale="1000" duration="6000" initialization="video/1080p/init.mp4" media="video/1080p/seg-\$Number%05d\$.m4s" startNumber="0" />
      </Representation>
      <Representation id="v-480p" bandwidth="1500000" width="${WIDTH_480}" height="${HEIGHT_480}" frameRate="${FRAME_RATE_RAW}" codecs="avc1.640015">
        <SegmentTemplate timescale="1000" duration="6000" initialization="video/480p/init.mp4" media="video/480p/seg-\$Number%05d\$.m4s" startNumber="0" />
      </Representation>
    </AdaptationSet>
    <AdaptationSet id="1" mimeType="audio/mp4" contentType="audio" lang="en" segmentAlignment="true" subsegmentAlignment="true" subsegmentStartsWithSAP="1">
      <Label>English</Label>
      <Representation id="a-en" bandwidth="128000" audioSamplingRate="48000" codecs="mp4a.40.2">
        <AudioChannelConfiguration schemeIdUri="urn:mpeg:dash:23003:3:audio_channel_configuration:2011" value="2" />
        <SegmentTemplate timescale="1000" duration="6000" initialization="audio/en/init.mp4" media="audio/en/seg-\$Number%05d\$.m4s" startNumber="0" />
      </Representation>
    </AdaptationSet>
  </Period>
</MPD>
EOF

echo "[generate] Output generated at: ${ABR_DIR}"

VALIDATE_SCRIPT="$(dirname "$0")/validate-abr-structure.sh"
if [[ -x "${VALIDATE_SCRIPT}" ]]; then
    echo "[generate] Running validation..."
    "${VALIDATE_SCRIPT}" "${ABR_DIR}"
else
    echo "[generate] validate-abr-structure.sh not found or not executable, skipping validation"
fi
