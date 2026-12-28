using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Playwright;
using PlaywrightFactory = Microsoft.Playwright.Playwright;

namespace StoryTime.BrowserTests;

/// <summary>
/// Loads speech.js into Chromium + WebKit under hostile Safari-like API shapes
/// so bugs like "undefined is not an object" fail here instead of on a device.
/// Served from http://127.0.0.1 so the page is a secure context.
/// Does not require the StoryTime web host.
/// </summary>
public class SpeechJsEnvironmentTests : IAsyncLifetime
{
    private IPlaywright _playwright = null!;
    private string _speechJs = null!;

    public async Task InitializeAsync()
    {
        _playwright = await PlaywrightFactory.CreateAsync();
        _speechJs = await File.ReadAllTextAsync(FindSpeechJsPath());
    }

    public Task DisposeAsync()
    {
        _playwright.Dispose();
        return Task.CompletedTask;
    }

    public static IEnumerable<object[]> Engines() =>
    [
        ["chromium"],
        ["webkit"],
    ];

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Legacy_recorder_stream_dereference_matches_user_facing_undefined_error(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var message = await session.Page.EvaluateAsync<string>("""
            (() => {
              const recorder = { /* Safari-shaped: no usable stream */ };
              try {
                recorder.stream.getTracks().forEach(t => t.stop());
                return '';
              } catch (e) {
                return String(e && e.message ? e.message : e);
              }
            })()
            """);

        message.Should().NotBeNullOrWhiteSpace();
        message.ToLowerInvariant().Should().Match(m =>
            m.Contains("undefined") || m.Contains("null"));
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Missing_mediaDevices_returns_friendly_error_not_undefined_crash(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;

        await page.EvaluateAsync("""
            Object.defineProperty(navigator, 'mediaDevices', {
              configurable: true,
              get: () => undefined
            });
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                await window.storytimeSpeech.start();
                return { ok: true, error: null };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e) };
              }
            }
            """);

        result.Ok.Should().BeFalse();
        result.Error.Should().NotBeNullOrWhiteSpace();
        result.Error!.ToLowerInvariant().Should().NotContain("undefined is not an object");
        result.Error.ToLowerInvariant().Should().NotContain("cannot read properties of undefined");
        result.Error.ToLowerInvariant().Should().Match(m =>
            m.Contains("secure") || m.Contains("microphone") || m.Contains("https") || m.Contains("localhost"));
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task MediaRecorder_without_stream_property_can_start_and_stop(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                await window.storytimeSpeech.start();
                await new Promise(r => setTimeout(r, 150));
                const b64 = await window.storytimeSpeech.stop();
                return {
                  ok: true,
                  error: null,
                  hasAudio: !!(b64 && b64.length > 4)
                };
              } catch (e) {
                return {
                  ok: false,
                  error: String(e && e.message ? e.message : e),
                  hasAudio: false
                };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.HasAudio.Should().BeTrue("stop() must not touch recorder.stream");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_survives_apple_ua_without_audio_context_or_speech_recognition(string engine)
    {
        // UA must be on Navigator.prototype before speech.js reads it (instance overrides are ignored).
        const string boot = """
            Object.defineProperty(Navigator.prototype, 'userAgent', {
              configurable: true,
              get: () => 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1'
            });
            """;

        await using var session = await OpenEngineAsync(engine, bootScript: boot);
        var page = session.Page;

        var apple = await page.EvaluateAsync<bool>("""
            (() => {
              const ua = navigator.userAgent || '';
              return /iPhone/.test(ua);
            })()
            """);
        apple.Should().BeTrue("harness must present an iPhone UA");

        await page.EvaluateAsync("""
            Object.defineProperty(window, 'AudioContext', { configurable: true, get: () => undefined });
            Object.defineProperty(window, 'webkitAudioContext', { configurable: true, get: () => undefined });
            let speechRecConstructed = false;
            window.SpeechRecognition = function() {
              speechRecConstructed = true;
              throw new Error('SpeechRecognition should not run on Apple UA');
            };
            window.webkitSpeechRecognition = window.SpeechRecognition;
            window.__speechRecConstructed = () => speechRecConstructed;
            """);
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true, mp4Only: true);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: true,
                  maxMs: 400,
                  minMs: 0,
                  silenceMs: 50
                });
                return {
                  ok: true,
                  error: null,
                  hasAudio: !!(out && out.audioBase64 && out.audioBase64.length > 4),
                  mime: out && out.mime,
                  cancelled: !!(out && out.cancelled),
                  speechRecUsed: window.__speechRecConstructed()
                };
              } catch (e) {
                return {
                  ok: false,
                  error: String(e && e.message ? e.message : e),
                  hasAudio: false,
                  speechRecUsed: window.__speechRecConstructed()
                };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.SpeechRecUsed.Should().BeFalse("Apple UA must skip browser SpeechRecognition");
        result.HasAudio.Should().BeTrue();
        result.Mime.Should().NotBeNullOrWhiteSpace();
        result.Mime!.ToLowerInvariant().Should().Contain("mp4");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_prefers_mp4_on_apple_even_when_webm_claims_supported(string engine)
    {
        const string boot = """
            Object.defineProperty(Navigator.prototype, 'userAgent', {
              configurable: true,
              get: () => 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1'
            });
            """;

        await using var session = await OpenEngineAsync(engine, bootScript: boot);
        var page = session.Page;
        await page.EvaluateAsync("""
            Object.defineProperty(window, 'AudioContext', { configurable: true, get: () => undefined });
            Object.defineProperty(window, 'webkitAudioContext', { configurable: true, get: () => undefined });
            """);
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true, mp4Only: false);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                const webmOk = MediaRecorder.isTypeSupported('audio/webm');
                const mp4Ok = MediaRecorder.isTypeSupported('audio/mp4');
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 400,
                  minMs: 0,
                  silenceMs: 50
                });
                return {
                  ok: webmOk && mp4Ok,
                  error: null,
                  mime: out && out.mime
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), mime: null };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Mime.Should().NotBeNullOrWhiteSpace();
        result.Mime!.ToLowerInvariant().Should().Contain("mp4");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Speak_falls_back_to_browser_tts_when_server_audio_is_garbage(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var result = await ProbeAsync(session.Page, """
            async () => {
              try {
                const junk = btoa('NOT_AN_AUDIO_FILE!!!!!!!!!!!!');
                await window.storytimeSpeech.speak('Hello from Aria', junk, 'audio/wav', { lang: 'en-US' });
                return { ok: true, error: null };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e) };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Speak_calls_load_on_playback_element_before_play(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var result = await ProbeAsync(session.Page, """
            async () => {
              try {
                const orig = document.createElement.bind(document);
                document.createElement = function (tag) {
                  const el = orig(tag);
                  if (String(tag).toLowerCase() !== 'audio') return el;
                  let ready = 0;
                  let ended = false;
                  Object.defineProperty(el, 'readyState', { configurable: true, get: () => ready });
                  Object.defineProperty(el, 'ended', { configurable: true, get: () => ended, set: (v) => { ended = !!v; } });
                  Object.defineProperty(el, 'paused', { configurable: true, get: () => !ended, set() {} });
                  el.load = function () {
                    window.__playbackLoad = true;
                    ready = 4;
                    el.dispatchEvent(new Event('canplay'));
                  };
                  el.play = async function () {
                    ended = true;
                    if (typeof el.onended === 'function') el.onended();
                    return;
                  };
                  return el;
                };
                const riff = new Uint8Array(16);
                riff[0] = 82; riff[1] = 73; riff[2] = 70; riff[3] = 70;
                let binary = '';
                for (let i = 0; i < riff.length; i++) binary += String.fromCharCode(riff[i]);
                await window.storytimeSpeech.speak('Hello from Aria', btoa(binary), 'audio/wav', { lang: 'en-US' });
                return { ok: !!window.__playbackLoad, error: null };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e) };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Speak_falls_back_when_html_audio_play_never_settles(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var result = await ProbeAsync(session.Page, """
            async () => {
              try {
                HTMLMediaElement.prototype.play = function () {
                  window.__hangPlay = (window.__hangPlay || 0) + 1;
                  return new Promise(() => {});
                };
                const riff = new Uint8Array(16);
                riff[0] = 82; riff[1] = 73; riff[2] = 70; riff[3] = 70;
                let binary = '';
                for (let i = 0; i < riff.length; i++) binary += String.fromCharCode(riff[i]);
                const started = Date.now();
                await window.storytimeSpeech.speak('Hello from Aria', btoa(binary), 'audio/wav', { lang: 'en-US' });
                return {
                  ok: true,
                  error: null,
                  elapsedMs: Date.now() - started,
                  gum: window.__hangPlay || 0
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), elapsedMs: 0, gum: -1 };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Gum.Should().BeGreaterThan(0);
        result.ElapsedMs.Should().BeLessThan(15000, "a hung play() promise must not block the interview");
        result.ElapsedMs.Should().BeGreaterThan(2000);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task PickBrowserVoice_prefers_female_american_english(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var result = await ProbeAsync(session.Page, """
            () => {
              const voices = [
                { name: 'Microsoft David - English (United States)', lang: 'en-US' },
                { name: 'Google UK English Male', lang: 'en-GB' },
                { name: 'Microsoft Zira - English (United States)', lang: 'en-US' },
                { name: 'Google français', lang: 'fr-FR' }
              ];
              const picked = window.storytimeSpeech.pickBrowserVoice(voices, { lang: 'en-US' });
              return {
                ok: !!picked && /zira/i.test(picked.name) && /^en-US$/i.test(picked.lang),
                name: picked && picked.name,
                error: null
              };
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} picked={result.Name}");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Unlock_and_speak_complete_without_hanging(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var result = await ProbeAsync(session.Page, """
            async () => {
              try {
                const unlocked = window.storytimeSpeechUnlock();
                await window.storytimeSpeech.speak('Hello from Aria', null, null, { lang: 'en-US' });
                return { ok: !!unlocked, error: null };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e) };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Unlock_plays_unmuted_visually_hidden_audio(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var result = await ProbeAsync(session.Page, """
            () => {
              try {
                window.storytimeSpeechUnlock();
                const el = document.getElementById('storytime-playback');
                return {
                  ok: !!(el && el.muted === false && el.hidden === false && el.classList.contains('storytime-playback')),
                  error: null
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e) };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Unlock_second_call_does_not_replay_silent_wav(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var result = await ProbeAsync(session.Page, """
            () => {
              try {
                window.storytimeSpeechUnlock();
                const el = document.getElementById('storytime-playback');
                const first = el && el.src;
                window.storytimeSpeechUnlock();
                const second = el && el.src;
                return {
                  ok: !!(first && first === second),
                  error: first === second ? null : 'second unlock replaced playback src'
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e) };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Warmup_calls_getUserMedia_in_the_same_turn(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);

        var result = await ProbeAsync(page, """
            () => {
              try {
                let gum = 0;
                const orig = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices);
                navigator.mediaDevices.getUserMedia = (c) => { gum += 1; return orig(c); };
                window.storytimeWarmupMic();
                const gestured = typeof window.storytimeHasRecentMicGesture === 'function'
                  && window.storytimeHasRecentMicGesture();
                return {
                  ok: gum === 1 && gestured,
                  error: gum === 0 ? 'getUserMedia deferred past the tap' : (gestured ? null : 'mic gesture was not stamped'),
                  gum
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), gum: -1 };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Gum.Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Denied_mic_permission_still_calls_getUserMedia(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                let gum = 0;
                navigator.mediaDevices.getUserMedia = async () => {
                  gum += 1;
                  const err = new Error('Permission denied');
                  err.name = 'NotAllowedError';
                  throw err;
                };
                Object.defineProperty(navigator, 'permissions', {
                  configurable: true,
                  value: {
                    query: async () => ({ state: 'denied', addEventListener() {} })
                  }
                });
                try {
                  await window.storytimeSpeech.ensureMic();
                  return { ok: false, error: 'ensureMic succeeded while denied', gum };
                } catch (e) {
                  const message = String(e && e.message ? e.message : e);
                  return {
                    ok: gum >= 1 && message.includes('mic-denied'),
                    error: gum >= 1 ? null : 'getUserMedia was skipped; the OS prompt never ran',
                    gum
                  };
                }
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), gum: -1 };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Gum.Should().BeGreaterThanOrEqualTo(1);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_starts_when_MediaRecorder_rejects_timeslice(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);
        await page.EvaluateAsync("""
            Object.defineProperty(window, 'AudioContext', { configurable: true, get: () => undefined });
            Object.defineProperty(window, 'webkitAudioContext', { configurable: true, get: () => undefined });
            const Orig = window.MediaRecorder;
            window.MediaRecorder = function(stream, options) {
              const rec = Orig(stream, options);
              const origStart = rec.start.bind(rec);
              rec.start = function (timeslice) {
                if (arguments.length > 0)
                  throw new Error('timeslice not supported');
                return origStart();
              };
              return rec;
            };
            window.MediaRecorder.isTypeSupported = Orig.isTypeSupported;
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 400,
                  minMs: 0,
                  silenceMs: 50
                });
                return {
                  ok: true,
                  error: null,
                  hasAudio: !!(out && out.audioBase64 && out.audioBase64.length > 4),
                  cancelled: !!(out && out.cancelled)
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), hasAudio: false };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Cancelled.Should().BeFalse();
        result.HasAudio.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_finishes_when_MediaRecorder_onstop_never_fires(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);
        await page.EvaluateAsync("""
            Object.defineProperty(window, 'AudioContext', { configurable: true, get: () => undefined });
            Object.defineProperty(window, 'webkitAudioContext', { configurable: true, get: () => undefined });
            const Orig = window.MediaRecorder;
            window.MediaRecorder = function(stream, options) {
              const rec = Orig(stream, options);
              rec.stop = function () { this.state = 'inactive'; };
              return rec;
            };
            window.MediaRecorder.isTypeSupported = Orig.isTypeSupported;
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                const started = Date.now();
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 400,
                  minMs: 0,
                  silenceMs: 50
                });
                return {
                  ok: true,
                  error: null,
                  elapsedMs: Date.now() - started,
                  cancelled: !!(out && out.cancelled)
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), elapsedMs: 0 };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Cancelled.Should().BeFalse();
        result.ElapsedMs.Should().BeLessThan(5000, "listen must not hang waiting for onstop");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Blazor_flat_speech_aliases_are_bound(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var result = await ProbeAsync(session.Page, """
            () => {
              const ready = typeof window.storytimeSpeechReady === 'function' && window.storytimeSpeechReady();
              const speak = typeof window.storytimeSpeechSpeak === 'function';
              const listen = typeof window.storytimeSpeechListen === 'function';
              const stop = typeof window.storytimeSpeechStopAll === 'function';
              const idle = typeof window.storytimeSpeechIdle === 'function';
              const unlock = typeof window.storytimeSpeechUnlock === 'function';
              const micLive = typeof window.storytimeSpeechIsMicLive === 'function';
              return { ok: ready && speak && listen && stop && unlock && idle && micLive, error: null };
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine}");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Session_keeps_microphone_live_across_listen_and_idle(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                window.storytimeWarmupMic();
                await window.storytimeAcquireMic();
                const afterAcquire = window.storytimeSpeech.isMicLive();
                const first = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 300,
                  minMs: 0,
                  silenceMs: 50
                });
                const afterListen = window.storytimeSpeech.isMicLive();
                window.storytimeSpeech.idle();
                const afterIdle = window.storytimeSpeech.isMicLive();
                window.storytimeSpeech.stopAll();
                const afterStop = window.storytimeSpeech.isMicLive();
                return {
                  ok: !!(afterAcquire && afterListen && afterIdle && !afterStop && first && first.audioBase64),
                  error: null,
                  hasAudio: !!(first && first.audioBase64)
                };
              } catch (e) {
                return {
                  ok: false,
                  error: String(e && e.message ? e.message : e),
                  hasAudio: false
                };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.HasAudio.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Warmup_after_stopAll_starts_getUserMedia_again(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                let gum = 0;
                const orig = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices);
                navigator.mediaDevices.getUserMedia = async (c) => {
                  gum += 1;
                  const stream = await orig(c);
                  stream.getTracks().forEach((t) => {
                    t.readyState = 'live';
                    t.enabled = true;
                  });
                  return stream;
                };
                window.storytimeWarmupMic();
                await new Promise((r) => setTimeout(r, 40));
                window.storytimeSpeech.stopAll();
                window.storytimeWarmupMic();
                await window.storytimeAcquireMic();
                return {
                  ok: true,
                  error: null,
                  gum,
                  cancelled: !window.storytimeSpeech.isMicLive()
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), gum: -1, cancelled: true };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Gum.Should().BeGreaterThanOrEqualTo(2, "pagehide/stopAll must drop the warmup promise so the next tap can getUserMedia");
        result.Cancelled.Should().BeFalse("the second tap must leave a live microphone");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Warmup_after_soft_timeout_starts_fresh_getUserMedia_not_near_expired_race(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                let gum = 0;
                const hangers = [];
                const orig = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices);
                navigator.mediaDevices.getUserMedia = (c) => {
                  gum += 1;
                  if (gum === 1) {
                    return new Promise((resolve, reject) => {
                      hangers.push({ resolve, reject, constraints: c });
                    });
                  }
                  return orig(c);
                };
                // First micCheckAttempt: ensureMic joins a hanging GUM (soft-timeout window).
                window.storytimeWarmupMic();
                await new Promise((r) => setTimeout(r, 30));
                if (gum !== 1)
                  return { ok: false, error: 'first warmup did not call getUserMedia', gum };

                // New micCheckAttempt (C# invalidate) + Allow tap WarmupMic must start
                // fresh GUM, not join the same in-flight Promise.race near expiry.
                if (typeof window.storytimeInvalidateMicSession !== 'function')
                  return { ok: false, error: 'storytimeInvalidateMicSession missing', gum };
                window.storytimeInvalidateMicSession(false);
                window.storytimeWarmupMic();
                await window.storytimeAcquireMic();
                const live = window.storytimeSpeech.isMicLive();
                return {
                  ok: gum >= 2 && live,
                  error: gum < 2
                    ? 'retry joined the hanging ensureMic race instead of a fresh getUserMedia'
                    : (live ? null : 'acquire left no live tracks'),
                  gum
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), gum: -1 };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Gum.Should().BeGreaterThanOrEqualTo(2);
    }

    /// <summary>
    /// Sound is loud for each [from, to) window, in ms after recording starts.
    /// Elapsed time shows which rule ended the answer.
    /// </summary>
    [Theory]
    // A pause shorter than silenceMs does not end the answer.
    [InlineData("[[800, 1600], [2400, 3200]]", 1500, 20000, 20000, 4300, 6500)]
    // Talking past noSpeechMs is fine once someone has spoken.
    [InlineData("[[800, 3000]]", 500, 20000, 1500, 3200, 5500)]
    // Nobody speaks: stop at noSpeechMs, long before maxMs.
    [InlineData("[]", 500, 20000, 1500, 1400, 4000)]
    public async Task Listen_ends_on_a_real_pause_not_on_a_short_one(
        string loud, int silenceMs, int maxMs, int noSpeechMs, int atLeastMs, int atMostMs)
    {
        await using var session = await OpenEngineAsync("chromium");
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);
        await page.EvaluateAsync("""
            (loudJson) => {
              const loud = JSON.parse(loudJson);
              window.AudioContext = function ScriptedAudioContext() {
                this.state = 'running';
                this.resume = () => Promise.resolve();
                this.destination = {};
                this.createGain = () => ({ gain: { value: 0 }, connect() {}, disconnect() {} });
                this.createMediaStreamSource = () => ({ connect() {}, disconnect() {} });
                this.createAnalyser = () => {
                  const started = Date.now();
                  return {
                    fftSize: 2048,
                    connect() {},
                    disconnect() {},
                    getByteTimeDomainData(data) {
                      const at = Date.now() - started;
                      const on = loud.some(([from, to]) => at >= from && at < to);
                      for (let i = 0; i < data.length; i++) data[i] = on ? 255 : 128;
                    }
                  };
                };
              };
              window.webkitAudioContext = window.AudioContext;
            }
            """, loud);

        var elapsed = await page.EvaluateAsync<int>($$"""
            async () => {
              const started = Date.now();
              await window.storytimeSpeech.listen({
                preferBrowser: false, minMs: 0,
                silenceMs: {{silenceMs}}, maxMs: {{maxMs}} + 45000, noSpeechMs: {{noSpeechMs}}
              });
              return Date.now() - started;
            }
            """);

        elapsed.Should().BeInRange(atLeastMs, atMostMs);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_waits_for_speech_instead_of_ending_after_a_thinking_pause(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);
        await page.EvaluateAsync("""
            () => {
              window.AudioContext = function SilentAudioContext() {
                this.state = 'running';
                this.resume = () => Promise.resolve();
                this.destination = {};
                this.createGain = () => ({ gain: { value: 0 }, connect() {}, disconnect() {} });
                this.createMediaStreamSource = () => ({ connect() {}, disconnect() {} });
                this.createAnalyser = () => ({
                  fftSize: 2048,
                  connect() {},
                  disconnect() {},
                  getByteTimeDomainData(data) {
                    for (let i = 0; i < data.length; i++) data[i] = 128;
                  }
                });
              };
              window.webkitAudioContext = window.AudioContext;
            }
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                const started = Date.now();
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 2200,
                  minMs: 0,
                  silenceMs: 80
                });
                return {
                  ok: true,
                  error: null,
                  elapsedMs: Date.now() - started,
                  hasAudio: !!(out && out.audioBase64)
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), elapsedMs: 0, hasAudio: false };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.ElapsedMs.Should().BeGreaterThan(1800,
            "silence without speech must wait for maxMs, not a 4s thinking cutoff");
        result.HasAudio.Should().BeFalse("quiet analyser takes must not upload silence to Whisper");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_401_from_bff_does_not_dump_audio_over_signalr(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);
        await page.EvaluateAsync("""
            Object.defineProperty(window, 'AudioContext', { configurable: true, get: () => undefined });
            Object.defineProperty(window, 'webkitAudioContext', { configurable: true, get: () => undefined });
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                sessionStorage.setItem('storytime.auth', JSON.stringify({ Token: 'expired' }));
                window.fetch = async () => ({
                  ok: false,
                  status: 401,
                  json: async () => ({ error: 'unauthorized' })
                });
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 400,
                  minMs: 0,
                  silenceMs: 50,
                  archiveId: '00000000-0000-0000-0000-000000000001',
                  transcribeUrl: '/bff/transcribe'
                });
                return {
                  ok: true,
                  error: null,
                  unauthorized: !!(out && out.unauthorized),
                  hasAudio: !!(out && out.audioBase64)
                };
              } catch (e) {
                return {
                  ok: false,
                  error: String(e && e.message ? e.message : e),
                  unauthorized: false,
                  hasAudio: false
                };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Unauthorized.Should().BeTrue();
        result.HasAudio.Should().BeFalse("a 401 must not fall back to SignalR base64");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_require_existing_mic_cancels_instead_of_getUserMedia(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                let gum = 0;
                const orig = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices);
                navigator.mediaDevices.getUserMedia = async (c) => { gum += 1; return orig(c); };
                window.storytimeSpeech.stopAll();
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  requireExistingMic: true,
                  maxMs: 400,
                  minMs: 0,
                  silenceMs: 50
                });
                return {
                  ok: true,
                  error: null,
                  cancelled: !!(out && out.cancelled),
                  gum
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), cancelled: false, gum: -1 };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Cancelled.Should().BeTrue();
        result.Gum.Should().Be(0, "listen must not re-acquire after pagehide without a tap");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_awaits_suspended_audio_context_before_connecting_vad(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);
        await page.EvaluateAsync("""
            () => {
              window.AudioContext = function SuspendedAudioContext() {
                this.state = 'suspended';
                this._resumeDone = 0;
                this._sourceAt = 0;
                this._resumePromise = null;
                this.resume = () => {
                  if (this._resumePromise) return this._resumePromise;
                  this._resumePromise = new Promise((resolve) => {
                    setTimeout(() => {
                      this.state = 'running';
                      this._resumeDone = Date.now();
                      resolve();
                    }, 120);
                  });
                  return this._resumePromise;
                };
                this.destination = {};
                this.createGain = () => ({ gain: { value: 0 }, connect() {}, disconnect() {} });
                this.createMediaStreamSource = () => {
                  this._sourceAt = Date.now();
                  return { connect() {}, disconnect() {} };
                };
                this.createAnalyser = () => ({
                  fftSize: 2048,
                  connect() {},
                  disconnect() {},
                  getByteTimeDomainData(data) {
                    for (let i = 0; i < data.length; i++) data[i] = 128;
                  }
                });
                window.__vadCtx = this;
              };
              window.webkitAudioContext = window.AudioContext;
            }
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 400,
                  minMs: 0,
                  silenceMs: 50
                });
                const ctx = window.__vadCtx;
                return {
                  ok: true,
                  error: null,
                  hasAudio: !!(out && out.audioBase64),
                  sourceAfterResume: !!(ctx && ctx._sourceAt && ctx._resumeDone && ctx._sourceAt >= ctx._resumeDone)
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), hasAudio: false, sourceAfterResume: false };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.SourceAfterResume.Should().BeTrue("VAD must not attach while AudioContext is still suspended");
        result.HasAudio.Should().BeFalse("quiet analyser takes must not upload silence");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_skips_empty_recorder_blob_without_signalr_dump(string engine)
    {
        await using var session = await OpenEngineAsync(engine);
        var page = session.Page;
        await page.EvaluateAsync("""
            Object.defineProperty(window, 'AudioContext', { configurable: true, get: () => undefined });
            Object.defineProperty(window, 'webkitAudioContext', { configurable: true, get: () => undefined });
            """);
        await page.EvaluateAsync("""
            () => {
              const fakeTrack = {
                kind: 'audio',
                enabled: true,
                readyState: 'live',
                stop() { this.readyState = 'ended'; },
                addEventListener() {},
                removeEventListener() {}
              };
              const fakeStream = {
                getTracks() { return [fakeTrack]; },
                getAudioTracks() { return [fakeTrack]; },
                getVideoTracks() { return []; },
                addTrack() {},
                removeTrack() {},
                addEventListener() {},
                removeEventListener() {}
              };
              Object.defineProperty(navigator, 'mediaDevices', {
                configurable: true,
                value: { getUserMedia: async () => fakeStream }
              });
              window.MediaRecorder = function(stream) {
                const rec = {
                  state: 'inactive',
                  mimeType: 'audio/webm',
                  ondataavailable: null,
                  onstop: null,
                  start() { this.state = 'recording'; },
                  stop() {
                    this.state = 'inactive';
                    if (typeof this.onstop === 'function') this.onstop();
                  }
                };
                rec.stream = stream;
                return rec;
              };
              window.MediaRecorder.isTypeSupported = () => true;
            }
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                sessionStorage.setItem('storytime.auth', JSON.stringify({ Token: 'test' }));
                let fetches = 0;
                window.fetch = async () => {
                  fetches += 1;
                  return { ok: true, status: 200, json: async () => ({ transcript: 'nope' }) };
                };
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 350,
                  minMs: 0,
                  silenceMs: 50,
                  archiveId: '00000000-0000-0000-0000-000000000001',
                  transcribeUrl: '/bff/transcribe'
                });
                return {
                  ok: true,
                  error: null,
                  fetches,
                  audioNull: !!(out && out.audioBase64 === null)
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), fetches: -1, audioNull: false };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Fetches.Should().Be(0, "an empty take must not POST to the BFF");
        result.AudioNull.Should().BeTrue("an empty take must not fall through to SignalR base64");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_apple_echo_settle_waits_longer_than_desktop(string engine)
    {
        const string boot = """
            Object.defineProperty(Navigator.prototype, 'userAgent', {
              configurable: true,
              get: () => 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1'
            });
            """;

        await using var session = await OpenEngineAsync(engine, bootScript: boot);
        var page = session.Page;

        var result = await ProbeAsync(page, """
            async () => {
              try {
                window.storytimeSpeech.stopAll();
                const started = Date.now();
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  requireExistingMic: true,
                  maxMs: 200,
                  minMs: 0,
                  silenceMs: 50
                });
                return {
                  ok: true,
                  error: null,
                  cancelled: !!(out && out.cancelled),
                  elapsedMs: Date.now() - started
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), cancelled: false, elapsedMs: 0 };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Cancelled.Should().BeTrue();
        result.ElapsedMs.Should().BeGreaterThan(400,
            "Apple Bluetooth/iOS needs a longer echo gap than the 280ms desktop settle");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_ignores_aria_echo_tail_instead_of_transcribing_it(string engine)
    {
        const string boot = """
            Object.defineProperty(Navigator.prototype, 'userAgent', {
              configurable: true,
              get: () => 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1'
            });
            """;

        await using var session = await OpenEngineAsync(engine, bootScript: boot);
        var page = session.Page;
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true);
        await page.EvaluateAsync("""
            () => {
              window.AudioContext = function EchoThenQuietAudioContext() {
                this.state = 'running';
                this.resume = () => Promise.resolve();
                this.destination = {};
                this._ticks = 0;
                this.createGain = () => ({ gain: { value: 0 }, connect() {}, disconnect() {} });
                this.createMediaStreamSource = () => ({ connect() {}, disconnect() {} });
                this.createAnalyser = () => {
                  const self = this;
                  return {
                    fftSize: 2048,
                    connect() {},
                    disconnect() {},
                    getByteTimeDomainData(data) {
                      self._ticks += 1;
                      const loud = self._ticks <= 2;
                      for (let i = 0; i < data.length; i++) data[i] = loud ? 255 : 128;
                    }
                  };
                };
              };
              window.webkitAudioContext = window.AudioContext;
            }
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                const started = Date.now();
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 2200,
                  minMs: 0,
                  silenceMs: 80
                });
                return {
                  ok: true,
                  error: null,
                  elapsedMs: Date.now() - started,
                  hasAudio: !!(out && out.audioBase64)
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), elapsedMs: 0, hasAudio: false };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.ElapsedMs.Should().BeGreaterThan(1800,
            "Aria's speaker echo must not count as the user's answer");
        result.HasAudio.Should().BeFalse("echo-only takes must not upload to Whisper");
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_on_apple_starts_without_timeslice_and_does_not_requestData(string engine)
    {
        const string boot = """
            Object.defineProperty(Navigator.prototype, 'userAgent', {
              configurable: true,
              get: () => 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1'
            });
            """;

        await using var session = await OpenEngineAsync(engine, bootScript: boot);
        var page = session.Page;
        await page.EvaluateAsync("""
            Object.defineProperty(window, 'AudioContext', { configurable: true, get: () => undefined });
            Object.defineProperty(window, 'webkitAudioContext', { configurable: true, get: () => undefined });
            """);
        await page.EvaluateAsync("""
            () => {
              const fakeTrack = {
                kind: 'audio',
                enabled: true,
                readyState: 'live',
                stop() { this.readyState = 'ended'; },
                addEventListener() {},
                removeEventListener() {}
              };
              const fakeStream = {
                getTracks() { return [fakeTrack]; },
                getAudioTracks() { return [fakeTrack]; },
                getVideoTracks() { return []; },
                addTrack() {},
                removeTrack() {},
                addEventListener() {},
                removeEventListener() {}
              };
              Object.defineProperty(navigator, 'mediaDevices', {
                configurable: true,
                value: { getUserMedia: async () => fakeStream }
              });
              window.__recorderCalls = { startArgs: [], requestData: 0 };
              window.MediaRecorder = function(stream) {
                const rec = {
                  state: 'inactive',
                  mimeType: 'audio/mp4',
                  ondataavailable: null,
                  onstop: null,
                  start(timeslice) {
                    window.__recorderCalls.startArgs.push(timeslice);
                    this.state = 'recording';
                  },
                  requestData() { window.__recorderCalls.requestData += 1; },
                  stop() {
                    this.state = 'inactive';
                    if (typeof this.ondataavailable === 'function') {
                      this.ondataavailable({
                        data: new Blob([new Uint8Array(32).fill(7)], { type: 'audio/mp4' })
                      });
                    }
                    if (typeof this.onstop === 'function') this.onstop();
                  }
                };
                rec.stream = stream;
                return rec;
              };
              window.MediaRecorder.isTypeSupported = (type) => String(type || '').includes('mp4');
            }
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 350,
                  minMs: 0,
                  silenceMs: 50
                });
                const calls = window.__recorderCalls;
                return {
                  ok: true,
                  error: null,
                  hasAudio: !!(out && out.audioBase64),
                  name: JSON.stringify(calls.startArgs),
                  gum: calls.requestData
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), hasAudio: false, name: '', gum: -1 };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Name.Should().Be("[null]", "Apple must call start() with no timeslice so the m4a container is complete");
        result.Gum.Should().Be(0, "requestData mid-take truncates Apple AAC");
        result.HasAudio.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public async Task Listen_on_apple_does_not_disable_microphone_tracks(string engine)
    {
        const string boot = """
            Object.defineProperty(Navigator.prototype, 'userAgent', {
              configurable: true,
              get: () => 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1'
            });
            """;

        await using var session = await OpenEngineAsync(engine, bootScript: boot);
        var page = session.Page;
        await page.EvaluateAsync("""
            Object.defineProperty(window, 'AudioContext', { configurable: true, get: () => undefined });
            Object.defineProperty(window, 'webkitAudioContext', { configurable: true, get: () => undefined });
            """);
        await InstallSafariShapedMicAsync(page, hideRecorderStream: true, mp4Only: true);
        await page.EvaluateAsync("""
            () => {
              window.__micEnabledSets = [];
              const orig = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices);
              navigator.mediaDevices.getUserMedia = async (c) => {
                const stream = await orig(c);
                stream.getAudioTracks().forEach((t) => {
                  let value = t.enabled !== false;
                  Object.defineProperty(t, 'enabled', {
                    configurable: true,
                    get() { return value; },
                    set(v) {
                      window.__micEnabledSets.push(!!v);
                      value = !!v;
                    }
                  });
                });
                return stream;
              };
            }
            """);

        var result = await ProbeAsync(page, """
            async () => {
              try {
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 350,
                  minMs: 0,
                  silenceMs: 50
                });
                const sets = window.__micEnabledSets || [];
                return {
                  ok: true,
                  error: null,
                  hasAudio: !!(out && out.audioBase64),
                  name: JSON.stringify(sets),
                  gum: sets.filter((v) => v === false).length
                };
              } catch (e) {
                return { ok: false, error: String(e && e.message ? e.message : e), hasAudio: false, name: '', gum: -1 };
              }
            }
            """);

        result.Ok.Should().BeTrue($"engine={engine} error={result.Error}");
        result.Gum.Should().Be(0, "Safari must not set track.enabled = false; re-enable often stays silent");
        result.HasAudio.Should().BeTrue();
    }

    private async Task<EngineSession> OpenEngineAsync(string engine, string? bootScript = null)
    {
        IBrowserType type = engine switch
        {
            "webkit" => _playwright.Webkit,
            "firefox" => _playwright.Firefox,
            _ => _playwright.Chromium
        };

        IBrowser browser;
        try
        {
            browser = await type.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        }
        catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Playwright {engine} is not installed. Run: pwsh bin/Debug/net10.0/playwright.ps1 install {engine}",
                ex);
        }

        var boot = string.IsNullOrWhiteSpace(bootScript) ? "" : $"<script>\n{bootScript}\n</script>\n";
        var html = $"""
            <!DOCTYPE html>
            <html><head><meta charset="utf-8"><title>speech harness</title></head>
            <body>
            {boot}
            <script>
            {_speechJs.Replace("</script>", "<\\/script>", StringComparison.Ordinal)}
            </script>
            </body></html>
            """;

        var server = new HarnessServer(html);
        server.Start();

        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            IgnoreHTTPSErrors = true,
            Permissions = engine == "chromium" ? ["microphone"] : null
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => !!window.storytimeSpeech");
        return new EngineSession(browser, context, page, server);
    }

    private static async Task InstallSafariShapedMicAsync(IPage page, bool hideRecorderStream, bool mp4Only = false)
    {
        await page.EvaluateAsync("""
            ({ hideRecorderStream, mp4Only }) => {
              const fakeTrack = {
                kind: 'audio',
                enabled: true,
                readyState: 'live',
                stop() { this.readyState = 'ended'; },
                addEventListener() {},
                removeEventListener() {}
              };
              const fakeStream = {
                getTracks() { return [fakeTrack]; },
                getAudioTracks() { return [fakeTrack]; },
                getVideoTracks() { return []; },
                addTrack() {},
                removeTrack() {},
                addEventListener() {},
                removeEventListener() {}
              };

              Object.defineProperty(navigator, 'mediaDevices', {
                configurable: true,
                value: {
                  getUserMedia: async () => fakeStream
                }
              });

              window.MediaRecorder = function(stream, options) {
                const mime = (options && options.mimeType) || (mp4Only ? 'audio/mp4' : 'audio/webm');
                const rec = {
                  state: 'inactive',
                  mimeType: mime,
                  ondataavailable: null,
                  onstop: null,
                  _timer: null,
                  start(timeslice) {
                    this.state = 'recording';
                    this._timer = setInterval(() => {
                      if (typeof this.ondataavailable === 'function') {
                        this.ondataavailable({
                          data: new Blob([new Uint8Array([1,2,3,4,5,6,7,8,9,10])], { type: mime })
                        });
                      }
                    }, timeslice || 80);
                  },
                  stop() {
                    this.state = 'inactive';
                    if (this._timer) clearInterval(this._timer);
                    if (typeof this.onstop === 'function') this.onstop();
                  }
                };
                if (hideRecorderStream) {
                  Object.defineProperty(rec, 'stream', {
                    configurable: true,
                    get: () => undefined
                  });
                } else {
                  rec.stream = stream;
                }
                return rec;
              };
              window.MediaRecorder.isTypeSupported = (type) => {
                const t = String(type || '');
                if (mp4Only) return t.includes('mp4') || t.includes('aac');
                return t.includes('webm') || t.includes('mp4') || t.includes('ogg') || t.includes('aac');
              };
            }
            """, new { hideRecorderStream, mp4Only });
    }

    private static async Task<ProbeResult> ProbeAsync(IPage page, string script) =>
        await page.EvaluateAsync<ProbeResult>(script);

    private static string FindSpeechJsPath()
    {
        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "StoryTime.Web", "wwwroot", "speech.js")),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "src", "StoryTime.Web", "wwwroot", "speech.js")),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "src", "StoryTime.Web", "wwwroot", "speech.js")),
        };
        var path = candidates.FirstOrDefault(File.Exists);
        path.Should().NotBeNull($"speech.js not found. Tried: {string.Join(" | ", candidates)}");
        return path!;
    }

    private sealed class HarnessServer(string html) : IDisposable
    {
        private readonly HttpListener _listener = new();
        private CancellationTokenSource? _cts;
        private Task? _loop;

        public string Url { get; private set; } = "";

        public void Start()
        {
            for (var i = 0; i < 12; i++)
            {
                var port = 18000 + Random.Shared.Next(0, 2000);
                var prefix = $"http://127.0.0.1:{port}/";
                try
                {
                    _listener.Prefixes.Clear();
                    _listener.Prefixes.Add(prefix);
                    _listener.Start();
                    Url = prefix;
                    break;
                }
                catch (HttpListenerException)
                {
                    // port busy
                }
            }

            _listener.IsListening.Should().BeTrue("harness HTTP listener must start on 127.0.0.1");
            _cts = new CancellationTokenSource();
            var bytes = Encoding.UTF8.GetBytes(html);
            _loop = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try { ctx = await _listener.GetContextAsync(); }
                    catch when (_cts.IsCancellationRequested) { break; }
                    catch { break; }

                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes);
                    ctx.Response.Close();
                }
            });
        }

        public void Dispose()
        {
            _cts?.Cancel();
            try { _listener.Stop(); } catch { /* ignore */ }
            try { _listener.Close(); } catch { /* ignore */ }
        }
    }

    private sealed class EngineSession(IBrowser browser, IBrowserContext context, IPage page, HarnessServer server) : IAsyncDisposable
    {
        public IPage Page { get; } = page;

        public async ValueTask DisposeAsync()
        {
            await context.CloseAsync();
            await browser.CloseAsync();
            server.Dispose();
        }
    }

    private sealed class ProbeResult
    {
        public bool Ok { get; set; }
        public string? Error { get; set; }
        public string? Name { get; set; }
        public bool HasAudio { get; set; }
        public string? Mime { get; set; }
        public bool Cancelled { get; set; }
        public bool SpeechRecUsed { get; set; }
        public int ElapsedMs { get; set; }
        public bool Unauthorized { get; set; }
        public int Gum { get; set; }
        public bool SourceAfterResume { get; set; }
        public int Fetches { get; set; }
        public bool AudioNull { get; set; }
    }
}