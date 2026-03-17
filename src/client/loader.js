(function () {
    'use strict';

    var ABR_API_BASE = '/api/abr';
    var PLAYBACK_INFO_RE = /\/Items\/[a-f0-9]+\/PlaybackInfo/i;

    function isAbrSource(src) {
        return src.Path && src.Path.indexOf(ABR_API_BASE) !== -1 && src.Path.indexOf('.m3u8') !== -1;
    }

    function enforceDirectPlay(data) {
        if (!data || !data.MediaSources) {
            return false;
        }

        var patched = false;
        for (var i = 0; i < data.MediaSources.length; i++) {
            if (isAbrSource(data.MediaSources[i])) {
                data.MediaSources[i].SupportsDirectPlay = true;
                data.MediaSources[i].SupportsDirectStream = true;
                data.MediaSources[i].SupportsTranscoding = false;
                data.MediaSources[i].TranscodingUrl = null;
                patched = true;
            }
        }

        return patched;
    }

    var origFetch = window.fetch;
    window.fetch = function (input, init) {
        var url = typeof input === 'string' ? input : (input && input.url) || '';

        return origFetch.apply(this, arguments).then(function (response) {
            if (!PLAYBACK_INFO_RE.test(url)) {
                return response;
            }

            return response.clone().json().then(function (data) {
                if (!enforceDirectPlay(data)) {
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
})();
