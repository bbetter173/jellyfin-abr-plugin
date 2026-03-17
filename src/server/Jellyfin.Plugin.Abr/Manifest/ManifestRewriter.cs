// <copyright file="ManifestRewriter.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr.Manifest
{
    using System;
    using System.Diagnostics.CodeAnalysis;
    using System.Text;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Rewrites relative paths in pre-generated HLS and DASH manifests to API-routed URLs.
    /// </summary>
    public class ManifestRewriter
    {
        private static readonly Regex HlsMediaUriRegex = new Regex(
            @"URI=""(?<uri>[^""]+)""",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(2));

        private static readonly Regex DashInitializationRegex = new Regex(
            @"initialization=""(?<path>[^""]+)""",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(2));

        private static readonly Regex DashMediaRegex = new Regex(
            @"media=""(?<path>[^""]+)""",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(2));

        /// <summary>
        /// Rewrites relative URIs in an HLS master playlist to API-routed URLs.
        /// </summary>
        /// <param name="content">Raw master.m3u8 content from disk.</param>
        /// <param name="itemId">Jellyfin item GUID.</param>
        /// <param name="baseUrl">API base URL (default: "/api/abr").</param>
        /// <param name="apiKey">Optional API key to append as query parameter.</param>
        /// <returns>Rewritten manifest content.</returns>
        [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance method preserved for testability and future extensibility.")]
        [SuppressMessage("Design", "CA1054:Uri parameters should not be strings", Justification = "baseUrl is an API path prefix requiring a string default value, not a full URI.")]
        public string RewriteHlsMaster(string content, Guid itemId, string baseUrl = "/api/abr", string? apiKey = null)
        {
            if (string.IsNullOrEmpty(content))
            {
                return content;
            }

            var prefix = $"{baseUrl}/{itemId}";
            var lines = content.Split('\n');
            var sb = new StringBuilder(content.Length);

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];

                if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.OrdinalIgnoreCase))
                {
                    // Rewrite URI="..." attribute inside #EXT-X-MEDIA lines
                    var rewritten = HlsMediaUriRegex.Replace(line, match =>
                    {
                        var uri = match.Groups["uri"].Value;
                        var newUri = AppendApiKey($"{prefix}/{uri}", apiKey);
                        return $"URI=\"{newUri}\"";
                    });

                    sb.Append(rewritten);
                }
                else if (!line.StartsWith('#') && !string.IsNullOrWhiteSpace(line))
                {
                    // Bare URI line (stream playlist reference)
                    var trimmed = line.TrimEnd('\r');
                    var newUri = AppendApiKey($"{prefix}/{trimmed}", apiKey);
                    sb.Append(line.EndsWith('\r') ? newUri + "\r" : newUri);
                }
                else
                {
                    sb.Append(line);
                }

                if (i < lines.Length - 1)
                {
                    sb.Append('\n');
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Rewrites segment and init segment URIs in an HLS variant/audio playlist.
        /// </summary>
        /// <param name="content">Raw playlist.m3u8 content from disk.</param>
        /// <param name="itemId">Jellyfin item GUID.</param>
        /// <param name="trackType">Track type: "video" or "audio".</param>
        /// <param name="trackName">Track name: quality label (e.g., "1080p") or language code (e.g., "en").</param>
        /// <param name="baseUrl">API base URL.</param>
        /// <param name="apiKey">Optional API key.</param>
        /// <returns>Rewritten playlist content.</returns>
        [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance method preserved for testability and future extensibility.")]
        [SuppressMessage("Design", "CA1054:Uri parameters should not be strings", Justification = "baseUrl is an API path prefix requiring a string default value, not a full URI.")]
        public string RewriteHlsPlaylist(string content, Guid itemId, string trackType, string trackName, string baseUrl = "/api/abr", string? apiKey = null)
        {
            if (string.IsNullOrEmpty(content))
            {
                return content;
            }

            var prefix = $"{baseUrl}/{itemId}/{trackType}/{trackName}";
            var lines = content.Split('\n');
            var sb = new StringBuilder(content.Length);

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];

                if (line.StartsWith("#EXT-X-MAP:", StringComparison.OrdinalIgnoreCase))
                {
                    // Rewrite URI="..." attribute inside #EXT-X-MAP lines
                    var rewritten = HlsMediaUriRegex.Replace(line, match =>
                    {
                        var uri = match.Groups["uri"].Value;
                        var newUri = AppendApiKey($"{prefix}/{uri}", apiKey);
                        return $"URI=\"{newUri}\"";
                    });

                    sb.Append(rewritten);
                }
                else if (!line.StartsWith('#') && !string.IsNullOrWhiteSpace(line))
                {
                    // Bare segment URI line
                    var trimmed = line.TrimEnd('\r');
                    var newUri = AppendApiKey($"{prefix}/{trimmed}", apiKey);
                    sb.Append(line.EndsWith('\r') ? newUri + "\r" : newUri);
                }
                else
                {
                    sb.Append(line);
                }

                if (i < lines.Length - 1)
                {
                    sb.Append('\n');
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Rewrites initialization and media template paths in a DASH MPD manifest.
        /// </summary>
        /// <param name="content">Raw manifest.mpd content from disk.</param>
        /// <param name="itemId">Jellyfin item GUID.</param>
        /// <param name="baseUrl">API base URL.</param>
        /// <param name="apiKey">Optional API key.</param>
        /// <returns>Rewritten MPD content.</returns>
        [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance method preserved for testability and future extensibility.")]
        [SuppressMessage("Design", "CA1054:Uri parameters should not be strings", Justification = "baseUrl is an API path prefix requiring a string default value, not a full URI.")]
        public string RewriteDashMpd(string content, Guid itemId, string baseUrl = "/api/abr", string? apiKey = null)
        {
            if (string.IsNullOrEmpty(content))
            {
                return content;
            }

            var prefix = $"{baseUrl}/{itemId}";

            // Rewrite initialization="..." attributes
            var result = DashInitializationRegex.Replace(content, match =>
            {
                var path = match.Groups["path"].Value;
                var newPath = AppendApiKey($"{prefix}/{path}", apiKey);
                return $"initialization=\"{newPath}\"";
            });

            // Rewrite media="..." attributes (preserve $Number%05d$ template intact)
            result = DashMediaRegex.Replace(result, match =>
            {
                var path = match.Groups["path"].Value;
                var newPath = AppendApiKey($"{prefix}/{path}", apiKey);
                return $"media=\"{newPath}\"";
            });

            return result;
        }

        private static string AppendApiKey(string url, string? apiKey)
        {
            if (string.IsNullOrEmpty(apiKey))
            {
                return url;
            }

            return url + "?api_key=" + Uri.EscapeDataString(apiKey);
        }
    }
}
