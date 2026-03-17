// <copyright file="AbrEntrypoint.cs" company="Jellyfin Contributors">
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
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.Loader;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Extensions.Hosting;
    using Microsoft.Extensions.Logging;
    using Newtonsoft.Json.Linq;

    /// <summary>
    /// Hosted service that registers the ABR Shaka Player script injection via the File Transformation plugin.
    /// </summary>
    public sealed class AbrEntrypoint : IHostedService
    {
        private readonly ILogger<AbrEntrypoint> logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="AbrEntrypoint"/> class.
        /// </summary>
        /// <param name="logger">Instance of the <see cref="ILogger{AbrEntrypoint}"/> interface.</param>
        public AbrEntrypoint(ILogger<AbrEntrypoint> logger)
        {
            this.logger = logger;
        }

        /// <inheritdoc />
        public Task StartAsync(CancellationToken cancellationToken)
        {
            var config = AbrPlugin.Instance?.Configuration;
            if (config == null || !config.InjectClientScript)
            {
#pragma warning disable CA1848
                this.logger.LogInformation("ABR: Client script injection disabled.");
#pragma warning restore CA1848
                return Task.CompletedTask;
            }

            if (!this.TryRegisterWithFileTransformation())
            {
#pragma warning disable CA1848
                this.logger.LogError(
                    "ABR: File Transformation plugin is required but was not found. " +
                    "Install it from https://www.iamparadox.dev/jellyfin/plugins/manifest.json and restart Jellyfin.");
#pragma warning restore CA1848
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        /// <summary>
        /// Attempts to register the ABR script injector with the FileTransformation assembly via reflection.
        /// Logs a distinct warning for each failure mode and returns <see langword="false"/> on any failure.
        /// </summary>
        /// <param name="ftAssembly">The FileTransformation assembly, or <see langword="null"/> if not loaded.</param>
        /// <param name="payload">The registration payload to pass to <c>RegisterTransformation</c>.</param>
        /// <param name="logger">Logger used to emit diagnostic messages.</param>
        /// <returns><see langword="true"/> if registration succeeded; otherwise <see langword="false"/>.</returns>
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "File Transformation registration must not crash the hosted service.")]
        internal static bool TryRegisterWithAssembly(Assembly? ftAssembly, JObject payload, ILogger logger)
        {
            if (ftAssembly == null)
            {
#pragma warning disable CA1848
                logger.LogWarning("ABR: FileTransformation assembly not loaded — plugin may not be installed.");
#pragma warning restore CA1848
                return false;
            }

            var pluginInterface = ftAssembly.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface");
            if (pluginInterface == null)
            {
#pragma warning disable CA1848
                logger.LogWarning(
                    "ABR: FileTransformation.PluginInterface type not found in assembly '{AssemblyName}'. The FileTransformation plugin API may have changed.",
                    ftAssembly.GetName().Name);
#pragma warning restore CA1848
                return false;
            }

            var registerMethod = pluginInterface.GetMethod("RegisterTransformation");
            if (registerMethod == null)
            {
#pragma warning disable CA1848
                logger.LogWarning(
                    "ABR: RegisterTransformation method not found on '{TypeName}'. The FileTransformation plugin API may have changed.",
                    pluginInterface.Name);
#pragma warning restore CA1848
                return false;
            }

            try
            {
                registerMethod.Invoke(null, new object[] { payload });
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                logger.LogWarning(ex, "ABR: RegisterTransformation invocation failed.");
#pragma warning restore CA1848
                return false;
            }

#pragma warning disable CA1848
            logger.LogInformation("ABR: Registered script injection via File Transformation plugin.");
#pragma warning restore CA1848
            return true;
        }

        private bool TryRegisterWithFileTransformation()
        {
            var ftAssembly = AssemblyLoadContext.All
                .SelectMany(x => x.Assemblies)
                .FirstOrDefault(a => a.FullName?.Contains(".FileTransformation", StringComparison.Ordinal) ?? false);

            var payload = new JObject
            {
                ["id"] = AbrPlugin.Instance?.Id.ToString() ?? Guid.NewGuid().ToString(),
                ["fileNamePattern"] = "index.html",
                ["callbackAssembly"] = typeof(AbrInjector).Assembly.FullName,
                ["callbackClass"] = typeof(AbrInjector).FullName,
                ["callbackMethod"] = nameof(AbrInjector.InjectScript),
            };

            return TryRegisterWithAssembly(ftAssembly, payload, this.logger);
        }
    }
}
