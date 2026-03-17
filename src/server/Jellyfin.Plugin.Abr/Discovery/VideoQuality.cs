// <copyright file="VideoQuality.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr.Discovery
{
    /// <summary>
    /// A single video quality tier in the ABR ladder.
    /// </summary>
    public class VideoQuality
    {
        /// <summary>
        /// Gets or sets the quality label (e.g., "1080p").
        /// </summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the video width in pixels.
        /// </summary>
        public int Width { get; set; }

        /// <summary>
        /// Gets or sets the video height in pixels.
        /// </summary>
        public int Height { get; set; }

        /// <summary>
        /// Gets or sets the peak bitrate in bits per second.
        /// </summary>
        public long Bandwidth { get; set; }

        /// <summary>
        /// Gets or sets the codec string (e.g., "avc1.640028").
        /// </summary>
        public string Codec { get; set; } = string.Empty;
    }
}
