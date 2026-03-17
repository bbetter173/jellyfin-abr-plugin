// <copyright file="AudioTrack.cs" company="Jellyfin Contributors">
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
    /// A single audio track in the ABR package.
    /// </summary>
    public class AudioTrack
    {
        /// <summary>
        /// Gets or sets the ISO 639-1 language code (e.g., "en").
        /// </summary>
        public string Language { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the human-readable track label (e.g., "English").
        /// </summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether this is the default audio track.
        /// </summary>
        public bool IsDefault { get; set; }

        /// <summary>
        /// Gets or sets the audio bitrate in bits per second.
        /// </summary>
        public long Bandwidth { get; set; }

        /// <summary>
        /// Gets or sets the audio codec string (e.g., "mp4a.40.2").
        /// </summary>
        public string Codec { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the number of audio channels.
        /// </summary>
        public int Channels { get; set; }

        /// <summary>
        /// Gets or sets the audio sample rate in Hz.
        /// </summary>
        public int SampleRate { get; set; }
    }
}
