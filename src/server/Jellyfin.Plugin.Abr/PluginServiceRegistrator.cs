// <copyright file="PluginServiceRegistrator.cs" company="Jellyfin Contributors">
// All rights reserved.
// </copyright>
// <license>
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at http://mozilla.org/MPL/2.0/.
// </license>

namespace Jellyfin.Plugin.Abr
{
    using Jellyfin.Plugin.Abr.Discovery;
    using Jellyfin.Plugin.Abr.Manifest;
    using Jellyfin.Plugin.Abr.Services;
    using MediaBrowser.Controller;
    using MediaBrowser.Controller.Plugins;
    using Microsoft.Extensions.DependencyInjection;

    /// <summary>
    /// Registers plugin services with the Jellyfin DI container.
    /// </summary>
    public class PluginServiceRegistrator : IPluginServiceRegistrator
    {
        /// <inheritdoc />
        public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
        {
            serviceCollection.AddSingleton<AbrDiscoveryService>();
            serviceCollection.AddHostedService(sp => sp.GetRequiredService<AbrDiscoveryService>());

            serviceCollection.AddSingleton<ManifestRewriter>();

            serviceCollection.AddHostedService<AbrEntrypoint>();
        }
    }
}
