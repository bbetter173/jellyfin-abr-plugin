// <copyright file="AbrEntrypointReflectionTests.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

// Stub namespace to simulate a FileTransformation assembly with a PluginInterface type
// but WITHOUT a RegisterTransformation method — used to test the method-not-found code path.
namespace Jellyfin.Plugin.FileTransformation
{
    public static class PluginInterface
    {
        // Intentionally empty — no RegisterTransformation method
    }
}

namespace Jellyfin.Plugin.Abr.Tests.Services
{
    using System;
    using System.Text.Json.Nodes;
    using Jellyfin.Plugin.Abr.Services;
    using Microsoft.Extensions.Logging;
    using Moq;
    using Xunit;

    public class AbrEntrypointReflectionTests
    {
        [Fact]
        public void TryRegisterWithAssembly_NullAssembly_ReturnsFalse()
        {
            var mockLogger = new Mock<ILogger>();
            var payload = new JsonObject();

            var result = AbrEntrypoint.TryRegisterWithAssembly(null, payload, mockLogger.Object);

            Assert.False(result);
            mockLogger.Verify(
                x => x.Log(
                    LogLevel.Warning,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("not loaded", StringComparison.OrdinalIgnoreCase)),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        [Fact]
        public void TryRegisterWithAssembly_TypeNotFound_ReturnsFalse()
        {
            var mockLogger = new Mock<ILogger>();
            var payload = new JsonObject();

            // System.Runtime assembly definitely doesn't contain PluginInterface
            var assembly = typeof(string).Assembly;

            var result = AbrEntrypoint.TryRegisterWithAssembly(assembly, payload, mockLogger.Object);

            Assert.False(result);
            mockLogger.Verify(
                x => x.Log(
                    LogLevel.Warning,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("type not found", StringComparison.OrdinalIgnoreCase)),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        [Fact]
        public void TryRegisterWithAssembly_MethodNotFound_ReturnsFalse()
        {
            var mockLogger = new Mock<ILogger>();
            var payload = new JsonObject();

            // The test assembly contains the stub Jellyfin.Plugin.FileTransformation.PluginInterface
            // (defined at top of this file) which has no RegisterTransformation method
            var assembly = typeof(Jellyfin.Plugin.FileTransformation.PluginInterface).Assembly;

            var result = AbrEntrypoint.TryRegisterWithAssembly(assembly, payload, mockLogger.Object);

            Assert.False(result);
            mockLogger.Verify(
                x => x.Log(
                    LogLevel.Warning,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("method not found", StringComparison.OrdinalIgnoreCase)),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }
    }
}
