// <copyright file="AbrItemInfo.cs" company="Jellyfin Contributors">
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

    /// <summary>
    /// ABR metadata for a single media item.
    /// </summary>
    public class AbrItemInfo
    {
        /// <summary>
        /// Gets or sets the Jellyfin item ID.
        /// </summary>
        public Guid ItemId { get; set; }

        /// <summary>
        /// Gets or sets the filesystem path to the .abr/ directory.
        /// </summary>
        public string AbrDirectoryPath { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether master.m3u8 exists.
        /// </summary>
        public bool HasHls { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether manifest.mpd exists.
        /// </summary>
        public bool HasDash { get; set; }

        /// <summary>
        /// Gets the available video qualities.
        /// </summary>
        public IList<VideoQuality> VideoQualities { get; } = new List<VideoQuality>();

        /// <summary>
        /// Gets the available audio tracks.
        /// </summary>
        public IList<AudioTrack> AudioTracks { get; } = new List<AudioTrack>();

        /// <summary>
        /// Gets or sets the segment duration in seconds.
        /// </summary>
        public double SegmentDuration { get; set; }

        /// <summary>
        /// Gets or sets the total segment count.
        /// </summary>
        public int SegmentCount { get; set; }
    }
}
