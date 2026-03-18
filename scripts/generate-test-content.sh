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

# ---------------------------------------------------------------------------
# Probe source video properties
# ---------------------------------------------------------------------------

BASENAME="$(basename "${INPUT_VIDEO}")"
BASENAME_NO_EXT="${BASENAME%.*}"
ABR_DIR="${OUTPUT_DIR}/${BASENAME_NO_EXT}.abr"

SRC_WIDTH="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=width -of csv=p=0 "${INPUT_VIDEO}")"
SRC_HEIGHT="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=height -of csv=p=0 "${INPUT_VIDEO}")"
FRAME_RATE_RAW="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=r_frame_rate -of csv=p=0 "${INPUT_VIDEO}")"

COLOR_TRANSFER="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=color_transfer -of csv=p=0 "${INPUT_VIDEO}" || true)"
COLOR_PRIMARIES="$(ffprobe -v quiet -select_streams v:0 -show_entries stream=color_primaries -of csv=p=0 "${INPUT_VIDEO}" || true)"
COLOR_TRANSFER="${COLOR_TRANSFER:-unknown}"
COLOR_PRIMARIES="${COLOR_PRIMARIES:-unknown}"

FPS="$(awk -v fr="${FRAME_RATE_RAW}" 'BEGIN { split(fr, a, "/"); if (a[2] == "" || a[2] == 0) print 24; else printf "%.6f", a[1] / a[2] }')"
GOP_SIZE="$(awk -v fps="${FPS}" 'BEGIN { v = int((fps * 6.0) + 0.5); if (v < 24) v = 24; print v }')"

echo "[generate] Source: ${SRC_WIDTH}x${SRC_HEIGHT}, fps=${FPS}, color_transfer=${COLOR_TRANSFER}, color_primaries=${COLOR_PRIMARIES}"

# ---------------------------------------------------------------------------
# HDR detection
# ---------------------------------------------------------------------------

IS_HDR=false
case "${COLOR_TRANSFER}" in
    smpte2084|arib-std-b67) IS_HDR=true ;;
esac
case "${COLOR_PRIMARIES}" in
    bt2020) IS_HDR=true ;;
esac

HAS_ZSCALE=false
FILTER_LIST="$(ffmpeg -hide_banner -filters 2>/dev/null || true)"
if printf '%s' "${FILTER_LIST}" | grep -q zscale; then
    HAS_ZSCALE=true
fi

if [[ "${IS_HDR}" == "true" ]]; then
    echo "[generate] HDR source detected — will tonemap to SDR"
    if [[ "${HAS_ZSCALE}" == "false" ]]; then
        echo "[generate] Warning: zscale filter not available; tonemapping will use basic color override." >&2
        echo "[generate] For proper HDR->SDR, rebuild ffmpeg with --enable-libzimg." >&2
    fi
else
    echo "[generate] SDR source detected"
fi

# ---------------------------------------------------------------------------
# Build rendition ladder (only renditions <= source height)
# Format: label:scale_width:bitrate:maxrate:bufsize:profile:level:codec:bandwidth:avg_bw
# ---------------------------------------------------------------------------

RENDITIONS=()

if [[ "${SRC_HEIGHT}" -ge 1080 ]]; then
    RENDITIONS+=("1080p:1920:5000k:6500k:10000k:high:4.0:avc1.640028:6500000:5000000")
fi
if [[ "${SRC_HEIGHT}" -ge 720 ]]; then
    RENDITIONS+=("720p:1280:3000k:4000k:6000k:high:3.1:avc1.64001f:4000000:3000000")
fi
RENDITIONS+=("480p:854:1200k:1500k:3000k:high:3.1:avc1.640015:1500000:1200000")

REND_SUMMARY=""
for r in "${RENDITIONS[@]}"; do
    REND_SUMMARY+="${r%%:*} "
done
echo "[generate] Renditions: ${REND_SUMMARY}"

# ---------------------------------------------------------------------------
# Prepare directories
# ---------------------------------------------------------------------------

