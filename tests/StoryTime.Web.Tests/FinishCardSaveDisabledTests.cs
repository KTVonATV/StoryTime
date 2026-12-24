using System.Net;
using System.Reflection;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #169 (Chief of Staff's product call): Save on the finish card is really disabled while the device is offline
/// and enabled again online, so a tap made offline does nothing and is not queued.
/// Offline is a browser state (the Blazor circuit is down), so finish-card.js owns it and drives `disabled` on the
/// button that Blazor renders. These tests cover both halves: the bUnit part renders the real card and checks the
/// markup contract the script relies on (enabled when idle; disabled and marked data-busy while a save is in flight,
/// so the script never releases Blazor's own disabled), and the script part runs the real finish-card.js in Node
/// against a small fake DOM with offline / online events (skipped when `node` is not installed, as on the CI sdk image).
/// </summary>
public class FinishCardSaveDisabledTests : BunitContext
{
    public FinishCardSaveDisabledTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(new NotFoundHandler()) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
    }

    sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    static void Set(Interview page, string field, object? value) =>
        typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, value);

    IRenderedComponent<Interview> RenderCard(bool busy)
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        Apply(cut, p => { Set(p, "inGate", true); Set(p, "showTypeReply", true); Set(p, "showDiscardCard", true); Set(p, "busyComplete", busy); });
        return cut;
    }

    static void Apply(IRenderedComponent<Interview> cut, Action<Interview> state) =>
        cut.InvokeAsync(() =>
        {
            state(cut.Instance);
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();

    [Fact]
    public void Save_is_enabled_when_idle_and_disabled_and_marked_busy_only_while_a_save_runs_then_enabled_again()
    {
        var cut = RenderCard(busy: false);
        var save = cut.Find(".finish-card-save");
        save.HasAttribute("disabled").Should().BeFalse("online and idle, Save works");
        save.HasAttribute("data-busy").Should().BeFalse();
        save.TextContent.Trim().Should().Be("Save what we have");

        Apply(cut, p => Set(p, "busyComplete", true));
        save = cut.Find(".finish-card-save");
        save.HasAttribute("disabled").Should().BeTrue();
        save.GetAttribute("data-busy").Should().Be("true", "finish-card.js must not release Blazor's own disabled");
        save.TextContent.Trim().Should().Be("Saving…");

        Apply(cut, p => Set(p, "busyComplete", false));
        save = cut.Find(".finish-card-save");
        save.HasAttribute("disabled").Should().BeFalse("re-enabled once the save is over");
        save.HasAttribute("data-busy").Should().BeFalse();
    }

    [Fact]
    public void The_card_renders_save_without_aria_disabled_so_only_the_offline_script_sets_it()
    {
        var cut = RenderCard(busy: false);
        cut.Find(".finish-card-save").HasAttribute("aria-disabled").Should().BeFalse();
        cut.Find("#finish-card .finish-card-offline").TextContent.Should().Contain("You're offline — your story is not saved yet.");
    }

    // ---- the real finish-card.js against a fake DOM ------------------------------------------------------------

    static string? NodePath()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in new[] { "node", "node.exe" })
            {
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    [Fact]
    public async Task Script_disables_save_offline_enables_it_online_shows_the_cue_and_keeps_blazors_busy_disabled()
    {
        var node = NodePath();
        if (node is null) return; // no Node on this runner (the CI sdk image): the source checks and bUnit tests above still run.

        var script = Path.Combine(Path.GetTempPath(), $"finish-card-harness-{Guid.NewGuid():N}.js");
        File.WriteAllText(script, Harness(File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "finish-card.js"))));
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(node, $"\"{script}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var stdoutTask = p.StandardOutput.ReadToEndAsync();
            var stderrTask = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await p.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException("finish-card-harness.js did not exit within 30s");
            }
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            p.ExitCode.Should().Be(0, stdout + stderr);
            stdout.Should().Contain("checks=ok");
        }
        finally
        {
            if (File.Exists(script)) File.Delete(script);
        }
    }

    static string Harness(string finishCardJs) => """
const assert = require("node:assert");
const listeners = {};
const mkClassList = () => { const s = new Set(); return {
  add: (c) => s.add(c), remove: (c) => s.delete(c), contains: (c) => s.has(c),
  toggle: (c, f) => { const on = f === undefined ? !s.has(c) : f; on ? s.add(c) : s.delete(c); return on; } }; };
const attrs = () => { const m = new Map(); return { has: (k) => m.has(k), get: (k) => m.has(k) ? m.get(k) : null, set: (k, v) => m.set(k, String(v)), del: (k) => m.delete(k) }; };
const save = { _a: attrs(), _d: false, className: "btn finish-card-save",
  get disabled() { return this._d; }, set disabled(v) { this._d = !!v; },
  hasAttribute(k) { return this._a.has(k); }, getAttribute(k) { return this._a.get(k); },
  setAttribute(k, v) { this._a.set(k, v); }, removeAttribute(k) { this._a.del(k); } };
const chat = { scrollHeight: 1000, scrollTop: 600, clientHeight: 400, scrolls: [],
  scrollTo(o) { this.scrolls.push(o); this.scrollTop = o.top; } };
const cardEl = { querySelector: (s) => (s === ".finish-card-save" ? save : null), scrollIntoView() {} };
const body = { classList: mkClassList() };
const timers = [];
global.setTimeout = (fn, ms) => { timers.push({ fn, ms }); return timers.length; };
global.clearTimeout = (id) => { if (timers[id - 1]) timers[id - 1].fn = null; };
Object.defineProperty(globalThis, "navigator", { value: { onLine: true }, configurable: true, writable: true });
global.window = { addEventListener: (t, f) => { listeners[t] = f; }, matchMedia: () => ({ matches: false }) };
global.document = {
  body, documentElement: {},
  getElementById: (id) => id === "finish-card" ? cardEl : id === "interview-chat" ? chat : null,
  addEventListener() {},
};
%SCRIPT%
const fire = (t) => listeners[t]();
const flushTimers = () => { for (const t of timers.splice(0)) if (t.fn) t.fn(); };

// online, idle
fire("online");
assert.strictEqual(save.disabled, false); assert.strictEqual(save.hasAttribute("aria-disabled"), false);

// offline: Save is really disabled, aria-disabled agrees, the note's body class is set
navigator.onLine = false; fire("offline");
assert.strictEqual(save.disabled, true, "disabled offline");
assert.strictEqual(save.getAttribute("aria-disabled"), "true");
assert.ok(body.classList.contains("storytime-offline"));

// back online: re-enabled, cue shows, then clears after 4 s and the chat stays pinned to the bottom
chat.scrollTop = chat.scrollHeight - chat.clientHeight; chat.scrolls.length = 0;
navigator.onLine = true; fire("online");
assert.strictEqual(save.disabled, false, "re-enabled online");
assert.strictEqual(save.hasAttribute("aria-disabled"), false);
assert.ok(body.classList.contains("storytime-back-online"));
assert.ok(!body.classList.contains("storytime-offline"));
const cueTimer = timers.find((t) => t.fn && t.ms === 4000); assert.ok(cueTimer, "4 s cue timer");
chat.scrolls.length = 0;
flushTimers();
assert.ok(!body.classList.contains("storytime-back-online"));
assert.ok(chat.scrolls.length >= 1 && chat.scrolls.every((s) => s.behavior === "auto" && s.top === chat.scrollHeight), "pinned instantly when the line returns");

// a user who scrolled up is left alone
chat.scrollTop = 100; chat.scrolls.length = 0;
navigator.onLine = false; fire("offline"); navigator.onLine = true; fire("online"); flushTimers();
assert.strictEqual(chat.scrolls.length, 0, "no pin when the chat was not at the bottom"); assert.strictEqual(chat.scrollTop, 100);

// a save in flight (Blazor's disabled + data-busy) is not released by going online
navigator.onLine = false; fire("offline");
save.setAttribute("data-busy", "true"); save.disabled = true;
navigator.onLine = true; fire("online");
assert.strictEqual(save.disabled, true, "Blazor's busy disabled is kept");
save.removeAttribute("data-busy"); save.disabled = false; // Blazor finishes the save
navigator.onLine = false; fire("offline");
assert.strictEqual(save.disabled, true);
console.log("checks=ok");
""".Replace("%SCRIPT%", finishCardJs);
}
