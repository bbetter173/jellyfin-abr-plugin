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

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "File Transformation registration must not crash the hosted service.")]
        private bool TryRegisterWithFileTransformation()
        {
            try
            {
                var ftAssembly = AssemblyLoadContext.All
                    .SelectMany(x => x.Assemblies)
                    .FirstOrDefault(a => a.FullName?.Contains(".FileTransformation", StringComparison.Ordinal) ?? false);

                if (ftAssembly == null)
                {
                    return false;
                }

                var pluginInterface = ftAssembly.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface");
                if (pluginInterface == null)
                {
                    return false;
                }

                var payload = new JsonObject
                {
                    ["id"] = AbrPlugin.Instance?.Id.ToString() ?? Guid.NewGuid().ToString(),
                    ["fileNamePattern"] = "index.html",
                    ["callbackAssembly"] = typeof(AbrInjector).Assembly.FullName,
                    ["callbackClass"] = typeof(AbrInjector).FullName,
                    ["callbackMethod"] = nameof(AbrInjector.InjectScript),
                };

                pluginInterface.GetMethod("RegisterTransformation")?.Invoke(null, new object[] { payload });
#pragma warning disable CA1848
                this.logger.LogInformation("ABR: Registered script injection via File Transformation plugin.");
#pragma warning restore CA1848
                return true;
            }
            catch (Exception ex)
            {
#pragma warning disable CA1848
                this.logger.LogWarning(ex, "ABR: Failed to register with File Transformation plugin.");
#pragma warning restore CA1848
                return false;
            }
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
