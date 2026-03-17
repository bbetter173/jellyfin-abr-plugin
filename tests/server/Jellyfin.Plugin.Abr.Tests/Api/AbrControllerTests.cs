// <copyright file="AbrControllerTests.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr.Tests.Api
{
    using System;
    using System.Reflection;
    using Jellyfin.Plugin.Abr.Api;
    using Xunit;

    public class AbrControllerTests
    {
        private static bool ValidatePathSegment(string segment)
        {
            var method = typeof(AbrController).GetMethod(
                "ValidatePathSegment",
                BindingFlags.NonPublic | BindingFlags.Static);
            return (bool)method!.Invoke(null, new object[] { segment })!;
        }

        private static bool ValidateSegmentNumber(string number)
        {
            var method = typeof(AbrController).GetMethod(
                "ValidateSegmentNumber",
                BindingFlags.NonPublic | BindingFlags.Static);
            return (bool)method!.Invoke(null, new object[] { number })!;
        }

        [Theory]
        [InlineData("1080p", true)]
        [InlineData("480p", true)]
        [InlineData("en", true)]
        [InlineData("ja", true)]
        [InlineData("../secret", false)]
        [InlineData("../../etc/passwd", false)]
        [InlineData("", false)]
        [InlineData("quality with spaces", false)]
        public void ValidatePathSegment_ReturnsCorrectResult(string segment, bool expected)
        {
            Assert.Equal(expected, ValidatePathSegment(segment));
        }

        [Theory]
        [InlineData("00000", true)]
        [InlineData("00001", true)]
        [InlineData("99999", true)]
        [InlineData("0000", false)]
        [InlineData("000000", false)]
        [InlineData("abcde", false)]
        [InlineData("", false)]
        public void ValidateSegmentNumber_ReturnsCorrectResult(string number, bool expected)
        {
            Assert.Equal(expected, ValidateSegmentNumber(number));
        }

        [Fact]
        public void ValidatePathSegment_AllowsDots()
        {
            Assert.True(ValidatePathSegment("track.en"));
        }

        [Fact]
        public void ValidatePathSegment_AllowsHyphens()
        {
            Assert.True(ValidatePathSegment("1080p-hdr"));
        }

        [Fact]
        public void ValidatePathSegment_AllowsUnderscores()
        {
            Assert.True(ValidatePathSegment("track_en"));
        }

        [Fact]
        public void ValidatePathSegment_RejectsSlashes()
        {
            Assert.False(ValidatePathSegment("video/1080p"));
        }

        [Fact]
        public void ValidateSegmentNumber_RejectsPartiallyNumeric()
        {
            Assert.False(ValidateSegmentNumber("0000a"));
        }

        [Fact]
        public void ValidateSegmentNumber_RejectsNegativeNumbers()
        {
            Assert.False(ValidateSegmentNumber("-0001"));
        }
    }
}
