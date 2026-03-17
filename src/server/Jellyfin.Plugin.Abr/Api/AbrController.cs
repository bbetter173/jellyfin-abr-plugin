// <copyright file="AbrController.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr.Api
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.IO;
    using System.Linq;
    using System.Text.Json.Serialization;
    using System.Text.RegularExpressions;
    using System.Threading.Tasks;
    using Jellyfin.Plugin.Abr.Configuration;
    using Jellyfin.Plugin.Abr.Discovery;
    using Jellyfin.Plugin.Abr.Manifest;
    using Microsoft.AspNetCore.Authorization;
    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.Mvc;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Serves ABR metadata, manifests, and media files.
    /// </summary>
    [ApiController]
    [Route("api/abr")]
    [Authorize]
    public class AbrController : ControllerBase
    {
        private static readonly Regex PathSegmentRegex = new Regex(
            "^[a-zA-Z0-9\\-_.]+$",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(2));

        private static readonly Regex SegmentNumberRegex = new Regex(
            "^\\d{5}$",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(2));

        private readonly AbrDiscoveryService discoveryService;
        private readonly ManifestRewriter manifestRewriter;
        private readonly ILogger<AbrController> logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="AbrController"/> class.
        /// </summary>
        /// <param name="discoveryService">ABR discovery index service.</param>
        /// <param name="manifestRewriter">Manifest URI rewriter service.</param>
        /// <param name="logger">Logger instance.</param>
        public AbrController(
            AbrDiscoveryService discoveryService,
            ManifestRewriter manifestRewriter,
            ILogger<AbrController> logger)
        {
            ArgumentNullException.ThrowIfNull(discoveryService);
            ArgumentNullException.ThrowIfNull(manifestRewriter);
            ArgumentNullException.ThrowIfNull(logger);

            this.discoveryService = discoveryService;
            this.manifestRewriter = manifestRewriter;
            this.logger = logger;
        }

        /// <summary>
        /// Gets ABR metadata for an item.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <returns>ABR metadata response when found.</returns>
        [HttpGet("{itemId}/info")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public ActionResult<AbrInfoResponse> GetInfo([FromRoute] Guid itemId)
        {
            var config = AbrPlugin.Instance?.Configuration;
            if (config != null && !config.Enabled)
            {
                return this.NotFound();
            }

            if (!this.discoveryService.TryGetAbrInfo(itemId, out var info) || info is null)
            {
                return this.NotFound();
            }

            return this.Ok(new AbrInfoResponse(info));
        }

        /// <summary>
        /// Gets all discovered ABR items for the admin inventory view.
        /// </summary>
        /// <returns>Collection of all indexed ABR items.</returns>
        [HttpGet("inventory")]
        [Authorize(Policy = "RequiresElevation")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public ActionResult<IEnumerable<AbrItemInfo>> GetInventory()
        {
            return this.Ok(this.discoveryService.AllAbrItems.ToList());
        }

        /// <summary>
        /// Gets a rewritten HLS master playlist.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <returns>HLS master content.</returns>
        [HttpGet("{itemId}/master.m3u8")]
        [AllowAnonymous]
        [Produces("application/vnd.apple.mpegurl")]
        [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Path is checked by IsPathSafe before file access.")]
        public async Task<ActionResult> GetHlsMaster([FromRoute] Guid itemId)
        {
            if (!this.discoveryService.TryGetAbrInfo(itemId, out var info) || info is null)
            {
                return this.NotFound();
            }

            var path = Path.Combine(info.AbrDirectoryPath, "master.m3u8");
            if (!IsPathSafe(path, info.AbrDirectoryPath))
            {
                return this.BadRequest("Invalid path.");
            }

            string? content;
            try
            {
                content = await this.discoveryService.GetManifestContentAsync(path).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
#pragma warning disable CA1848
                this.logger.LogError(ex, "ABR: Failed to read manifest for item {ItemId}", itemId);
#pragma warning restore CA1848
                return this.StatusCode(StatusCodes.Status500InternalServerError);
            }

            if (content is null)
            {
                return this.NotFound();
            }

            var apiKey = ManifestRewriterExtensions.GetApiKeyFromRequest(this.Request);
            var rewritten = this.manifestRewriter.RewriteHlsMaster(content, itemId, "/api/abr", apiKey);
            this.Response.Headers.CacheControl = "public, max-age=3600";
            return this.Content(rewritten, "application/vnd.apple.mpegurl");
        }

        /// <summary>
        /// Gets a rewritten DASH MPD manifest.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <returns>DASH manifest content.</returns>
        [HttpGet("{itemId}/manifest.mpd")]
        [AllowAnonymous]
        [Produces("application/dash+xml")]
        [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Path is checked by IsPathSafe before file access.")]
        public async Task<ActionResult> GetDashManifest([FromRoute] Guid itemId)
        {
            if (!this.discoveryService.TryGetAbrInfo(itemId, out var info) || info is null)
            {
                return this.NotFound();
            }

            var path = Path.Combine(info.AbrDirectoryPath, "manifest.mpd");
            if (!IsPathSafe(path, info.AbrDirectoryPath))
            {
                return this.BadRequest("Invalid path.");
            }

            string? content;
            try
            {
                content = await this.discoveryService.GetManifestContentAsync(path).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
#pragma warning disable CA1848
                this.logger.LogError(ex, "ABR: Failed to read manifest for item {ItemId}", itemId);
#pragma warning restore CA1848
                return this.StatusCode(StatusCodes.Status500InternalServerError);
            }

            if (content is null)
            {
                return this.NotFound();
            }

            var apiKey = ManifestRewriterExtensions.GetApiKeyFromRequest(this.Request);
            var rewritten = this.manifestRewriter.RewriteDashMpd(content, itemId, "/api/abr", apiKey);
            this.Response.Headers.CacheControl = "public, max-age=3600";
            return this.Content(rewritten, "application/dash+xml");
        }

        /// <summary>
        /// Gets a rewritten HLS video playlist for a quality tier.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <param name="quality">Video quality label.</param>
        /// <returns>HLS playlist content.</returns>
        [HttpGet("{itemId}/video/{quality}/playlist.m3u8")]
        [AllowAnonymous]
        [Produces("application/vnd.apple.mpegurl")]
        [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Path segment is validated and final path is constrained to ABR directory.")]
        public async Task<ActionResult> GetVideoPlaylist([FromRoute] Guid itemId, [FromRoute] string quality)
        {
            if (!ValidatePathSegment(quality))
            {
                return this.BadRequest("Invalid quality parameter.");
            }

            if (!this.discoveryService.TryGetAbrInfo(itemId, out var info) || info is null)
            {
                return this.NotFound();
            }

            var path = Path.Combine(info.AbrDirectoryPath, "video", quality, "playlist.m3u8");
            if (!IsPathSafe(path, info.AbrDirectoryPath))
            {
                return this.BadRequest("Invalid path.");
            }

            string? content;
            try
            {
                content = await this.discoveryService.GetManifestContentAsync(path).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
#pragma warning disable CA1848
                this.logger.LogError(ex, "ABR: Failed to read manifest for item {ItemId}", itemId);
#pragma warning restore CA1848
                return this.StatusCode(StatusCodes.Status500InternalServerError);
            }

            if (content is null)
            {
                return this.NotFound();
            }

            var apiKey = ManifestRewriterExtensions.GetApiKeyFromRequest(this.Request);
            var rewritten = this.manifestRewriter.RewriteHlsPlaylist(content, itemId, "video", quality, "/api/abr", apiKey);
            this.Response.Headers.CacheControl = "public, max-age=3600";
            return this.Content(rewritten, "application/vnd.apple.mpegurl");
        }

        /// <summary>
        /// Gets a video initialization segment.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <param name="quality">Video quality label.</param>
        /// <returns>Video init segment file result.</returns>
        [HttpGet("{itemId}/video/{quality}/init.mp4")]
        [AllowAnonymous]
        [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Path segment is validated and final path is constrained to ABR directory.")]
        public ActionResult GetVideoInit([FromRoute] Guid itemId, [FromRoute] string quality)
        {
            if (!ValidatePathSegment(quality))
            {
                return this.BadRequest("Invalid quality parameter.");
            }

            if (!this.discoveryService.TryGetAbrInfo(itemId, out var info) || info is null)
            {
                return this.NotFound();
            }

            var path = Path.Combine(info.AbrDirectoryPath, "video", quality, "init.mp4");
            if (!IsPathSafe(path, info.AbrDirectoryPath))
            {
                return this.BadRequest("Invalid path.");
            }

            if (!System.IO.File.Exists(path))
            {
                return this.NotFound();
            }

            this.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            this.Response.Headers.AcceptRanges = "bytes";
            return new PhysicalFileResult(path, "video/mp4") { EnableRangeProcessing = true };
        }

        /// <summary>
        /// Gets a video media segment.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <param name="quality">Video quality label.</param>
        /// <param name="number">Five-digit segment number.</param>
        /// <returns>Video segment file result.</returns>
        [HttpGet("{itemId}/video/{quality}/seg-{number}.m4s")]
        [AllowAnonymous]
        [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Path segment and number are validated and final path is constrained to ABR directory.")]
        public ActionResult GetVideoSegment([FromRoute] Guid itemId, [FromRoute] string quality, [FromRoute] string number)
        {
            if (!ValidatePathSegment(quality) || !ValidateSegmentNumber(number))
            {
                return this.BadRequest("Invalid parameters.");
            }

            if (!this.discoveryService.TryGetAbrInfo(itemId, out var info) || info is null)
            {
                return this.NotFound();
            }

            var path = Path.Combine(info.AbrDirectoryPath, "video", quality, $"seg-{number}.m4s");
            if (!IsPathSafe(path, info.AbrDirectoryPath))
            {
                return this.BadRequest("Invalid path.");
            }

            if (!System.IO.File.Exists(path))
            {
                return this.NotFound();
            }

            this.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            this.Response.Headers.AcceptRanges = "bytes";
            return new PhysicalFileResult(path, "video/mp4") { EnableRangeProcessing = true };
        }

        /// <summary>
        /// Gets a rewritten HLS audio playlist for a language track.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <param name="lang">Audio language/track name.</param>
        /// <returns>HLS playlist content.</returns>
        [HttpGet("{itemId}/audio/{lang}/playlist.m3u8")]
        [AllowAnonymous]
        [Produces("application/vnd.apple.mpegurl")]
        [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Path segment is validated and final path is constrained to ABR directory.")]
        public async Task<ActionResult> GetAudioPlaylist([FromRoute] Guid itemId, [FromRoute] string lang)
        {
            if (!ValidatePathSegment(lang))
            {
                return this.BadRequest("Invalid lang parameter.");
            }

            if (!this.discoveryService.TryGetAbrInfo(itemId, out var info) || info is null)
            {
                return this.NotFound();
            }

            var path = Path.Combine(info.AbrDirectoryPath, "audio", lang, "playlist.m3u8");
            if (!IsPathSafe(path, info.AbrDirectoryPath))
            {
                return this.BadRequest("Invalid path.");
            }

            string? content;
            try
            {
                content = await this.discoveryService.GetManifestContentAsync(path).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
#pragma warning disable CA1848
                this.logger.LogError(ex, "ABR: Failed to read manifest for item {ItemId}", itemId);
#pragma warning restore CA1848
                return this.StatusCode(StatusCodes.Status500InternalServerError);
            }

            if (content is null)
            {
                return this.NotFound();
            }

            var apiKey = ManifestRewriterExtensions.GetApiKeyFromRequest(this.Request);
            var rewritten = this.manifestRewriter.RewriteHlsPlaylist(content, itemId, "audio", lang, "/api/abr", apiKey);
            this.Response.Headers.CacheControl = "public, max-age=3600";
            return this.Content(rewritten, "application/vnd.apple.mpegurl");
        }

        /// <summary>
        /// Gets an audio initialization segment.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <param name="lang">Audio language/track name.</param>
        /// <returns>Audio init segment file result.</returns>
        [HttpGet("{itemId}/audio/{lang}/init.mp4")]
        [AllowAnonymous]
        [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Path segment is validated and final path is constrained to ABR directory.")]
        public ActionResult GetAudioInit([FromRoute] Guid itemId, [FromRoute] string lang)
        {
            if (!ValidatePathSegment(lang))
            {
                return this.BadRequest("Invalid lang parameter.");
            }

            if (!this.discoveryService.TryGetAbrInfo(itemId, out var info) || info is null)
            {
                return this.NotFound();
            }

            var path = Path.Combine(info.AbrDirectoryPath, "audio", lang, "init.mp4");
            if (!IsPathSafe(path, info.AbrDirectoryPath))
            {
                return this.BadRequest("Invalid path.");
            }

            if (!System.IO.File.Exists(path))
            {
                return this.NotFound();
            }

            this.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            this.Response.Headers.AcceptRanges = "bytes";
            return new PhysicalFileResult(path, "audio/mp4") { EnableRangeProcessing = true };
        }

        /// <summary>
        /// Gets an audio media segment.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <param name="lang">Audio language/track name.</param>
        /// <param name="number">Five-digit segment number.</param>
        /// <returns>Audio segment file result.</returns>
        [HttpGet("{itemId}/audio/{lang}/seg-{number}.m4s")]
        [AllowAnonymous]
        [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Path segment and number are validated and final path is constrained to ABR directory.")]
        public ActionResult GetAudioSegment([FromRoute] Guid itemId, [FromRoute] string lang, [FromRoute] string number)
        {
            if (!ValidatePathSegment(lang) || !ValidateSegmentNumber(number))
            {
                return this.BadRequest("Invalid parameters.");
            }

            if (!this.discoveryService.TryGetAbrInfo(itemId, out var info) || info is null)
            {
                return this.NotFound();
            }

            var path = Path.Combine(info.AbrDirectoryPath, "audio", lang, $"seg-{number}.m4s");
            if (!IsPathSafe(path, info.AbrDirectoryPath))
            {
                return this.BadRequest("Invalid path.");
            }

            if (!System.IO.File.Exists(path))
            {
                return this.NotFound();
            }

            this.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            this.Response.Headers.AcceptRanges = "bytes";
            return new PhysicalFileResult(path, "audio/mp4") { EnableRangeProcessing = true };
        }

        /// <summary>
        /// Gets a static client script file from embedded resources.
        /// </summary>
        /// <param name="filename">The filename to serve (loader.js, shaka-abr-player.js, or shaka-player.compiled.js).</param>
        /// <returns>JavaScript file content.</returns>
        [HttpGet("static/{filename}")]
        [AllowAnonymous]
        [Produces("application/javascript")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public ActionResult GetStaticFile([FromRoute] string filename)
        {
            ArgumentNullException.ThrowIfNull(filename);

            // Only allow specific known filenames — prevent arbitrary resource enumeration
            var allowedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "loader.js",
                "shaka-abr-player.js",
                "shaka-player.compiled.js",
            };

            if (!allowedFiles.Contains(filename))
            {
                return this.NotFound();
            }

            var assembly = this.GetType().Assembly;
            var resourceName = $"Jellyfin.Plugin.Abr.ClientScripts.{filename}";
            var stream = assembly.GetManifestResourceStream(resourceName);

            if (stream == null)
            {
                return this.NotFound();
            }

            var cacheMaxAge = filename.Equals("shaka-player.compiled.js", StringComparison.OrdinalIgnoreCase)
                ? "public, max-age=31536000, immutable"
                : "public, max-age=86400";

            this.Response.Headers.CacheControl = cacheMaxAge;
            return this.File(stream, "application/javascript");
        }

        private static bool ValidatePathSegment(string segment)
        {
            return !string.IsNullOrEmpty(segment)
                && segment.Length <= 50
                && PathSegmentRegex.IsMatch(segment)
                && !segment.Contains("..", StringComparison.Ordinal);
        }

        private static bool ValidateSegmentNumber(string number)
        {
            return SegmentNumberRegex.IsMatch(number);
        }

        private static bool IsPathSafe(string path, string abrDir)
        {
            var normalizedPath = Path.GetFullPath(path);
            var normalizedDir = Path.GetFullPath(abrDir);
            return normalizedPath.StartsWith(normalizedDir + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || normalizedPath == normalizedDir;
        }

        /// <summary>
        /// Response envelope for ABR item metadata.
        /// </summary>
        [SuppressMessage("Design", "CA1034:Nested types should not be visible", Justification = "Task requires this response DTO to be returned by the controller action.")]
        public sealed class AbrInfoResponse
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="AbrInfoResponse"/> class.
            /// </summary>
            /// <param name="info">Discovered ABR metadata.</param>
            public AbrInfoResponse(AbrItemInfo info)
            {
                ArgumentNullException.ThrowIfNull(info);

                var formats = new List<string>();
                if (info.HasHls)
                {
                    formats.Add("hls");
                }

                if (info.HasDash)
                {
                    formats.Add("dash");
                }

                this.ItemId = info.ItemId;
                this.Available = info.HasHls || info.HasDash;
                this.Formats = formats;
                this.Video = new AbrVideoInfoResponse(info.VideoQualities)
                {
                    SegmentDuration = info.SegmentDuration,
                    SegmentCount = info.SegmentCount,
                };
                this.Audio = new AbrAudioInfoResponse(info.AudioTracks);
            }

            /// <summary>
            /// Gets the Jellyfin item ID.
            /// </summary>
            public Guid ItemId { get; }

            /// <summary>
            /// Gets a value indicating whether ABR is available.
            /// </summary>
            public bool Available { get; }

            /// <summary>
            /// Gets available ABR manifest formats.
            /// </summary>
            public IReadOnlyList<string> Formats { get; } = Array.Empty<string>();

            /// <summary>
            /// Gets video metadata details.
            /// </summary>
            public AbrVideoInfoResponse Video { get; } = new AbrVideoInfoResponse(Array.Empty<VideoQuality>());

            /// <summary>
            /// Gets audio metadata details.
            /// </summary>
            public AbrAudioInfoResponse Audio { get; } = new AbrAudioInfoResponse(Array.Empty<AudioTrack>());
        }

        /// <summary>
        /// Video metadata in ABR info responses.
        /// </summary>
        [SuppressMessage("Design", "CA1034:Nested types should not be visible", Justification = "Task requires this response DTO to be serialized in API response.")]
        public sealed class AbrVideoInfoResponse
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="AbrVideoInfoResponse"/> class.
            /// </summary>
            /// <param name="qualities">Discovered video quality tiers.</param>
            public AbrVideoInfoResponse(IEnumerable<VideoQuality> qualities)
            {
                ArgumentNullException.ThrowIfNull(qualities);

                var mapped = new List<AbrVideoQualityResponse>();
                foreach (var quality in qualities)
                {
                    mapped.Add(new AbrVideoQualityResponse(quality));
                }

                this.Qualities = mapped;
            }

            /// <summary>
            /// Gets discovered video quality tiers.
            /// </summary>
            public IReadOnlyList<AbrVideoQualityResponse> Qualities { get; } = Array.Empty<AbrVideoQualityResponse>();

            /// <summary>
            /// Gets segment duration in seconds when known.
            /// </summary>
            public double SegmentDuration { get; init; }

            /// <summary>
            /// Gets segment count when known.
            /// </summary>
            public int SegmentCount { get; init; }
        }

        /// <summary>
        /// Audio metadata in ABR info responses.
        /// </summary>
        [SuppressMessage("Design", "CA1034:Nested types should not be visible", Justification = "Task requires this response DTO to be serialized in API response.")]
        public sealed class AbrAudioInfoResponse
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="AbrAudioInfoResponse"/> class.
            /// </summary>
            /// <param name="tracks">Discovered audio tracks.</param>
            public AbrAudioInfoResponse(IEnumerable<AudioTrack> tracks)
            {
                ArgumentNullException.ThrowIfNull(tracks);

                var mapped = new List<AbrAudioTrackResponse>();
                foreach (var track in tracks)
                {
                    mapped.Add(new AbrAudioTrackResponse(track));
                }

                this.Tracks = mapped;
            }

            /// <summary>
            /// Gets discovered audio tracks.
            /// </summary>
            public IReadOnlyList<AbrAudioTrackResponse> Tracks { get; } = Array.Empty<AbrAudioTrackResponse>();
        }

        /// <summary>
        /// Video quality entry in ABR info responses.
        /// </summary>
        [SuppressMessage("Design", "CA1034:Nested types should not be visible", Justification = "Task requires this response DTO to be serialized in API response.")]
        public sealed class AbrVideoQualityResponse
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="AbrVideoQualityResponse"/> class.
            /// </summary>
            /// <param name="quality">Discovered video quality.</param>
            public AbrVideoQualityResponse(VideoQuality quality)
            {
                ArgumentNullException.ThrowIfNull(quality);

                this.Label = quality.Label;
                this.Width = quality.Width;
                this.Height = quality.Height;
                this.Bandwidth = quality.Bandwidth;
                this.Codec = quality.Codec;
            }

            /// <summary>
            /// Gets quality label.
            /// </summary>
            public string Label { get; } = string.Empty;

            /// <summary>
            /// Gets width in pixels.
            /// </summary>
            public int Width { get; }

            /// <summary>
            /// Gets height in pixels.
            /// </summary>
            public int Height { get; }

            /// <summary>
            /// Gets bitrate in bits per second.
            /// </summary>
            public long Bandwidth { get; }

            /// <summary>
            /// Gets codec string.
            /// </summary>
            public string Codec { get; } = string.Empty;
        }

        /// <summary>
        /// Audio track entry in ABR info responses.
        /// </summary>
        [SuppressMessage("Design", "CA1034:Nested types should not be visible", Justification = "Task requires this response DTO to be serialized in API response.")]
        public sealed class AbrAudioTrackResponse
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="AbrAudioTrackResponse"/> class.
            /// </summary>
            /// <param name="track">Discovered audio track.</param>
            public AbrAudioTrackResponse(AudioTrack track)
            {
                ArgumentNullException.ThrowIfNull(track);

                this.Language = track.Language;
                this.Label = track.Label;
                this.Default = track.IsDefault;
                this.Bandwidth = track.Bandwidth;
                this.Codec = track.Codec;
                this.Channels = track.Channels;
                this.SampleRate = track.SampleRate;
            }

            /// <summary>
            /// Gets language code.
            /// </summary>
            public string Language { get; } = string.Empty;

            /// <summary>
            /// Gets human-readable label.
            /// </summary>
            public string Label { get; } = string.Empty;

            /// <summary>
            /// Gets a value indicating whether this is the default track.
            /// </summary>
            [JsonPropertyName("default")]
            public bool Default { get; }

            /// <summary>
            /// Gets bitrate in bits per second.
            /// </summary>
            public long Bandwidth { get; }

            /// <summary>
            /// Gets codec string.
            /// </summary>
            public string Codec { get; } = string.Empty;

            /// <summary>
            /// Gets channel count.
            /// </summary>
            public int Channels { get; }

            /// <summary>
            /// Gets sample rate in Hz.
            /// </summary>
            public int SampleRate { get; }
        }
    }
}
