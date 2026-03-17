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
    using System.Threading;
    using System.Threading.Tasks;
    using MediaBrowser.Controller.Entities;
    using MediaBrowser.Controller.Library;
    using MediaBrowser.Model.Dto;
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

            if (!this.discoveryService.TryGetAbrInfo(item.Id, out _))
            {
                return Task.FromResult<IEnumerable<MediaSourceInfo>>(Array.Empty<MediaSourceInfo>());
            }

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
            };

            return Task.FromResult<IEnumerable<MediaSourceInfo>>(new[] { source });
        }

        /// <inheritdoc />
        public Task<ILiveStream> OpenMediaSource(string openToken, List<ILiveStream> currentLiveStreams, CancellationToken cancellationToken)
        {
            throw new NotSupportedException("ABR media sources are static and do not support live stream opening.");
        }
    }
}
