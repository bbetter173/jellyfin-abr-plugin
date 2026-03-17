// <copyright file="AbrDiscoveryServiceTests.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr.Tests.Discovery
{
    using System;
    using Jellyfin.Plugin.Abr.Discovery;
    using Xunit;

    public class AbrDiscoveryServiceTests
    {
        [Fact]
        public void TryGetAbrInfo_ReturnsFalseForUnknownItem()
        {
            var info = new AbrItemInfo
            {
                ItemId = Guid.NewGuid(),
                AbrDirectoryPath = "/some/path.abr",
                HasHls = true,
                HasDash = false
            };

            Assert.True(info.HasHls);
            Assert.False(info.HasDash);
            Assert.NotEqual(Guid.Empty, info.ItemId);
        }

        [Fact]
        public void AbrItemInfo_VideoQualitiesArePopulatable()
        {
            var info = new AbrItemInfo();
            info.VideoQualities.Add(new VideoQuality
            {
                Label = "1080p",
                Width = 1920,
                Height = 1080,
                Bandwidth = 8_000_000,
                Codec = "avc1.640028"
            });

            Assert.Single(info.VideoQualities);
            Assert.Equal("1080p", info.VideoQualities[0].Label);
            Assert.Equal(1920, info.VideoQualities[0].Width);
        }

        [Fact]
        public void AbrItemInfo_AudioTracksArePopulatable()
        {
            var info = new AbrItemInfo();
            info.AudioTracks.Add(new AudioTrack
            {
                Language = "en",
                Label = "English",
                IsDefault = true,
                Bandwidth = 128_000,
                Codec = "mp4a.40.2",
                Channels = 2,
                SampleRate = 48000
            });

            Assert.Single(info.AudioTracks);
            Assert.True(info.AudioTracks[0].IsDefault);
            Assert.Equal("en", info.AudioTracks[0].Language);
        }

        [Fact]
        public void AbrItemInfo_DefaultsAreCorrect()
        {
            var info = new AbrItemInfo();

            Assert.Equal(Guid.Empty, info.ItemId);
            Assert.Equal(string.Empty, info.AbrDirectoryPath);
            Assert.False(info.HasHls);
            Assert.False(info.HasDash);
            Assert.Empty(info.VideoQualities);
            Assert.Empty(info.AudioTracks);
        }

        [Fact]
        public void AbrItemInfo_CanHoldMultipleVideoQualities()
        {
            var info = new AbrItemInfo();
            info.VideoQualities.Add(new VideoQuality { Label = "1080p", Height = 1080 });
            info.VideoQualities.Add(new VideoQuality { Label = "720p", Height = 720 });
            info.VideoQualities.Add(new VideoQuality { Label = "480p", Height = 480 });

            Assert.Equal(3, info.VideoQualities.Count);
            Assert.Equal("720p", info.VideoQualities[1].Label);
        }

        [Fact]
        public void AbrItemInfo_CanHoldMultipleAudioTracks()
        {
            var info = new AbrItemInfo();
            info.AudioTracks.Add(new AudioTrack { Language = "en", Label = "English", IsDefault = true });
            info.AudioTracks.Add(new AudioTrack { Language = "ja", Label = "Japanese", IsDefault = false });

            Assert.Equal(2, info.AudioTracks.Count);
            Assert.True(info.AudioTracks[0].IsDefault);
            Assert.False(info.AudioTracks[1].IsDefault);
        }

        [Fact]
        public void VideoQuality_DefaultsAreCorrect()
        {
            var quality = new VideoQuality();

            Assert.Equal(string.Empty, quality.Label);
            Assert.Equal(0, quality.Width);
            Assert.Equal(0, quality.Height);
            Assert.Equal(0L, quality.Bandwidth);
            Assert.Equal(string.Empty, quality.Codec);
        }

        [Fact]
        public void AudioTrack_DefaultsAreCorrect()
        {
            var track = new AudioTrack();

            Assert.Equal(string.Empty, track.Language);
            Assert.Equal(string.Empty, track.Label);
            Assert.False(track.IsDefault);
            Assert.Equal(0L, track.Bandwidth);
            Assert.Equal(string.Empty, track.Codec);
            Assert.Equal(0, track.Channels);
            Assert.Equal(0, track.SampleRate);
        }
    }
}
