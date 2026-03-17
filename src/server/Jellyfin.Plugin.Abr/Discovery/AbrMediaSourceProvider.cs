// <copyright file="AbrMediaSourceProvider.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr.Discovery
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using MediaBrowser.Controller.Entities;
    using MediaBrowser.Controller.Library;
    using MediaBrowser.Model.Dto;
    using MediaBrowser.Model.Entities;
    using MediaBrowser.Model.MediaInfo;

    /// <summary>
    /// Exposes ABR content as an additional media source for Jellyfin media items.
    /// </summary>
    public class AbrMediaSourceProvider : IMediaSourceProvider
    {
        private readonly AbrDiscoveryService discoveryService;

        /// <summary>
        /// Initializes a new instance of the <see cref="AbrMediaSourceProvider"/> class.
        /// </summary>
        /// <param name="discoveryService">The ABR discovery service.</param>
        public AbrMediaSourceProvider(AbrDiscoveryService discoveryService)
        {
            this.discoveryService = discoveryService;
        }

        /// <inheritdoc />
        public Task<IEnumerable<MediaSourceInfo>> GetMediaSources(BaseItem item, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(item);

            if (!this.discoveryService.TryGetAbrInfo(item.Id, out var abrInfo))
            {
                return Task.FromResult<IEnumerable<MediaSourceInfo>>(Array.Empty<MediaSourceInfo>());
            }

            var mediaStreams = new List<MediaStream>();
            var totalBitrate = 0L;

            var topVideo = abrInfo!.VideoQualities
                .OrderByDescending(q => q.Height)
                .FirstOrDefault();

            if (topVideo != null)
            {
                mediaStreams.Add(new MediaStream
                {
                    Type = MediaStreamType.Video,
                    Index = 0,
                    Codec = NormalizeVideoCodec(topVideo.Codec),
                    Width = topVideo.Width,
                    Height = topVideo.Height,
                    BitRate = (int)topVideo.Bandwidth,
                    IsDefault = true,
                });
                totalBitrate += topVideo.Bandwidth;
            }

            var defaultAudio = abrInfo.AudioTracks.FirstOrDefault(t => t.IsDefault)
                ?? abrInfo.AudioTracks.FirstOrDefault();

            if (defaultAudio != null)
            {
                mediaStreams.Add(new MediaStream
                {
                    Type = MediaStreamType.Audio,
                    Index = 1,
                    Codec = NormalizeAudioCodec(defaultAudio.Codec),
                    Language = defaultAudio.Language,
                    Channels = defaultAudio.Channels > 0 ? defaultAudio.Channels : 2,
                    SampleRate = defaultAudio.SampleRate > 0 ? defaultAudio.SampleRate : 48000,
                    BitRate = defaultAudio.Bandwidth > 0 ? (int)defaultAudio.Bandwidth : 128000,
                    IsDefault = true,
                });
                totalBitrate += defaultAudio.Bandwidth > 0 ? defaultAudio.Bandwidth : 128000;
            }

            var durationTicks = (long)(abrInfo.SegmentDuration * abrInfo.SegmentCount * TimeSpan.TicksPerSecond);

            var source = new MediaSourceInfo
            {
                Id = $"abr-{item.Id}",
                Path = $"/api/abr/{item.Id}/master.m3u8",
                Protocol = MediaProtocol.Http,
                Container = "hls",
                SupportsDirectPlay = true,
                SupportsDirectStream = false,
                SupportsTranscoding = false,
                IsRemote = false,
                Name = "ABR (Multi-Quality)",
                RequiresOpening = false,
                RequiresClosing = false,
                MediaStreams = mediaStreams,
                Bitrate = (int)totalBitrate,
                RunTimeTicks = durationTicks > 0 ? durationTicks : null,
            };

            return Task.FromResult<IEnumerable<MediaSourceInfo>>(new[] { source });
        }

        /// <inheritdoc />
        public Task<ILiveStream> OpenMediaSource(string openToken, List<ILiveStream> currentLiveStreams, CancellationToken cancellationToken)
        {
            throw new NotSupportedException("ABR media sources are static and do not support live stream opening.");
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Media codec identifiers are conventionally lowercase.")]
        private static string NormalizeVideoCodec(string codec)
        {
            if (string.IsNullOrEmpty(codec))
            {
                return "h264";
            }

            if (codec.StartsWith("avc1", StringComparison.OrdinalIgnoreCase)
                || codec.StartsWith("h264", StringComparison.OrdinalIgnoreCase))
            {
                return "h264";
            }

            if (codec.StartsWith("hev1", StringComparison.OrdinalIgnoreCase)
                || codec.StartsWith("hvc1", StringComparison.OrdinalIgnoreCase)
                || codec.StartsWith("hevc", StringComparison.OrdinalIgnoreCase))
            {
                return "hevc";
            }

            if (codec.StartsWith("av01", StringComparison.OrdinalIgnoreCase))
            {
                return "av1";
            }

            return codec.Split(',')[0].Trim().ToLowerInvariant();
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Media codec identifiers are conventionally lowercase.")]
        private static string NormalizeAudioCodec(string codec)
        {
            if (string.IsNullOrEmpty(codec))
            {
                return "aac";
            }

            if (codec.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase))
            {
                return "aac";
            }

            if (codec.StartsWith("opus", StringComparison.OrdinalIgnoreCase))
            {
                return "opus";
            }

            return codec.Split(',')[0].Trim().ToLowerInvariant();
        }
    }
}
