(function () {
    'use strict';

    var ABR_API_BASE = '/api/abr';
    var PLAYBACK_INFO_RE = /\/Items\/[a-f0-9]+\/PlaybackInfo/i;

    function isAbrSource(src) {
        return src.Path && src.Path.indexOf(ABR_API_BASE) !== -1 && src.Path.indexOf('.m3u8') !== -1;
    }

    function patchAbrSources(data) {
        if (!data || !data.MediaSources || data.MediaSources.length === 0) {
            return false;
        }

        for (var i = 0; i < data.MediaSources.length; i++) {
            if (isAbrSource(data.MediaSources[i])) {
                var src = data.MediaSources[i];
                src.SupportsDirectPlay = true;
                src.SupportsDirectStream = true;
                src.SupportsTranscoding = false;
                src.TranscodingUrl = null;
                data.MediaSources = [src];
                return true;
            }
        }

        return false;
    }

    function patchApiClient(apiClient) {
        if (!apiClient || apiClient._abrPatched) {
            return;
        }

        var origGetItem = apiClient.getItem;
        if (typeof origGetItem !== 'function') {
            return;
        }

        apiClient._abrPatched = true;

        apiClient.getItem = function (userId, itemId) {
            return origGetItem.call(this, userId, itemId).then(function (item) {
                if (item) {
                    patchAbrSources(item);
                }

                return item;
            });
        };
    }

    function waitForApiClient() {
        if (window.ApiClient) {
            patchApiClient(window.ApiClient);
            return;
        }

        var attempts = 0;
        var timer = setInterval(function () {
            attempts++;
            if (window.ApiClient) {
                clearInterval(timer);
                patchApiClient(window.ApiClient);
            } else if (attempts > 100) {
                clearInterval(timer);
            }
        }, 200);
    }

    waitForApiClient();
})();