WORK_DIR="$(mktemp -d)"
trap 'rm -rf "${WORK_DIR}"' EXIT

mkdir -p "${ABR_DIR}/audio/en"
for r in "${RENDITIONS[@]}"; do
    label="${r%%:*}"
    mkdir -p "${ABR_DIR}/video/${label}"
done

# ---------------------------------------------------------------------------
# Build video filter (tonemap HDR->SDR when applicable)
# ---------------------------------------------------------------------------

build_vf() {
    local sw="$1"
    if [[ "${IS_HDR}" == "true" && "${HAS_ZSCALE}" == "true" ]]; then
        printf '%s' "zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709:t=bt709:m=bt709:r=tv,format=yuv420p,scale=${sw}:-2"
    else
        printf '%s' "scale=${sw}:-2"
    fi
}

# ---------------------------------------------------------------------------
# Encode all video renditions + audio in a single ffmpeg pass
# ---------------------------------------------------------------------------

echo "[generate] Encoding source to mezzanine files..."

FFMPEG_CMD=(ffmpeg -y -i "${INPUT_VIDEO}")

for r in "${RENDITIONS[@]}"; do
    IFS=':' read -r label sw bitrate maxrate bufsize profile level codec bw avg_bw <<< "${r}"
    vf="$(build_vf "${sw}")"
    FFMPEG_CMD+=(
        -map 0:v:0 -c:v libx264 -profile:v "${profile}" -level:v "${level}"
        -b:v "${bitrate}" -maxrate:v "${maxrate}" -bufsize:v "${bufsize}"
        -vf "${vf}" -g "${GOP_SIZE}" -keyint_min "${GOP_SIZE}" -sc_threshold 0
        -color_primaries bt709 -color_trc bt709 -colorspace bt709
        -an "${WORK_DIR}/video_${label}.mp4"
    )
done

FFMPEG_CMD+=(
    -map 0:a:0 -c:a aac -b:a 128k -ar 48000 -ac 2
    -vn "${WORK_DIR}/audio_en.mp4"
)

"${FFMPEG_CMD[@]}"

# ---------------------------------------------------------------------------
# Package CMAF HLS renditions
# ---------------------------------------------------------------------------

echo "[generate] Packaging CMAF HLS renditions..."

for r in "${RENDITIONS[@]}"; do
    label="${r%%:*}"
    ffmpeg -y -i "${WORK_DIR}/video_${label}.mp4" \
        -c copy -f hls -start_number 0 -hls_time 6 -hls_playlist_type vod \
        -hls_segment_type fmp4 -hls_fmp4_init_filename init.mp4 \
        -hls_segment_filename "${ABR_DIR}/video/${label}/seg-%05d.m4s" \
        "${ABR_DIR}/video/${label}/playlist.m3u8"
done

ffmpeg -y -i "${WORK_DIR}/audio_en.mp4" \
    -c copy -f hls -start_number 0 -hls_time 6 -hls_playlist_type vod \
    -hls_segment_type fmp4 -hls_fmp4_init_filename init.mp4 \
    -hls_segment_filename "${ABR_DIR}/audio/en/seg-%05d.m4s" \
    "${ABR_DIR}/audio/en/playlist.m3u8"

# ---------------------------------------------------------------------------
# Probe actual output dimensions
# ---------------------------------------------------------------------------

OUT_WIDTHS=()
OUT_HEIGHTS=()
for r in "${RENDITIONS[@]}"; do
    label="${r%%:*}"
    OUT_WIDTHS+=("$(ffprobe -v quiet -select_streams v:0 -show_entries stream=width -of csv=p=0 "${WORK_DIR}/video_${label}.mp4")")
    OUT_HEIGHTS+=("$(ffprobe -v quiet -select_streams v:0 -show_entries stream=height -of csv=p=0 "${WORK_DIR}/video_${label}.mp4")")
done

# ---------------------------------------------------------------------------
# Generate HLS master playlist
# ---------------------------------------------------------------------------

