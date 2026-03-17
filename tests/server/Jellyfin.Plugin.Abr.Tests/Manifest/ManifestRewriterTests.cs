// <copyright file="ManifestRewriterTests.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr.Tests.Manifest
{
    using System;
    using Jellyfin.Plugin.Abr.Manifest;
    using Xunit;

    public class ManifestRewriterTests
    {
        private readonly ManifestRewriter _rewriter = new();
        private static readonly Guid TestItemId = Guid.Parse("a1b2c3d4-1234-5678-abcd-ef0123456789");

        [Fact]
        public void RewriteHlsMaster_RewritesVideoStreamUri()
        {
            const string input = """
                #EXTM3U
                #EXT-X-VERSION:7
                #EXT-X-STREAM-INF:BANDWIDTH=8000000,RESOLUTION=1920x1080,CODECS="avc1.640028,mp4a.40.2",AUDIO="audio"
                video/1080p/playlist.m3u8
                """;

            var result = _rewriter.RewriteHlsMaster(input, TestItemId);

            Assert.Contains($"/api/abr/{TestItemId}/video/1080p/playlist.m3u8", result);
            Assert.DoesNotContain("\"video/1080p/playlist.m3u8\"", result);
        }

        [Fact]
        public void RewriteHlsMaster_RewritesAudioMediaUri()
        {
            const string input = "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"audio\",NAME=\"English\",URI=\"audio/en/playlist.m3u8\"";
            var result = _rewriter.RewriteHlsMaster(input, TestItemId);
            Assert.Contains($"/api/abr/{TestItemId}/audio/en/playlist.m3u8", result);
        }

        [Fact]
        public void RewriteHlsMaster_AppendsApiKeyWhenProvided()
        {
            const string input = "video/1080p/playlist.m3u8";
            var result = _rewriter.RewriteHlsMaster(input, TestItemId, apiKey: "mytoken");
            Assert.Contains("api_key=mytoken", result);
        }

        [Fact]
        public void RewriteHlsMaster_PreservesNonUriLines()
        {
            const string input = "#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-INDEPENDENT-SEGMENTS";
            var result = _rewriter.RewriteHlsMaster(input, TestItemId);
            Assert.Contains("#EXTM3U", result);
            Assert.Contains("#EXT-X-VERSION:7", result);
        }

        [Fact]
        public void RewriteHlsPlaylist_RewritesInitSegment()
        {
            const string input = "#EXT-X-MAP:URI=\"init.mp4\"";
            var result = _rewriter.RewriteHlsPlaylist(input, TestItemId, "video", "1080p");
            Assert.Contains($"/api/abr/{TestItemId}/video/1080p/init.mp4", result);
        }

        [Fact]
        public void RewriteHlsPlaylist_RewritesSegmentUri()
        {
            const string input = "#EXTINF:6.006,\nseg-00000.m4s";
            var result = _rewriter.RewriteHlsPlaylist(input, TestItemId, "video", "1080p");
            Assert.Contains($"/api/abr/{TestItemId}/video/1080p/seg-00000.m4s", result);
        }

        [Fact]
        public void RewriteDashMpd_RewritesInitializationAttribute()
        {
            const string input = "<SegmentTemplate initialization=\"video/1080p/init.mp4\" media=\"video/1080p/seg-$Number%05d$.m4s\" />";
            var result = _rewriter.RewriteDashMpd(input, TestItemId);
            Assert.Contains($"/api/abr/{TestItemId}/video/1080p/init.mp4", result);
        }

        [Fact]
        public void RewriteDashMpd_PreservesNumberTemplate()
        {
            const string input = "media=\"video/1080p/seg-$Number%05d$.m4s\"";
            var result = _rewriter.RewriteDashMpd(input, TestItemId);
            Assert.Contains("$Number%05d$", result);
        }

        [Fact]
        public void RewriteHlsMaster_ReturnsEmptyForEmpty()
        {
            var result = _rewriter.RewriteHlsMaster(string.Empty, TestItemId);
            Assert.Equal(string.Empty, result);
        }

        [Fact]
        public void RewriteHlsPlaylist_ReturnsEmptyForEmpty()
        {
            var result = _rewriter.RewriteHlsPlaylist(string.Empty, TestItemId, "video", "1080p");
            Assert.Equal(string.Empty, result);
        }

        [Fact]
        public void RewriteDashMpd_ReturnsEmptyForEmpty()
        {
            var result = _rewriter.RewriteDashMpd(string.Empty, TestItemId);
            Assert.Equal(string.Empty, result);
        }

        [Fact]
        public void RewriteHlsMaster_DoesNotDuplicatePrefixOnMultipleStreams()
        {
            const string input = "video/1080p/playlist.m3u8\nvideo/720p/playlist.m3u8";
            var result = _rewriter.RewriteHlsMaster(input, TestItemId);

            Assert.Contains($"/api/abr/{TestItemId}/video/1080p/playlist.m3u8", result);
            Assert.Contains($"/api/abr/{TestItemId}/video/720p/playlist.m3u8", result);
        }

        [Fact]
        public void RewriteHlsPlaylist_AppendsApiKeyToSegmentUri()
        {
            const string input = "seg-00001.m4s";
            var result = _rewriter.RewriteHlsPlaylist(input, TestItemId, "audio", "en", apiKey: "secretkey");
            Assert.Contains($"/api/abr/{TestItemId}/audio/en/seg-00001.m4s?api_key=secretkey", result);
        }

        [Fact]
        public void RewriteDashMpd_RewritesMediaAttribute()
        {
            const string input = "media=\"audio/en/seg-$Number%05d$.m4s\"";
            var result = _rewriter.RewriteDashMpd(input, TestItemId);
            Assert.Contains($"/api/abr/{TestItemId}/audio/en/seg-$Number%05d$.m4s", result);
        }
    }
}
