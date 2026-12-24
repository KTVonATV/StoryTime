// For #158 (item 1 and 2), #169. Finish card ("Nothing to keep yet": Discard / Save what we have).
// 1. Save is a Blazor circuit event, so while the browser is offline a tap never reaches the
//    server and nothing changes. Show "You're offline — your story is not saved yet" in the card
//    when the browser reports offline, when the reconnect dialog is up, or when Save is tapped
//    while either is true. Hide it again when the connection is back.
//    #169: while offline Save is really disabled (disabled + aria-disabled, dimmed), so a tap made while
//    offline does nothing and is not queued; when the connection returns Save is enabled again and the
//    card shows "You're back online." for a few seconds, so the user saves deliberately.
//    #169: the card's explanatory line is hidden while the note / cue shows and returns after the cue, which
//    changes the card's height; the chat above is kept pinned to its newest bubble across those changes.
// 2. Scroll the card into view when it appears (called from Interview.razor), clear of the sticky header and bottom nav.
(function () {
  const BACK_ONLINE_MS = 4000;
  const card = () => document.getElementById("finish-card");
  const circuitDown = () => {
    const m = document.getElementById("components-reconnect-modal");
    return !!m && (m.open || /(^|\s)components-reconnect-(show|retrying|failed|paused|resume-failed)(\s|$)/.test(m.className));
  };
  const isOffline = () => navigator.onLine === false || circuitDown();

  let wasOffline = false;
  let backOnlineTimer = 0;

  // Run a change that can resize the card (and so the chat above it). If the chat was scrolled to its
  // newest bubble, keep it there afterwards. A user who scrolled up to reread is left alone. The jump is
  // instant on purpose (behavior "auto"), so prefers-reduced-motion is respected and a smooth-scroll
  // style on the chat cannot leave the last bubble cut while it animates.
  function keepChatPinned(change) {
    const chat = document.getElementById("interview-chat");
    const atBottom = !!chat && chat.scrollHeight - chat.scrollTop - chat.clientHeight < 40;
    change();
    if (atBottom) chat.scrollTo({ top: chat.scrollHeight, behavior: "auto" });
  }

  function clearBackOnline() {
    if (backOnlineTimer) { clearTimeout(backOnlineTimer); backOnlineTimer = 0; }
    if (document.body.classList.contains("storytime-back-online")) {
      keepChatPinned(() => document.body.classList.remove("storytime-back-online"));
    }
  }

  function showBackOnline() {
    clearBackOnline();
    keepChatPinned(() => document.body.classList.add("storytime-back-online"));
    backOnlineTimer = setTimeout(clearBackOnline, BACK_ONLINE_MS);
  }

  // Visibility is driven by classes on <body> (Blazor does not manage them), so a Blazor re-render of the
  // card cannot reset it the way it would reset an attribute on the note itself.
  function refresh() {
    const off = isOffline();
    const c = card();
    // Hiding the card's line (the note takes its place) changes its height: keep the chat pinned.
    if (document.body.classList.contains("storytime-offline") !== off) {
      keepChatPinned(() => document.body.classList.toggle("storytime-offline", off));
    }
    if (off) {
      clearBackOnline();
    } else if (wasOffline && c) {
      showBackOnline(); // the connection returned while the card is open
    } else if (!c) {
      clearBackOnline();
    }
    wasOffline = off;
    syncSave();
  }

  // Save is a Blazor circuit event: offline the tap cannot reach the server, so it is really disabled
  // (not queued, not replayed). Blazor owns `disabled` while a save is in flight (data-busy marks that),
  // so it is only released here when Blazor is not holding it.
  function syncSave() {
    const c = card();
    const save = c ? c.querySelector(".finish-card-save") : null;
    if (!save) return;
    const off = isOffline();
    const busy = save.hasAttribute("data-busy");
    if (off) {
      if (save.getAttribute("aria-disabled") !== "true") save.setAttribute("aria-disabled", "true");
      if (!save.disabled) save.disabled = true;
    } else {
      if (save.hasAttribute("aria-disabled")) save.removeAttribute("aria-disabled");
      if (save.disabled && !busy) save.disabled = false;
    }
  }

  window.addEventListener("offline", refresh);
  window.addEventListener("online", refresh);

  // The reconnect dialog gets its state classes / open attribute from Blazor; watch both.
  const modal = document.getElementById("components-reconnect-modal");
  if (modal && window.MutationObserver) {
    new MutationObserver(refresh).observe(modal, { attributes: true, attributeFilter: ["class", "open"] });
  }

  // Save tapped while offline: the event is swallowed by the dead circuit, so show the note here.
  document.addEventListener("click", (e) => {
    const btn = e.target && e.target.closest ? e.target.closest(".finish-card-save") : null;
    if (!btn) return;
    if (isOffline()) refresh();
  }, true);

  // The card is rendered later by Blazor: check when it appears.
  if (window.MutationObserver) {
    new MutationObserver(() => { if (card()) refresh(); else if (document.body.classList.contains("storytime-back-online")) clearBackOnline(); })
      .observe(document.documentElement, { childList: true, subtree: true });
    // Blazor re-applies `disabled` when a save finishes; if that happens while offline, disable Save again.
    new MutationObserver(syncSave)
      .observe(document.documentElement, { attributes: true, subtree: true, attributeFilter: ["disabled", "data-busy"] });
  }

  // Follow-up to #170 (QA note 13361): the card has to clear BOTH the sticky site header and the fixed bottom nav on
  // phones. A plain scrollIntoView({block: "nearest"}) only knows the viewport edges, so when the card came from
  // below its buttons landed under the bottom nav ("Save what we have" 12-53% visible), and from above its
  // heading landed under the header. Measure the real edges instead. On desktop there is no top bar and no bottom
  // nav (the rail is a sidebar), so the edges are the viewport and the behaviour is the same as before.
  function chromeEdges() {
    const phone = !!window.matchMedia && window.matchMedia("(max-width: 900px)").matches;
    const hdr = phone ? document.querySelector(".rail") : null;
    const hs = hdr ? getComputedStyle(hdr) : null;
    const bar = !!hs && (hs.position === "sticky" || hs.position === "fixed") && hs.display !== "none";
    const top = bar ? Math.max(0, hdr.getBoundingClientRect().bottom) : 0;
    const nav = document.querySelector(".mobile-bottom-nav");
    const navShown = !!nav && getComputedStyle(nav).display !== "none" && nav.getBoundingClientRect().height > 0;
    const bottom = navShown ? Math.min(window.innerHeight, nav.getBoundingClientRect().top) : window.innerHeight;
    return { top, bottom };
  }

  window.storytimeScrollFinishCardIntoView = () => {
    const c = card();
    if (!c) return;
    const reduce = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const edges = chromeEdges();
    const r = c.getBoundingClientRect();
    if (r.top >= edges.top && r.bottom <= edges.bottom) return;
    // A few px of air where there is room (scrolls are rounded to whole pixels).
    const gap = Math.max(0, Math.min(8, Math.floor((edges.bottom - edges.top - r.height) / 2)));
    let dy;
    if (r.height > edges.bottom - edges.top - 2 * gap || r.bottom > edges.bottom - gap) {
      // Coming from below, or the card is taller than the space: line its bottom (the buttons) up just above the nav.
      dy = Math.ceil(r.bottom - (edges.bottom - gap));
    } else {
      // Coming from above the viewport (or tucked under the header): bring its top just below the header.
      dy = Math.floor(r.top - (edges.top + gap));
    }
    if (dy !== 0) window.scrollBy({ top: dy, left: 0, behavior: reduce ? "auto" : "smooth" });
  };
})();
