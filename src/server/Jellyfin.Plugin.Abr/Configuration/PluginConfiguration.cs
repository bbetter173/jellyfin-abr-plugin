// <copyright file="PluginConfiguration.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr.Configuration
{
    using MediaBrowser.Model.Plugins;

    /// <summary>
    /// Plugin configuration.
    /// </summary>
    public class PluginConfiguration : BasePluginConfiguration
    {
        /// <summary>
        /// Gets or sets a value indicating whether the plugin is enabled.
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Gets or sets the sidecar file suffix.
        /// </summary>
        public string SidecarSuffix { get; set; } = ".abr";

        /// <summary>
        /// Gets or sets a value indicating whether to inject client script.
        /// </summary>
        public bool InjectClientScript { get; set; } = true;

        /// <summary>
        /// Gets or sets the preferred streaming format.
        /// </summary>
        public string PreferredFormat { get; set; } = "hls";
    }
}