{
    printf '#EXTM3U\n'
    printf '#EXT-X-VERSION:7\n'
    printf '#EXT-X-INDEPENDENT-SEGMENTS\n'
    printf '#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",NAME="English",LANGUAGE="en",DEFAULT=YES,AUTOSELECT=YES,URI="audio/en/playlist.m3u8"\n'
    for i in "${!RENDITIONS[@]}"; do
        IFS=':' read -r label _ _ _ _ _ _ codec bw avg_bw <<< "${RENDITIONS[$i]}"
        w="${OUT_WIDTHS[$i]}"
        h="${OUT_HEIGHTS[$i]}"
        printf '#EXT-X-STREAM-INF:BANDWIDTH=%s,AVERAGE-BANDWIDTH=%s,RESOLUTION=%sx%s,CODECS="%s,mp4a.40.2",AUDIO="audio"\n' \
            "${bw}" "${avg_bw}" "${w}" "${h}" "${codec}"
        printf 'video/%s/playlist.m3u8\n' "${label}"
    done
} > "${ABR_DIR}/master.m3u8"

# ---------------------------------------------------------------------------
# Generate DASH manifest
# ---------------------------------------------------------------------------

DURATION="$(ffprobe -v quiet -show_entries format=duration -of csv=p=0 "${INPUT_VIDEO}")"
ISO_DURATION="$(awk -v s="${DURATION}" 'BEGIN { if (s <= 0) s = 0.001; printf "PT%.3fS", s }')"

SEGMENT_COUNT=0
shopt -s nullglob
TOP_LABEL="${RENDITIONS[0]%%:*}"
segments=("${ABR_DIR}/video/${TOP_LABEL}/seg-"*.m4s)
SEGMENT_COUNT="${#segments[@]}"
shopt -u nullglob

if [[ "${SEGMENT_COUNT}" -lt 1 ]]; then
    echo "[generate] Error: no video segments were generated for ${TOP_LABEL}." >&2
    exit 1
fi

{
    cat <<MPD_HEADER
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
MPD_HEADER

    for i in "${!RENDITIONS[@]}"; do
        IFS=':' read -r label _ _ _ _ _ _ codec bw _ <<< "${RENDITIONS[$i]}"
        w="${OUT_WIDTHS[$i]}"
        h="${OUT_HEIGHTS[$i]}"
        cat <<REP
      <Representation id="v-${label}" bandwidth="${bw}" width="${w}" height="${h}" frameRate="${FRAME_RATE_RAW}" codecs="${codec}">
        <SegmentTemplate timescale="1000" duration="6000" initialization="video/${label}/init.mp4" media="video/${label}/seg-\$Number%05d\$.m4s" startNumber="0" />
      </Representation>
REP
    done

    cat <<'MPD_CLOSE_ADAPT'
    </AdaptationSet>
MPD_CLOSE_ADAPT

    cat <<MPD_AUDIO
    <AdaptationSet id="1" mimeType="audio/mp4" contentType="audio" lang="en" segmentAlignment="true" subsegmentAlignment="true" subsegmentStartsWithSAP="1">
      <Label>English</Label>
      <Representation id="a-en" bandwidth="128000" audioSamplingRate="48000" codecs="mp4a.40.2">
        <AudioChannelConfiguration schemeIdUri="urn:mpeg:dash:23003:3:audio_channel_configuration:2011" value="2" />
        <SegmentTemplate timescale="1000" duration="6000" initialization="audio/en/init.mp4" media="audio/en/seg-\$Number%05d\$.m4s" startNumber="0" />
      </Representation>
    </AdaptationSet>
  </Period>
</MPD>
MPD_AUDIO
} > "${ABR_DIR}/manifest.mpd"

echo "[generate] Output generated at: ${ABR_DIR}"

VALIDATE_SCRIPT="$(dirname "$0")/validate-abr-structure.sh"
if [[ -x "${VALIDATE_SCRIPT}" ]]; then
    echo "[generate] Running validation..."
    "${VALIDATE_SCRIPT}" "${ABR_DIR}"
else
    echo "[generate] validate-abr-structure.sh not found or not executable, skipping validation"
fi
