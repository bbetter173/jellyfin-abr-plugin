// <copyright file="AbrInjector.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr.Services
{
    using System;

    /// <summary>
    /// Provides the file transformation callback for injecting the ABR script into Jellyfin web.
    /// </summary>
    public static class AbrInjector
    {
        private const string ScriptTag = "<script defer src=\"/api/abr/static/loader.js\"></script>";

        /// <summary>
        /// File transformation callback. Injects the ABR loader script into index.html.
        /// Called by the File Transformation plugin via reflection.
        /// </summary>
        /// <param name="payload">The file transformation payload containing file contents.</param>
        /// <returns>The modified file contents with the ABR script tag injected.</returns>
        public static string InjectScript(object? payload)
        {
            if (payload == null)
            {
                return string.Empty;
            }

            var contentsProperty = payload.GetType().GetProperty("Contents");
            var contents = contentsProperty?.GetValue(payload) as string;

            if (string.IsNullOrEmpty(contents))
            {
                return contents ?? string.Empty;
            }

            if (contents.Contains(ScriptTag, StringComparison.Ordinal))
            {
                return contents;
            }

            return contents.Replace("</body>", ScriptTag + "\n</body>", StringComparison.OrdinalIgnoreCase);
        }
    }
}
