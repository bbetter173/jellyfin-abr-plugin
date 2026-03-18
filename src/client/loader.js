(function () {
    'use strict';

    var ABR_API_BASE = '/api/abr';

    // Matches single-item fetches and PlaybackInfo, but not sub-resources
    // like /Items/{id}/ThemeMedia or list endpoints like /Items?...
    //   /Users/{hex}/Items/{hex32}
    //   /Items/{hex32}?userId=...
    //   /Items/{hex32}/PlaybackInfo
    var ITEM_RE = /\/Items\/[a-f0-9]{32}(?:\/PlaybackInfo)?(?:[?#]|$)/i;

    function isAbrSource(src) {
        return src.Path && src.Path.indexOf(ABR_API_BASE) !== -1 && src.Path.indexOf('.m3u8') !== -1;
    }

    function patchAbrSources(data) {
        if (!data || !data.MediaSources || data.MediaSources.length === 0) {
            return false;
        }

        var abrSources = [];
        for (var i = 0; i < data.MediaSources.length; i++) {
            if (isAbrSource(data.MediaSources[i])) {
                var src = data.MediaSources[i];
                src.SupportsDirectPlay = true;
                src.SupportsDirectStream = true;
                src.SupportsTranscoding = false;
                src.TranscodingUrl = null;
                abrSources.push(src);
            }
        }

        if (abrSources.length === 0) {
            return false;
        }

        data.MediaSources = abrSources;
        return true;
    }

    function wrapFetch(realFetch) {
        return function (input, init) {
            var url = typeof input === 'string' ? input : (input && input.url) || '';

            return realFetch.apply(this, arguments).then(function (response) {
                if (!ITEM_RE.test(url)) {
                    return response;
                }

                return response.clone().json().then(function (data) {
                    if (!patchAbrSources(data)) {
                        return response;
                    }

                    return new Response(JSON.stringify(data), {
                        status: response.status,
                        statusText: response.statusText,
                        headers: response.headers,
                    });
                }).catch(function () {
                    return response;
                });
            });
        };
    }

    // Use defineProperty so polyfills (core-js, etc.) that overwrite
    // window.fetch after this script runs get wrapped automatically.
    var currentFetch = wrapFetch(window.fetch);

    Object.defineProperty(window, 'fetch', {
        get: function () { return currentFetch; },
        set: function (newFetch) { currentFetch = wrapFetch(newFetch); },
        configurable: true,
    });
})();
