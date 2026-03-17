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
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using Jellyfin.Data.Enums;
    using Jellyfin.Plugin.Abr.Configuration;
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

        private static readonly Action<ILogger, Exception?> LogScanStarted =
            LoggerMessage.Define(
                LogLevel.Information,
                new EventId(1000, nameof(LogScanStarted)),
                "ABR Discovery: Starting library scan...");

        private static readonly Action<ILogger, int, Exception?> LogScanComplete =
            LoggerMessage.Define<int>(
                LogLevel.Information,
                new EventId(1001, nameof(LogScanComplete)),
                "ABR Discovery: Scan complete. Found {Count} ABR items.");

        private static readonly Action<ILogger, Guid, string, Exception?> LogIndexedItem =
            LoggerMessage.Define<Guid, string>(
                LogLevel.Information,
                new EventId(1002, nameof(LogIndexedItem)),
                "ABR Discovery: Indexed item {ItemId} at {AbrDir}");

        private static readonly Action<ILogger, Exception?> LogLibraryScanFailed =
            LoggerMessage.Define(
                LogLevel.Warning,
                new EventId(1003, nameof(LogLibraryScanFailed)),
                "ABR Discovery: Library scan failed.");

        private static readonly Action<ILogger, Guid, string, Exception?> LogProcessItemFailed =
            LoggerMessage.Define<Guid, string>(
                LogLevel.Warning,
                new EventId(1004, nameof(LogProcessItemFailed)),
                "ABR Discovery: Failed to process item {ItemId} at {Path}");

        private static readonly Action<ILogger, string, Exception?> LogParseDirectoryFailed =
            LoggerMessage.Define<string>(
                LogLevel.Warning,
                new EventId(1005, nameof(LogParseDirectoryFailed)),
                "ABR Discovery: Failed to parse ABR directory {AbrDirectory}");

        private static readonly Action<ILogger, string, Exception?> LogParseHlsFailed =
            LoggerMessage.Define<string>(
                LogLevel.Warning,
                new EventId(1006, nameof(LogParseHlsFailed)),
                "ABR Discovery: Failed to parse HLS master playlist at {Path}");

        private static readonly Action<ILogger, string, Exception?> LogParseStructureFailed =
            LoggerMessage.Define<string>(
                LogLevel.Warning,
                new EventId(1007, nameof(LogParseStructureFailed)),
                "ABR Discovery: Failed to parse directory structure at {Path}");

        private static readonly MediaType[] VideoMediaTypes = new[] { MediaType.Video };

        private static readonly char[] LanguageSeparators = new[] { '-', '_', ' ' };

        private readonly ILibraryManager libraryManager;
        private readonly ILogger<AbrDiscoveryService> logger;
        private readonly PluginConfiguration config;
        private readonly ConcurrentDictionary<Guid, AbrItemInfo> index = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="AbrDiscoveryService"/> class.
        /// </summary>
        /// <param name="libraryManager">Jellyfin library manager.</param>
        /// <param name="logger">Logger instance.</param>
        public AbrDiscoveryService(
            ILibraryManager libraryManager,
            ILogger<AbrDiscoveryService> logger)
        {
            this.libraryManager = libraryManager;
            this.logger = logger;
            this.config = AbrPlugin.Instance?.Configuration ?? new PluginConfiguration();
        }

        /// <inheritdoc/>
        public Task StartAsync(CancellationToken cancellationToken)
        {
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
        /// Returns all indexed ABR items.
        /// </summary>
        /// <returns>Indexed ABR item metadata values.</returns>
        [SuppressMessage("Design", "CA1024:Use properties where appropriate", Justification = "Method shape required by plugin API contract.")]
        public IEnumerable<AbrItemInfo> GetAllAbrItems()
            => this.index.Values;

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Discovery must continue when individual operations fail.")]
        private async Task ScanAllLibrariesAsync(CancellationToken cancellationToken)
        {
            try
            {
                LogScanStarted(this.logger, null);

                var items = this.libraryManager.GetItemList(new InternalItemsQuery
                {
                    MediaTypes = VideoMediaTypes,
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

                LogScanComplete(this.logger, this.index.Count, null);
            }
            catch (Exception ex)
            {
                LogLibraryScanFailed(this.logger, ex);
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Discovery must continue when item processing fails.")]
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
                    LogIndexedItem(this.logger, item.Id, abrDir, null);
                }
                else
                {
                    this.index.TryRemove(item.Id, out _);
                }
            }
            catch (Exception ex)
            {
                LogProcessItemFailed(this.logger, item.Id, item.Path ?? string.Empty, ex);
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Discovery must continue when parsing fails.")]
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

                return info;
            }
            catch (Exception ex)
            {
                LogParseDirectoryFailed(this.logger, abrDir, ex);
                return null;
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Malformed manifests must not break discovery.")]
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
                        var attributes = this.ParseAttributes(line);
                        var uri = i + 1 < lines.Length ? lines[i + 1].Trim() : string.Empty;

                        var quality = new VideoQuality
                        {
                            Bandwidth = this.ParseLongAttribute(attributes, "BANDWIDTH"),
                            Codec = this.GetAttribute(attributes, "CODECS"),
                            Label = Path.GetFileNameWithoutExtension(uri),
                        };

                        var resolution = this.GetAttribute(attributes, "RESOLUTION");
                        if (!string.IsNullOrEmpty(resolution))
                        {
                            var match = ResolutionRegex.Match(resolution);
                            if (match.Success)
                            {
                                quality.Width = this.ParseInt(match.Groups["width"].Value);
                                quality.Height = this.ParseInt(match.Groups["height"].Value);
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
                        var attributes = this.ParseAttributes(line);
                        var language = this.GetAttribute(attributes, "LANGUAGE");
                        var label = this.GetAttribute(attributes, "NAME");
                        var defaultValue = this.GetAttribute(attributes, "DEFAULT");

                        info.AudioTracks.Add(new AudioTrack
                        {
                            Language = language,
                            Label = string.IsNullOrEmpty(label) ? language : label,
                            IsDefault = string.Equals(defaultValue, "YES", StringComparison.OrdinalIgnoreCase),
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                LogParseHlsFailed(this.logger, masterPath, ex);
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Directory probing failures should not break discovery.")]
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
                        var height = this.ParseHeightFromLabel(label);
                        info.VideoQualities.Add(new VideoQuality
                        {
                            Label = string.IsNullOrEmpty(label) ? "unknown" : label,
                            Height = height,
                        });
                    }
                }

                var audioRoot = Path.Combine(abrDir, "audio");
                if (Directory.Exists(audioRoot))
                {
                    foreach (var audioDir in Directory.GetDirectories(audioRoot))
                    {
                        var label = Path.GetFileName(audioDir);
                        var language = this.ParseLanguageFromLabel(label);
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
                LogParseStructureFailed(this.logger, abrDir, ex);
            }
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

        [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Kept as instance methods to satisfy member ordering rules.")]
        private Dictionary<string, string> ParseAttributes(string line)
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

        [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Kept as instance methods to satisfy member ordering rules.")]
        private string GetAttribute(IReadOnlyDictionary<string, string> attributes, string key)
            => attributes.TryGetValue(key, out var value) ? value : string.Empty;

        private long ParseLongAttribute(IReadOnlyDictionary<string, string> attributes, string key)
            => long.TryParse(this.GetAttribute(attributes, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : 0;

        [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Kept as instance methods to satisfy member ordering rules.")]
        private int ParseInt(string value)
            => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;

        private int ParseHeightFromLabel(string label)
        {
            var match = DigitsRegex.Match(label);
            return match.Success ? this.ParseInt(match.Groups["value"].Value) : 0;
        }

        [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Kept as instance methods to satisfy member ordering rules.")]
        private string ParseLanguageFromLabel(string label)
        {
            if (string.IsNullOrWhiteSpace(label))
            {
                return string.Empty;
            }

            var parts = label.Split(LanguageSeparators, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 ? parts[0] : label;
        }
    }
}
