var ShakaAbrPlayer = (function () {
    'use strict';

    var ABR_INFO_CACHE = new Map();

    function appendApiKey(url, apiKey) {
        if (!apiKey || !url || url.indexOf('api_key=') !== -1) {
            return url;
        }

        return url + (url.indexOf('?') === -1 ? '?' : '&') + 'api_key=' + encodeURIComponent(apiKey);
    }

    function ticksFromSeconds(value) {
        if (typeof value !== 'number' || !isFinite(value)) {
            return 0;
        }

        return value * 1e7;
    }

    function secondsFromTicks(value) {
        if (typeof value !== 'number' || !isFinite(value)) {
            return 0;
        }

        return value / 1e7;
    }

    function clampVolume(value) {
        if (typeof value !== 'number' || !isFinite(value)) {
            return 1;
        }

        if (value < 0) {
            return 0;
        }

        if (value > 1) {
            return 1;
        }

        return value;
    }

    function ShakaAbrPlayer(apiBase, loadShaka) {
        this._apiBase = apiBase || '/api/abr';
        this._loadShaka = loadShaka;
        this._player = null;
        this._videoElement = null;
        this._currentSrc = null;
    }

    ShakaAbrPlayer.prototype.name = 'Shaka ABR Player';
    ShakaAbrPlayer.prototype.type = 'mediaplayer';
    ShakaAbrPlayer.prototype.id = 'shaka-abr-player';
    ShakaAbrPlayer.prototype.priority = 2;

    ShakaAbrPlayer.prototype.canPlayMediaType = function (mediaType) {
        return (mediaType || '').toLowerCase() === 'video';
    };

    ShakaAbrPlayer.prototype.canPlayItem = function (item) {
        if (!item || !item.Id) {
            return Promise.resolve(false);
        }

        var cached = ABR_INFO_CACHE.get(item.Id);
        if (cached !== undefined) {
            return Promise.resolve(cached);
        }

        return fetch(this._apiBase + '/' + item.Id + '/info')
            .then(function (resp) {
                if (!resp.ok) {
                    ABR_INFO_CACHE.set(item.Id, false);
                    return false;
                }

                return resp.json().then(function (data) {
                    var available = data && data.available === true;
                    ABR_INFO_CACHE.set(item.Id, available);
                    return available;
                });
            })
            .catch(function () {
                ABR_INFO_CACHE.set(item.Id, false);
                return false;
            });
    };

    ShakaAbrPlayer.prototype.play = function (options) {
        var self = this;
        options = options || {};

        if (!options.item || !options.item.Id) {
            return Promise.reject(new Error('Missing item Id for ABR playback.'));
        }

        if (typeof self._loadShaka !== 'function') {
            return Promise.reject(new Error('Shaka loader is not configured.'));
        }

        return self.stop(true)
            .catch(function () {
                return Promise.resolve();
            })
            .then(function () {
                return self._loadShaka();
            })
            .then(function () {
                var mediaSource = options.mediaSource || {};
                self._videoElement = mediaSource.videoElement || document.querySelector('video') || document.createElement('video');
                self._player = new shaka.Player();
                return self._player.attach(self._videoElement);
            })
            .then(function () {
                var apiKey = window.ApiClient && typeof window.ApiClient.accessToken === 'function'
                    ? window.ApiClient.accessToken()
                    : null;
                var networkingEngine = self._player.getNetworkingEngine();

                if (networkingEngine) {
                    networkingEngine.registerRequestFilter(function (_type, request) {
                        if (!request || !request.uris || !request.uris.length) {
                            return;
                        }

                        var uri = request.uris[0];
                        if (uri && uri.indexOf(self._apiBase) !== -1) {
                            request.uris[0] = appendApiKey(uri, apiKey);
                        }
                    });
                }

                self._player.configure({
                    abr: {
                        enabled: true,
                        defaultBandwidthEstimate: 2000000,
                    },
                    streaming: {
                        bufferingGoal: 30,
                        rebufferingGoal: 2,
                        bufferBehind: 30,
                    },
                });

                var manifestUrl = self._apiBase + '/' + options.item.Id + '/master.m3u8';
                self._currentSrc = appendApiKey(manifestUrl, apiKey);
                return self._player.load(self._currentSrc);
            })
            .then(function () {
                return self._videoElement.play();
            })
            .catch(function (err) {
                console.error('[ShakaAbrPlayer] play() failed:', err);
                if (window.Events && self._videoElement) {
                    window.Events.trigger(self._videoElement, 'error', [err]);
                }

                return Promise.reject(err);
            });
    };

    ShakaAbrPlayer.prototype.stop = function (destroyPlayer) {
        var self = this;
        if (!self._player) {
            return Promise.resolve();
        }

        return self._player.unload().then(function () {
            if (destroyPlayer) {
                return self.destroy();
            }

            self._currentSrc = null;
            return Promise.resolve();
        });
    };

    ShakaAbrPlayer.prototype.destroy = function () {
        var self = this;
        var player = self._player;
        self._player = null;
        self._currentSrc = null;
        if (player) {
            return player.destroy();
        }

        return Promise.resolve();
    };

    ShakaAbrPlayer.prototype.currentSrc = function () {
        return this._currentSrc;
    };

    ShakaAbrPlayer.prototype.currentTime = function () {
        return this._videoElement ? ticksFromSeconds(this._videoElement.currentTime) : 0;
    };

    ShakaAbrPlayer.prototype.duration = function () {
        return this._videoElement ? ticksFromSeconds(this._videoElement.duration) : 0;
    };

    ShakaAbrPlayer.prototype.paused = function () {
        return !this._videoElement || this._videoElement.paused;
    };

    ShakaAbrPlayer.prototype.isMuted = function () {
        return this._videoElement ? this._videoElement.muted : false;
    };

    ShakaAbrPlayer.prototype.volume = function () {
        return this._videoElement ? this._videoElement.volume : 1;
    };

    ShakaAbrPlayer.prototype.bufferedRanges = function () {
        if (!this._videoElement) {
            return [];
        }

        var ranges = this._videoElement.buffered;
        var result = [];
        var i;
        for (i = 0; i < ranges.length; i++) {
            result.push({
                start: ticksFromSeconds(ranges.start(i)),
                end: ticksFromSeconds(ranges.end(i)),
            });
        }

        return result;
    };

    ShakaAbrPlayer.prototype.pause = function () {
        if (this._videoElement) {
            this._videoElement.pause();
        }
    };

    ShakaAbrPlayer.prototype.unpause = function () {
        if (this._videoElement) {
            this._videoElement.play();
        }
    };

    ShakaAbrPlayer.prototype.setVolume = function (value) {
        if (this._videoElement) {
            this._videoElement.volume = clampVolume(value);
        }
    };

    ShakaAbrPlayer.prototype.setMute = function (mute) {
        if (this._videoElement) {
            this._videoElement.muted = !!mute;
        }
    };

    ShakaAbrPlayer.prototype.seek = function (positionTicks) {
        if (this._videoElement) {
            this._videoElement.currentTime = secondsFromTicks(positionTicks);
        }
    };

    ShakaAbrPlayer.prototype.setPlaybackRate = function (rate) {
        if (this._videoElement && typeof rate === 'number' && isFinite(rate) && rate > 0) {
            this._videoElement.playbackRate = rate;
        }
    };

    ShakaAbrPlayer.prototype.setAudioStreamIndex = function (idx) {
        if (!this._player || typeof idx !== 'number') {
            return;
        }

        var tracks = this._player.getAudioLanguagesAndRoles();
        if (tracks && tracks[idx]) {
            this._player.selectAudioLanguage(tracks[idx].language, tracks[idx].role);
        }
    };

    ShakaAbrPlayer.prototype.setSubtitleStreamIndex = function (_idx) {
        return undefined;
    };

    ShakaAbrPlayer.prototype.getSubtitleOffset = function () {
        return 0;
    };

    ShakaAbrPlayer.prototype.setSubtitleOffset = function (_offset) {
        return undefined;
    };

    ShakaAbrPlayer.prototype.getDeviceProfile = function () {
        return {
            MaxStreamingBitrate: 100000000,
            DirectPlayProfiles: [{
                Type: 'Video',
                Container: 'mp4,m4v',
                VideoCodec: 'h264',
                AudioCodec: 'aac,mp3',
            }],
            TranscodingProfiles: [],
            ContainerProfiles: [],
            CodecProfiles: [],
        };
    };

    return ShakaAbrPlayer;
})();
