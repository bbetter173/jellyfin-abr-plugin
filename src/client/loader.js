(function () {
    'use strict';

    var ABR_API_BASE = '/api/abr';
    var shakaLoadPromise = null;

    function loadScript(src) {
        return new Promise(function (resolve, reject) {
            var script = document.createElement('script');
            script.src = src;
            script.async = true;
            script.onload = resolve;
            script.onerror = function () {
                reject(new Error('Failed to load script: ' + src));
            };
            document.head.appendChild(script);
        });
    }

    function loadShaka() {
        if (window.shaka && window.shaka.Player) {
            return Promise.resolve();
        }

        if (shakaLoadPromise) {
            return shakaLoadPromise;
        }

        shakaLoadPromise = loadScript(ABR_API_BASE + '/static/shaka-player.compiled.js');
        return shakaLoadPromise;
    }

    function ensurePlayerClass() {
        if (window.ShakaAbrPlayer) {
            return Promise.resolve(window.ShakaAbrPlayer);
        }

        return loadScript(ABR_API_BASE + '/static/shaka-abr-player.js').then(function () {
            if (!window.ShakaAbrPlayer) {
                throw new Error('ShakaAbrPlayer class did not load.');
            }

            return window.ShakaAbrPlayer;
        });
    }

    function hasPlaybackManager() {
        if (window.playbackManager) {
            return true;
        }

        if (window.Jellyfin && window.Jellyfin.playbackManager) {
            return true;
        }

        return false;
    }

    function register() {
        if (!window.Jellyfin || !window.Jellyfin.PluginManager || !hasPlaybackManager()) {
            setTimeout(register, 100);
            return;
        }

        ensurePlayerClass()
            .then(function (PlayerCtor) {
                window.Jellyfin.PluginManager.add(new PlayerCtor(ABR_API_BASE, loadShaka));
            })
            .catch(function (error) {
                setTimeout(register, 500);
                if (window.console && window.console.warn) {
                    window.console.warn('ABR player registration failed:', error);
                }
            });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', register);
        return;
    }

    register();
})();
