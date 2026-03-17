// <copyright file="ManifestRewriterExtensions.cs" company="Jellyfin Contributors">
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
    using Microsoft.AspNetCore.Http;

    /// <summary>
    /// Extension methods and helpers for manifest rewriting with authentication.
    /// </summary>
    public static class ManifestRewriterExtensions
    {
        /// <summary>
        /// Extracts the Jellyfin API key from an HTTP request (query param or Authorization header).
        /// </summary>
        /// <param name="request">The HTTP request.</param>
        /// <returns>The API key, or null if not found.</returns>
        public static string? GetApiKeyFromRequest(HttpRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            // Check query parameter first (e.g., ?api_key=TOKEN)
            if (request.Query.TryGetValue("api_key", out var apiKeyQuery))
            {
                var key = apiKeyQuery.ToString();
                if (!string.IsNullOrEmpty(key))
                {
                    return key;
                }
            }

            // Check Authorization header (e.g., "MediaBrowser Token=TOKEN")
            var authHeader = request.Headers.Authorization.ToString();
            if (!string.IsNullOrEmpty(authHeader))
            {
                // Jellyfin format: "MediaBrowser Client="...", Token="TOKEN", ..."
                var tokenIndex = authHeader.IndexOf("Token=", StringComparison.OrdinalIgnoreCase);
                if (tokenIndex >= 0)
                {
                    var tokenStart = tokenIndex + 6;

                    // Token may be quoted or unquoted
                    if (tokenStart < authHeader.Length && authHeader[tokenStart] == '"')
                    {
                        tokenStart++;
                        var tokenEnd = authHeader.IndexOf('"', tokenStart);
                        if (tokenEnd > tokenStart)
                        {
                            return authHeader.Substring(tokenStart, tokenEnd - tokenStart);
                        }
                    }
                    else
                    {
                        var tokenEnd = authHeader.IndexOf(',', tokenStart);
                        if (tokenEnd < 0)
                        {
                            tokenEnd = authHeader.Length;
                        }

                        return authHeader.Substring(tokenStart, tokenEnd - tokenStart).Trim();
                    }
                }
            }

            return null;
        }
    }
}
