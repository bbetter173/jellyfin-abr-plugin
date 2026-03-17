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
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.Loader;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;
    using MediaBrowser.Common.Configuration;
    using Microsoft.Extensions.Hosting;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Hosted service that injects the ABR Shaka Player script into Jellyfin web.
    /// </summary>
    public sealed class AbrEntrypoint : IHostedService, IDisposable
    {
        private const string ScriptTag = "<script defer src=\"/api/abr/static/loader.js\"></script>";

        private readonly IApplicationPaths appPaths;
        private readonly ILogger<AbrEntrypoint> logger;
        private bool indexModified;
        private string? indexBackupPath;

        /// <summary>
        /// Initializes a new instance of the <see cref="AbrEntrypoint"/> class.
        /// </summary>
        /// <param name="appPaths">Instance of the <see cref="IApplicationPaths"/> interface.</param>
        /// <param name="logger">Instance of the <see cref="ILogger{AbrEntrypoint}"/> interface.</param>
        public AbrEntrypoint(
            IApplicationPaths appPaths,
            ILogger<AbrEntrypoint> logger)
        {
            this.appPaths = appPaths;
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

            var fileTransformationAvailable = this.TryRegisterWithFileTransformation();
            if (!fileTransformationAvailable)
            {
#pragma warning disable CA1848
                this.logger.LogWarning("ABR: File Transformation plugin not found. Falling back to direct index.html modification.");
#pragma warning restore CA1848
                this.InjectIntoIndexHtml();
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task StopAsync(CancellationToken cancellationToken)
        {
            this.RestoreIndexHtml();
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public void Dispose()
        {
        }

        /// <summary>
        /// Attempts to register the ABR script injector with the FileTransformation assembly via reflection.
        /// Logs a distinct warning for each failure mode and returns <see langword="false"/> on any failure.
        /// </summary>
        /// <param name="ftAssembly">The FileTransformation assembly, or <see langword="null"/> if not loaded.</param>
        /// <param name="payload">The registration payload to pass to <c>RegisterTransformation</c>.</param>
        /// <param name="logger">Logger used to emit diagnostic messages.</param>
        /// <returns><see langword="true"/> if registration succeeded; otherwise <see langword="false"/>.</returns>
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "File Transformation registration must not crash the hosted service.")]
        internal static bool TryRegisterWithAssembly(Assembly? ftAssembly, JsonObject payload, ILogger logger)
        {
            if (ftAssembly == null)
            {
#pragma warning disable CA1848
                logger.LogWarning("ABR: FileTransformation assembly not loaded — plugin may not be installed.");
#pragma warning restore CA1848
                return false;
            }

            var version = ftAssembly.GetName().Version;
            if (version != null && version.Major != 1)
            {
#pragma warning disable CA1848
                logger.LogWarning(
                    "ABR: FileTransformation plugin version {Version} detected. This integration was built for v1.x — behavior may be unexpected.",
                    version);
#pragma warning restore CA1848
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

            var payload = new JsonObject
            {
                ["id"] = AbrPlugin.Instance?.Id.ToString() ?? Guid.NewGuid().ToString(),
                ["fileNamePattern"] = "index.html",
                ["callbackAssembly"] = typeof(AbrInjector).Assembly.FullName,
                ["callbackClass"] = typeof(AbrInjector).FullName,
                ["callbackMethod"] = nameof(AbrInjector.InjectScript),
            };

            return TryRegisterWithAssembly(ftAssembly, payload, this.logger);
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Index.html injection must not crash the hosted service.")]
        private void InjectIntoIndexHtml()
        {
            try
            {
                var webPath = this.appPaths.WebPath;
                if (string.IsNullOrEmpty(webPath))
                {
                    return;
                }

                var indexPath = Path.Combine(webPath, "index.html");
                if (!File.Exists(indexPath))
                {
#pragma warning disable CA1848
                    this.logger.LogWarning("ABR: index.html not found at {Path}", indexPath);
#pragma warning restore CA1848
                    return;
                }

                var content = File.ReadAllText(indexPath);
                if (content.Contains(ScriptTag, StringComparison.Ordinal))
                {
#pragma warning disable CA1848
                    this.logger.LogInformation("ABR: Script tag already present in index.html.");
#pragma warning restore CA1848
                    return;
                }

                this.indexBackupPath = indexPath + ".abr.bak";
                File.Copy(indexPath, this.indexBackupPath, overwrite: true);

                var modified = content.Replace("</body>", ScriptTag + "\n</body>", StringComparison.OrdinalIgnoreCase);
                File.WriteAllText(indexPath, modified);
                this.indexModified = true;
#pragma warning disable CA1848
                this.logger.LogInformation("ABR: Injected script tag into index.html.");
#pragma warning restore CA1848
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                this.logger.LogError(ex, "ABR: Failed to inject into index.html.");
#pragma warning restore CA1848
            }
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Index.html restoration must not crash the hosted service.")]
        private void RestoreIndexHtml()
        {
            if (!this.indexModified || string.IsNullOrEmpty(this.indexBackupPath))
            {
                return;
            }

            try
            {
                var webPath = this.appPaths.WebPath;
                if (string.IsNullOrEmpty(webPath))
                {
                    return;
                }

                var indexPath = Path.Combine(webPath, "index.html");
                if (File.Exists(this.indexBackupPath))
                {
                    File.Copy(this.indexBackupPath, indexPath, overwrite: true);
                    File.Delete(this.indexBackupPath);
                    this.indexModified = false;
#pragma warning disable CA1848
                    this.logger.LogInformation("ABR: Restored original index.html.");
#pragma warning restore CA1848
                }
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                this.logger.LogWarning(ex, "ABR: Failed to restore index.html.");
#pragma warning restore CA1848
            }
        }
    }
}
