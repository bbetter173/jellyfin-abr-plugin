// <copyright file="AbrDiscoveryService.cs" company="Jellyfin Contributors">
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
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using Jellyfin.Data.Enums;
    using Jellyfin.Plugin.Abr.Configuration;
    using MediaBrowser.Controller;
    using MediaBrowser.Controller.Entities;
    using MediaBrowser.Controller.Library;
    using MediaBrowser.Model.Querying;
    using Microsoft.Extensions.Hosting;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Discovers ABR sidecar directories and keeps an in-memory index per item.
    /// </summary>
    public class AbrDiscoveryService : IHostedService
    {
        private static readonly Regex AttributeRegex = new Regex(
            "(?<key>[A-Z0-9-]+)=(?:\"(?<quoted>[^\"]*)\"|(?<value>[^,]*))(?:,|$)",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(2));

        private static readonly Regex ResolutionRegex = new Regex(
            "^(?<width>\\d+)x(?<height>\\d+)$",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(2));

        private static readonly Regex DigitsRegex = new Regex(
            "(?<value>\\d{3,4})",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(2));

        private readonly ILibraryManager libraryManager;
        private readonly IServerApplicationHost appHost;
        private readonly ILogger<AbrDiscoveryService> logger;
        private readonly PluginConfiguration config;
        private readonly ConcurrentDictionary<Guid, AbrItemInfo> index = new();
        private readonly ConcurrentDictionary<string, (string Content, DateTime LastModified)> manifestCache = new();
        private readonly HashSet<string> managedStrmFiles = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Initializes a new instance of the <see cref="AbrDiscoveryService"/> class.
        /// </summary>
        /// <param name="libraryManager">Jellyfin library manager.</param>
        /// <param name="appHost">Server application host for URL construction.</param>
        /// <param name="logger">Logger instance.</param>
        public AbrDiscoveryService(
            ILibraryManager libraryManager,
            IServerApplicationHost appHost,
            ILogger<AbrDiscoveryService> logger)
        {
            this.libraryManager = libraryManager;
            this.appHost = appHost;
            this.logger = logger;
            this.config = AbrPlugin.Instance?.Configuration ?? new PluginConfiguration();
        }

        /// <summary>
        /// Gets all indexed ABR items.
        /// </summary>
        public IEnumerable<AbrItemInfo> AllAbrItems => this.index.Values;

        /// <inheritdoc/>
        public Task StartAsync(CancellationToken cancellationToken)
        {
            var config = AbrPlugin.Instance?.Configuration ?? new PluginConfiguration();
            if (!config.Enabled)
            {
#pragma warning disable CA1848
                this.logger.LogInformation("ABR Discovery: Plugin disabled, skipping library scan.");
#pragma warning restore CA1848
                return Task.CompletedTask;
            }

            this.libraryManager.ItemAdded += this.OnItemChanged;
            this.libraryManager.ItemUpdated += this.OnItemChanged;
            this.libraryManager.ItemRemoved += this.OnItemRemoved;

            _ = Task.Run(() => this.ScanAllLibrariesAsync(cancellationToken), cancellationToken);
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task StopAsync(CancellationToken cancellationToken)
        {
            this.libraryManager.ItemAdded -= this.OnItemChanged;
            this.libraryManager.ItemUpdated -= this.OnItemChanged;
            this.libraryManager.ItemRemoved -= this.OnItemRemoved;
            this.CleanupStrmFiles();
            return Task.CompletedTask;
        }

        /// <summary>
        /// Tries to get ABR info for a given Jellyfin item ID.
        /// </summary>
        /// <param name="itemId">Jellyfin item ID.</param>
        /// <param name="info">ABR item metadata when found.</param>
        /// <returns><see langword="true"/> when the item is indexed.</returns>
        public bool TryGetAbrInfo(Guid itemId, [MaybeNullWhen(false)] out AbrItemInfo? info)
            => this.index.TryGetValue(itemId, out info);

        /// <summary>
        /// Gets cached manifest content from disk, re-reading only when the file has been modified.
        /// </summary>
        /// <param name="filePath">Absolute path to the manifest file.</param>
        /// <returns>Manifest text content, or <see langword="null"/> if the file does not exist or cannot be read.</returns>
        [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "filePath is constructed from AbrItemInfo.AbrDirectoryPath (trusted, discovered at startup) and validated by IsPathSafe before being passed here.")]
        public async Task<string?> GetManifestContentAsync(string filePath)
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            var lastModified = File.GetLastWriteTimeUtc(filePath);
            if (this.manifestCache.TryGetValue(filePath, out var cached) && cached.LastModified == lastModified)
            {
                return cached.Content;
            }

            var content = await File.ReadAllTextAsync(filePath).ConfigureAwait(false);
            this.manifestCache[filePath] = (content, lastModified);
            return content;
        }

        private static Dictionary<string, string> ParseAttributes(string line)
        {
            var separator = line.IndexOf(':', StringComparison.Ordinal);
            var attributes = separator >= 0 ? line[(separator + 1)..] : line;
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (Match match in AttributeRegex.Matches(attributes))
            {
                var key = match.Groups["key"].Value;
                var value = match.Groups["quoted"].Success
                    ? match.Groups["quoted"].Value
                    : match.Groups["value"].Value;

                result[key] = value;
            }

            return result;
        }

        private static string GetAttribute(IReadOnlyDictionary<string, string> attributes, string key)
            => attributes.TryGetValue(key, out var value) ? value : string.Empty;

        private static long ParseLongAttribute(IReadOnlyDictionary<string, string> attributes, string key)
            => long.TryParse(GetAttribute(attributes, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : 0;

        private static int ParseInt(string value)
            => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;

        private static int ParseHeightFromLabel(string label)
        {
            var match = DigitsRegex.Match(label);
            return match.Success ? ParseInt(match.Groups["value"].Value) : 0;
        }

        private static string ParseLanguageFromLabel(string label)
        {
            if (string.IsNullOrWhiteSpace(label))
            {
                return string.Empty;
            }

            var separators = new[] { '-', '_', ' ' };
            var token = label.Split(separators, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return token ?? label;
        }

        private static void WriteIgnoreFile(string abrDir)
        {
            var ignorePath = Path.Combine(abrDir, ".ignore");
            if (!File.Exists(ignorePath))
            {
                File.Create(ignorePath).Dispose();
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Library scan must not crash the hosted service.")]
        private async Task ScanAllLibrariesAsync(CancellationToken cancellationToken)
        {
            try
            {
#pragma warning disable CA1848
                this.logger.LogInformation("ABR Discovery: Starting library scan...");
#pragma warning restore CA1848

                var items = this.libraryManager.GetItemList(new InternalItemsQuery
                {
                    MediaTypes = new[] { MediaType.Video },
                    IsVirtualItem = false,
                    Recursive = true,
                });

                foreach (var item in items)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    await this.ProcessItemAsync(item).ConfigureAwait(false);
                }

#pragma warning disable CA1848
                this.logger.LogInformation("ABR Discovery: Scan complete. Found {Count} ABR items.", this.index.Count);
#pragma warning restore CA1848
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                this.logger.LogError(ex, "ABR Discovery: Unhandled exception during library scan.");
#pragma warning restore CA1848
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Item processing must not crash the scan loop.")]
        private async Task ProcessItemAsync(BaseItem item)
        {
            try
            {
                if (string.IsNullOrEmpty(item.Path))
                {
                    this.index.TryRemove(item.Id, out _);
                    return;
                }

                var fileNameWithoutExt = Path.GetFileNameWithoutExtension(item.Path);
                var directory = Path.GetDirectoryName(item.Path);
                if (directory is null)
                {
                    this.index.TryRemove(item.Id, out _);
                    return;
                }

                var suffix = this.config.SidecarSuffix;
                var abrDir = Path.Combine(directory, fileNameWithoutExt + suffix);

                if (!Directory.Exists(abrDir))
                {
                    this.index.TryRemove(item.Id, out _);
                    return;
                }

                var abrInfo = await this.ParseAbrDirectoryAsync(abrDir, item.Id).ConfigureAwait(false);
                if (abrInfo is not null)
                {
                    this.index.AddOrUpdate(item.Id, abrInfo, (_, _) => abrInfo);
#pragma warning disable CA1848
                    this.logger.LogInformation("ABR Discovery: Indexed item {ItemId} at {AbrDir}", item.Id, abrDir);
#pragma warning restore CA1848

                    this.WriteStrmFile(item, directory);
                    WriteIgnoreFile(abrDir);
                }
                else
                {
                    this.index.TryRemove(item.Id, out _);
                }
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                this.logger.LogWarning(ex, "ABR Discovery: Failed to process item {ItemId} at {Path}", item.Id, item.Path);
#pragma warning restore CA1848
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "ABR directory parsing must not crash the scan.")]
        private async Task<AbrItemInfo?> ParseAbrDirectoryAsync(string abrDir, Guid itemId)
        {
            try
            {
                var hlsPath = Path.Combine(abrDir, "master.m3u8");
                var dashPath = Path.Combine(abrDir, "manifest.mpd");
                var info = new AbrItemInfo
                {
                    ItemId = itemId,
                    AbrDirectoryPath = abrDir,
                    HasHls = File.Exists(hlsPath),
                    HasDash = File.Exists(dashPath),
                };

                if (!info.HasHls && !info.HasDash)
                {
                    return null;
                }

                if (info.HasHls)
                {
                    await this.ParseHlsMasterAsync(hlsPath, info).ConfigureAwait(false);
                }
                else
                {
                    this.ParseDirectoryStructure(abrDir, info);
                }

                // Parse segment duration and count from the first video quality
                if (info.VideoQualities.Count > 0)
                {
                    var firstQuality = info.VideoQualities[0].Label;
                    var segDir = Path.Combine(abrDir, "video", firstQuality);
                    if (Directory.Exists(segDir))
                    {
                        // Count segments
                        var segmentFiles = Directory.GetFiles(segDir, "seg-*.m4s");
                        info.SegmentCount = segmentFiles.Length;

                        // Parse target duration from playlist
                        var varPlaylist = Path.Combine(segDir, "playlist.m3u8");
                        if (File.Exists(varPlaylist))
                        {
                            var content = await File.ReadAllTextAsync(varPlaylist).ConfigureAwait(false);
                            var match = Regex.Match(content, @"#EXT-X-TARGETDURATION:(\d+)");
                            if (match.Success && double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var dur))
                            {
                                info.SegmentDuration = dur;
                            }
                        }
                    }
                }

                return info;
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                this.logger.LogWarning(ex, "ABR Discovery: Failed to parse ABR directory {AbrDirectory}", abrDir);
#pragma warning restore CA1848
                return null;
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "HLS master parse must not crash the scan.")]
        private async Task ParseHlsMasterAsync(string masterPath, AbrItemInfo info)
        {
            try
            {
                var lines = await File.ReadAllLinesAsync(masterPath).ConfigureAwait(false);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i].Trim();

                    if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.OrdinalIgnoreCase))
                    {
                        var attributes = ParseAttributes(line);
                        var uri = i + 1 < lines.Length ? lines[i + 1].Trim() : string.Empty;

                        var quality = new VideoQuality
                        {
                            Bandwidth = ParseLongAttribute(attributes, "BANDWIDTH"),
                            Codec = GetAttribute(attributes, "CODECS"),
                            Label = Path.GetFileNameWithoutExtension(uri),
                        };

                        var resolution = GetAttribute(attributes, "RESOLUTION");
                        if (!string.IsNullOrEmpty(resolution))
                        {
                            var match = ResolutionRegex.Match(resolution);
                            if (match.Success)
                            {
                                quality.Width = ParseInt(match.Groups["width"].Value);
                                quality.Height = ParseInt(match.Groups["height"].Value);
                                if (quality.Height > 0)
                                {
                                    quality.Label = quality.Height.ToString(CultureInfo.InvariantCulture) + "p";
                                }
                            }
                        }

                        info.VideoQualities.Add(quality);
                    }
                    else if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.OrdinalIgnoreCase)
                             && line.Contains("TYPE=AUDIO", StringComparison.OrdinalIgnoreCase))
                    {
                        var attributes = ParseAttributes(line);
                        var language = GetAttribute(attributes, "LANGUAGE");
                        var name = GetAttribute(attributes, "NAME");
                        var isDefault = string.Equals(GetAttribute(attributes, "DEFAULT"), "YES", StringComparison.OrdinalIgnoreCase);

                        info.AudioTracks.Add(new AudioTrack
                        {
                            Language = language,
                            Label = string.IsNullOrEmpty(name) ? language : name,
                            IsDefault = isDefault,
                        });
                    }
                }
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                this.logger.LogWarning(ex, "ABR Discovery: Failed to parse HLS master playlist at {Path}", masterPath);
#pragma warning restore CA1848
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Directory structure parse must not crash the scan.")]
        private void ParseDirectoryStructure(string abrDir, AbrItemInfo info)
        {
            try
            {
                var videoRoot = Path.Combine(abrDir, "video");
                if (Directory.Exists(videoRoot))
                {
                    foreach (var qualityDir in Directory.GetDirectories(videoRoot))
                    {
                        var label = Path.GetFileName(qualityDir);
                        var height = ParseHeightFromLabel(label);
                        info.VideoQualities.Add(new VideoQuality
                        {
                            Label = string.IsNullOrEmpty(label) ? "unknown" : label,
                            Height = height,
                            Width = 0,
                            Bandwidth = 0,
                            Codec = string.Empty,
                        });
                    }
                }

                var audioRoot = Path.Combine(abrDir, "audio");
                if (Directory.Exists(audioRoot))
                {
                    foreach (var audioDir in Directory.GetDirectories(audioRoot))
                    {
                        var label = Path.GetFileName(audioDir);
                        var language = ParseLanguageFromLabel(label);
                        info.AudioTracks.Add(new AudioTrack
                        {
                            Language = language,
                            Label = string.IsNullOrEmpty(label) ? language : label,
                            IsDefault = false,
                        });
                    }
                }
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                this.logger.LogWarning(ex, "ABR Discovery: Failed to parse directory structure at {Path}", abrDir);
#pragma warning restore CA1848
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "STRM file creation must not crash the scan.")]
        private void WriteStrmFile(BaseItem item, string directory)
        {
            try
            {
                var fileNameWithoutExt = Path.GetFileNameWithoutExtension(item.Path);
                var strmPath = Path.Combine(directory, fileNameWithoutExt + " [ABR].strm");

                if (File.Exists(strmPath))
                {
                    this.managedStrmFiles.Add(strmPath);
                    return;
                }

                var port = this.appHost.HttpPort;
                var itemIdStr = item.Id.ToString("N", CultureInfo.InvariantCulture);
                var url = $"http://localhost:{port}/api/abr/{itemIdStr}/master.m3u8";

                File.WriteAllText(strmPath, url);
                this.managedStrmFiles.Add(strmPath);
#pragma warning disable CA1848
                this.logger.LogInformation("ABR Discovery: Created STRM file at {Path}", strmPath);
#pragma warning restore CA1848
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                this.logger.LogWarning(ex, "ABR Discovery: Failed to write STRM file for item {ItemId}", item.Id);
#pragma warning restore CA1848
            }
        }

        private void CleanupStrmFiles()
        {
            foreach (var strmPath in this.managedStrmFiles)
            {
                try
                {
                    if (File.Exists(strmPath))
                    {
                        File.Delete(strmPath);
#pragma warning disable CA1848
                        this.logger.LogInformation("ABR Discovery: Removed STRM file at {Path}", strmPath);
#pragma warning restore CA1848
                    }
                }
                catch (IOException)
                {
                }
            }

            this.managedStrmFiles.Clear();
        }

        private void OnItemChanged(object? sender, ItemChangeEventArgs e)
        {
            if (e.Item is not null)
            {
                _ = Task.Run(() => this.ProcessItemAsync(e.Item));
            }
        }

        private void OnItemRemoved(object? sender, ItemChangeEventArgs e)
        {
            if (e.Item is not null)
            {
                this.index.TryRemove(e.Item.Id, out _);
            }
        }
    }
}
