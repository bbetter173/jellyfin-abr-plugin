#!/usr/bin/env bash
# validate-abr-structure.sh
# Validates a .abr/ directory against the ABR Output Format Spec.
#
# Usage:  validate-abr-structure.sh <path-to-.abr-dir>
# Exit 0: valid (all checks passed)
# Exit 1: one or more violations found (details printed to stderr)
# Exit 2: usage error

set -euo pipefail

# ------------------------------------------------------------------------------
# Counters + helpers
# ------------------------------------------------------------------------------

VIOLATIONS=0
CHECKS=0

check_pass() { CHECKS=$((CHECKS + 1)); }
check_fail() { echo "[FAIL] $1" >&2; VIOLATIONS=$((VIOLATIONS + 1)); CHECKS=$((CHECKS + 1)); }

# ------------------------------------------------------------------------------
# Argument validation
# ------------------------------------------------------------------------------

if [[ $# -ne 1 ]]; then
    echo "Usage: $(basename "$0") <path-to-.abr-dir>" >&2
    exit 2
fi

ABR_DIR="${1%/}"

# ------------------------------------------------------------------------------
# Check 1: Directory exists
# ------------------------------------------------------------------------------

if [[ ! -d "${ABR_DIR}" ]]; then
    echo "[FAIL] Directory does not exist: ${ABR_DIR}" >&2
    echo "[validate] FAIL: 1 violations found (1 checks total) in: ${ABR_DIR}" >&2
    exit 1
fi
check_pass

# ------------------------------------------------------------------------------
# Check 2: master.m3u8 exists at root
# ------------------------------------------------------------------------------

if [[ -f "${ABR_DIR}/master.m3u8" ]]; then
    check_pass
else
    check_fail "master.m3u8 not found: ${ABR_DIR}/master.m3u8"
fi

# ------------------------------------------------------------------------------
# Check 3: manifest.mpd exists at root
# ------------------------------------------------------------------------------

if [[ -f "${ABR_DIR}/manifest.mpd" ]]; then
    check_pass
else
    check_fail "manifest.mpd not found: ${ABR_DIR}/manifest.mpd"
fi

# ------------------------------------------------------------------------------
# Check 4: At least one video/<quality>/ subdirectory
# ------------------------------------------------------------------------------

VIDEO_DIR="${ABR_DIR}/video"
VIDEO_QUALITIES=()

if [[ ! -d "${VIDEO_DIR}" ]]; then
    check_fail "video/ directory not found: ${VIDEO_DIR}"
else
    while IFS= read -r -d '' qdir; do
        VIDEO_QUALITIES+=("$(basename "${qdir}")")
    done < <(find "${VIDEO_DIR}" -mindepth 1 -maxdepth 1 -type d -print0 | sort -z)

    if [[ ${#VIDEO_QUALITIES[@]} -eq 0 ]]; then
        check_fail "No video/<quality>/ subdirectories found in ${VIDEO_DIR}"
    else
        check_pass
    fi
fi

# ------------------------------------------------------------------------------
# Check 5: At least one audio/<lang>/ subdirectory
# ------------------------------------------------------------------------------

AUDIO_DIR="${ABR_DIR}/audio"
AUDIO_LANGS=()

if [[ ! -d "${AUDIO_DIR}" ]]; then
    check_fail "audio/ directory not found: ${AUDIO_DIR}"
else
    while IFS= read -r -d '' ldir; do
        AUDIO_LANGS+=("$(basename "${ldir}")")
    done < <(find "${AUDIO_DIR}" -mindepth 1 -maxdepth 1 -type d -print0 | sort -z)

    if [[ ${#AUDIO_LANGS[@]} -eq 0 ]]; then
        check_fail "No audio/<lang>/ subdirectories found in ${AUDIO_DIR}"
    else
        check_pass
    fi
fi

# ------------------------------------------------------------------------------
# Checks 6-8, 12-13, 17-19: per video quality
# Check 14 is deferred until after the loop (needs all counts)
# ------------------------------------------------------------------------------

VIDEO_SEG_COUNTS=()

for QUALITY in "${VIDEO_QUALITIES[@]}"; do
    QUALITY_DIR="${VIDEO_DIR}/${QUALITY}"
    PLAYLIST="${QUALITY_DIR}/playlist.m3u8"

    # Check 6: init.mp4 exists
    if [[ -f "${QUALITY_DIR}/init.mp4" ]]; then
        check_pass
    else
        check_fail "video/${QUALITY}/init.mp4 not found"
    fi

    # Check 7: playlist.m3u8 exists
    PLAYLIST_EXISTS=false
    if [[ -f "${PLAYLIST}" ]]; then
        check_pass
        PLAYLIST_EXISTS=true
    else
        check_fail "video/${QUALITY}/playlist.m3u8 not found"
    fi

    # Check 8: at least one seg-*.m4s
    FILE_SEG_COUNT=$(find "${QUALITY_DIR}" -name "seg-*.m4s" | wc -l | tr -d ' ')
    VIDEO_SEG_COUNTS+=("${FILE_SEG_COUNT}")
    if [[ "${FILE_SEG_COUNT}" -gt 0 ]]; then
        check_pass
    else
        check_fail "video/${QUALITY}/ contains no seg-*.m4s files"
    fi

    # Check 12: all seg-*.m4s match seg-[0-9]{5}.m4s pattern
    BAD_SEGS=()
    while IFS= read -r -d '' seg; do
        segname="$(basename "${seg}")"
        if [[ ! "${segname}" =~ ^seg-[0-9]{5}\.m4s$ ]]; then
            BAD_SEGS+=("${segname}")
        fi
    done < <(find "${QUALITY_DIR}" -name "seg-*.m4s" -print0 | sort -z)

    if [[ ${#BAD_SEGS[@]} -eq 0 ]]; then
        check_pass
    else
        check_fail "video/${QUALITY}/ segments with invalid names: ${BAD_SEGS[*]}"
    fi

    # Check 13: zero-based (seg-00000.m4s exists)
    if [[ -f "${QUALITY_DIR}/seg-00000.m4s" ]]; then
        check_pass
    else
        check_fail "video/${QUALITY}/seg-00000.m4s missing (segments must be zero-based)"
    fi

    if [[ "${PLAYLIST_EXISTS}" == "true" ]]; then
        # Check 17: #EXT-X-MAP:URI="init.mp4" required for fMP4/CMAF
        if grep -q '#EXT-X-MAP:URI="init.mp4"' "${PLAYLIST}"; then
            check_pass
        else
            check_fail "video/${QUALITY}/playlist.m3u8 missing: #EXT-X-MAP:URI=\"init.mp4\""
        fi

        # Check 18: ends with #EXT-X-ENDLIST
        if grep -q '^#EXT-X-ENDLIST' "${PLAYLIST}"; then
            check_pass
        else
            check_fail "video/${QUALITY}/playlist.m3u8 missing: #EXT-X-ENDLIST"
        fi

        # Check 19: HLS playlist segment count matches files on disk
        PLAYLIST_SEG_COUNT=$(grep -c '^#EXTINF:' "${PLAYLIST}" || echo 0)
        if [[ "${PLAYLIST_SEG_COUNT}" -eq "${FILE_SEG_COUNT}" ]]; then
            check_pass
        else
            check_fail "video/${QUALITY}/playlist.m3u8 has ${PLAYLIST_SEG_COUNT} #EXTINF entries but ${FILE_SEG_COUNT} seg-*.m4s files on disk"
        fi
    fi
done

# Check 14: segment counts match across all video qualities
if [[ ${#VIDEO_QUALITIES[@]} -gt 1 ]]; then
    FIRST_COUNT="${VIDEO_SEG_COUNTS[0]}"
    FIRST_Q="${VIDEO_QUALITIES[0]}"
    COUNT_OK=true
    for i in "${!VIDEO_SEG_COUNTS[@]}"; do
        if [[ $i -eq 0 ]]; then
            continue
        fi
        if [[ "${VIDEO_SEG_COUNTS[$i]}" -ne "${FIRST_COUNT}" ]]; then
            check_fail "video/${VIDEO_QUALITIES[$i]}/ has ${VIDEO_SEG_COUNTS[$i]} segments but video/${FIRST_Q}/ has ${FIRST_COUNT} (must match)"
            COUNT_OK=false
        fi
    done
    if [[ "${COUNT_OK}" == "true" ]]; then
        check_pass
    fi
elif [[ ${#VIDEO_QUALITIES[@]} -eq 1 ]]; then
    check_pass  # single quality trivially aligned
fi

# ------------------------------------------------------------------------------
# Checks 9-11, 12-13, 17-19: per audio language
# ------------------------------------------------------------------------------

for LANG in "${AUDIO_LANGS[@]}"; do
    LANG_DIR="${AUDIO_DIR}/${LANG}"
    PLAYLIST="${LANG_DIR}/playlist.m3u8"

    # Check 9: init.mp4 exists
    if [[ -f "${LANG_DIR}/init.mp4" ]]; then
        check_pass
    else
        check_fail "audio/${LANG}/init.mp4 not found"
    fi

    # Check 10: playlist.m3u8 exists
    PLAYLIST_EXISTS=false
    if [[ -f "${PLAYLIST}" ]]; then
        check_pass
        PLAYLIST_EXISTS=true
    else
        check_fail "audio/${LANG}/playlist.m3u8 not found"
    fi

    # Check 11: at least one seg-*.m4s
    FILE_SEG_COUNT=$(find "${LANG_DIR}" -name "seg-*.m4s" | wc -l | tr -d ' ')
    if [[ "${FILE_SEG_COUNT}" -gt 0 ]]; then
        check_pass
    else
        check_fail "audio/${LANG}/ contains no seg-*.m4s files"
    fi

    # Check 12: all seg-*.m4s match seg-[0-9]{5}.m4s pattern
    BAD_SEGS=()
    while IFS= read -r -d '' seg; do
        segname="$(basename "${seg}")"
        if [[ ! "${segname}" =~ ^seg-[0-9]{5}\.m4s$ ]]; then
            BAD_SEGS+=("${segname}")
        fi
    done < <(find "${LANG_DIR}" -name "seg-*.m4s" -print0 | sort -z)

    if [[ ${#BAD_SEGS[@]} -eq 0 ]]; then
        check_pass
    else
        check_fail "audio/${LANG}/ segments with invalid names: ${BAD_SEGS[*]}"
    fi

    # Check 13: zero-based (seg-00000.m4s exists)
    if [[ -f "${LANG_DIR}/seg-00000.m4s" ]]; then
        check_pass
    else
        check_fail "audio/${LANG}/seg-00000.m4s missing (segments must be zero-based)"
    fi

    if [[ "${PLAYLIST_EXISTS}" == "true" ]]; then
        # Check 17: #EXT-X-MAP:URI="init.mp4"
        if grep -q '#EXT-X-MAP:URI="init.mp4"' "${PLAYLIST}"; then
            check_pass
        else
            check_fail "audio/${LANG}/playlist.m3u8 missing: #EXT-X-MAP:URI=\"init.mp4\""
        fi

        # Check 18: ends with #EXT-X-ENDLIST
        if grep -q '^#EXT-X-ENDLIST' "${PLAYLIST}"; then
            check_pass
        else
            check_fail "audio/${LANG}/playlist.m3u8 missing: #EXT-X-ENDLIST"
        fi

        # Check 19: HLS playlist segment count matches files on disk
        PLAYLIST_SEG_COUNT=$(grep -c '^#EXTINF:' "${PLAYLIST}" || echo 0)
        if [[ "${PLAYLIST_SEG_COUNT}" -eq "${FILE_SEG_COUNT}" ]]; then
            check_pass
        else
            check_fail "audio/${LANG}/playlist.m3u8 has ${PLAYLIST_SEG_COUNT} #EXTINF entries but ${FILE_SEG_COUNT} seg-*.m4s files on disk"
        fi
    fi
done

# ------------------------------------------------------------------------------
# Check 15: master.m3u8 contains #EXT-X-VERSION:7
# Check 16: master.m3u8 contains at least one #EXT-X-STREAM-INF: line
# ------------------------------------------------------------------------------

if [[ -f "${ABR_DIR}/master.m3u8" ]]; then
    if grep -q '^#EXT-X-VERSION:7' "${ABR_DIR}/master.m3u8"; then
        check_pass
    else
        check_fail "master.m3u8 does not contain #EXT-X-VERSION:7"
    fi

    STREAM_COUNT=$(grep -c '^#EXT-X-STREAM-INF:' "${ABR_DIR}/master.m3u8" || echo 0)
    if [[ "${STREAM_COUNT}" -gt 0 ]]; then
        check_pass
    else
        check_fail "master.m3u8 contains no #EXT-X-STREAM-INF: lines"
    fi
fi

# ------------------------------------------------------------------------------
# Check 20: manifest.mpd basic DASH structure
# ------------------------------------------------------------------------------

if [[ -f "${ABR_DIR}/manifest.mpd" ]]; then
    if grep -q '<MPD' "${ABR_DIR}/manifest.mpd"; then
        check_pass
    else
        check_fail "manifest.mpd missing <MPD element"
    fi

    if grep -q 'initialization=' "${ABR_DIR}/manifest.mpd"; then
        check_pass
    else
        check_fail "manifest.mpd missing initialization= attribute (required for DASH SegmentTemplate)"
    fi
fi

# ------------------------------------------------------------------------------
# Summary
# ------------------------------------------------------------------------------

if [[ ${VIOLATIONS} -eq 0 ]]; then
    echo "[validate] PASS: ${CHECKS} checks passed for: ${ABR_DIR}"
    exit 0
else
    echo "[validate] FAIL: ${VIOLATIONS} violations found (${CHECKS} checks total) in: ${ABR_DIR}" >&2
    exit 1
fi
