// #27: typed interview — keep HUD + Type a reply / Send on-screen above the fixed bottom
// nav on phones (dock scrolled under the sticky header).
// Return codes (mirrored by TypedComposerReveal.cs):
//   -1 composer not rendered; 0 wide viewport (caller keeps its normal chat scroll);
//    1 phone: dock revealed; 2 skipped: this is a follow-up turn and the user has scrolled
//    away to reread, so do not pull the page back.
// afterTurn=false (composer first appears) always reveals. afterTurn=true only acts when the
// user was already near the bottom of the page or the composer is in view.
(function () {
    let followingBottom = true;
    // The composer counts as "in view" only when Send, its last control, is fully on screen
    // above the bottom nav. A sliver of the label at the bottom edge (user scrolled up to
    // reread) does not count (#27 QA 12-09).
    function composerInView() {
        const c = document.getElementById("interview-type-composer");
        if (!c) return false;
        const send = c.querySelector('button[type="submit"]') || c;
        const r = send.getBoundingClientRect();
        return r.top >= 0 && r.bottom <= navLimit();
    }
    function nearBottom() {
        const doc = document.documentElement;
        return doc.scrollHeight - (window.scrollY + window.innerHeight) < 240;
    }
    // Scrolls made by this script are not the user leaving the bottom.
    let programmaticUntil = 0;
    let lastScrollY = window.scrollY;
    function markProgrammatic() { programmaticUntil = performance.now() + 250; }
    function scrollByProgrammatic(dy) { markProgrammatic(); window.scrollBy(0, dy); }
    // Measured on scroll only, i.e. before the next turn's bubbles grow the page.
    window.addEventListener("scroll", () => {
        if (performance.now() < programmaticUntil) { lastScrollY = window.scrollY; return; }
        const movedUp = window.scrollY < lastScrollY - 2;
        lastScrollY = window.scrollY;
        // Scrolling up away from the bottom means the user is rereading, even if Send is still
        // on screen (landscape puts the composer beside the HUD).
        followingBottom = movedUp && !nearBottom() ? false : (nearBottom() || composerInView());
        // The user moved the page (scrollbar drag, keyboard, anchor…): stop auto-following.
        if (!followingBottom && settleStop) settleStop();
    }, { passive: true });

    const GAP = 8;
    function isPhone() {
        return !!window.matchMedia && window.matchMedia("(max-width: 900px)").matches;
    }
    function navLimit() {
        const nav = document.querySelector(".mobile-bottom-nav");
        return nav && getComputedStyle(nav).display !== "none" ? nav.getBoundingClientRect().top : window.innerHeight;
    }
    // Scroll down just enough that the whole composer (label, textarea, Send) ends above the
    // fixed bottom nav. The nav's rect already includes its safe-area padding.
    function liftComposerAboveNav(composer) {
        const overflow = composer.getBoundingClientRect().bottom - (navLimit() - GAP);
        if (overflow > 0) scrollByProgrammatic(overflow);
    }

    // Content can still change after a reveal: the transcript grows when the user's turn and
    // Aria's reply render, photos/fonts/async panels load, the on-screen keyboard opens. Watch
    // layout while the user is following the conversation and lift the composer again whenever
    // it slips under the bottom nav. The watch stops when the user scrolls by hand
    // (wheel/touch) or the viewport is no longer a phone. It runs after follow-up turns too
    // (#27 QA 12-09: after a typed turn the composer ended up under the nav).
    let settleStop = null;
    function watchSettling(composer) {
        if (settleStop) settleStop();
        let stopped = false;
        const onUserScroll = () => stop();
        const recheck = () => {
            if (stopped) return;
            if (!composer.isConnected || !isPhone()) return stop();
            liftComposerAboveNav(composer);
        };
        const ro = typeof ResizeObserver === "function" ? new ResizeObserver(recheck) : null;
        function stop() {
            if (stopped) return;
            stopped = true;
            if (ro) ro.disconnect();
            window.removeEventListener("wheel", onUserScroll);
            window.removeEventListener("touchmove", onUserScroll);
            if (window.visualViewport) window.visualViewport.removeEventListener("resize", recheck);
            if (settleStop === stop) settleStop = null;
        }
        if (ro) {
            ro.observe(document.body);
            const dock = document.getElementById("interview-dock");
            if (dock) ro.observe(dock);
            const chat = document.getElementById("interview-chat");
            if (chat) ro.observe(chat);
        }
        if (window.visualViewport) window.visualViewport.addEventListener("resize", recheck);
        window.addEventListener("wheel", onUserScroll, { passive: true });
        window.addEventListener("touchmove", onUserScroll, { passive: true });
        [150, 400, 900, 1800, 3000].forEach((ms) => setTimeout(recheck, ms));
        settleStop = stop;
    }

    // #27 round 4: on typed phones the layout pins the composer above the bottom nav and the
    // chat is the only scroller, so the page is never moved. Keep the chat stuck to its newest
    // bubble unless the user scrolled the chat up to reread.
    let chatFollow = true;
    let chatTracked = null;
    function typedPhoneLayout() {
        return isPhone() && !!document.querySelector(".interview-live--typed");
    }
    // For #156: the same chat-follow also applies to the desktop typed layout, where the transcript
    // is a bounded (about 288px) scroll box inside a scrolling page. There it stayed at scrollTop 0
    // after the second typed turn, so the newest reply was hidden. Only the chat box is scrolled
    // here; the page keeps its own scroll handling (see storytimeRevealTypedComposer).
    function typedChatLayout() {
        return !!document.querySelector(".interview-live--typed");
    }
    // For #163 / #177: the voice transcript (#interview-chat) is a bounded scroll box at every width: about
    // 288px on desktop (#163) and a shorter box on phones (<= 900px, portrait and landscape, #177). Nothing
    // followed it, so turns piled up below the visible part of the box (after turn 1 the newest bubble was 0%
    // visible; storytimeScrollToId only moves the page to the box, never inside it). The chat box must be
    // inside a voice (non-typed) interview session. Only the box is scrolled, never the page.
    function voiceChatLayout() {
        return !!document.querySelector(".interview-live:not(.interview-live--typed) #interview-chat");
    }
    // Where the chat box itself is kept stuck to its newest bubble: typed at any width (#156) and
    // voice at any width (#163 desktop, #177 phones). Both use the same chatFollow rule: stop when the
    // user scrolls the box up, resume when they return to the bottom.
    function chatFollowLayout() {
        return typedChatLayout() || voiceChatLayout();
    }
    // Last chat height we stuck at / measured. A scroll event that arrives together with a
    // height change (the mic error showing or clearing, the on-screen keyboard) is the layout
    // resizing the chat, not the user scrolling up, so it must not turn following off (#27 r5).
    let chatHeightSeen = 0;
    function trackChat(chat) {
        if (chatTracked === chat) return;
        chatTracked = chat;
        chatHeightSeen = chat.clientHeight;
        chat.addEventListener("scroll", () => {
            if (chat.clientHeight !== chatHeightSeen) {
                // Reviewer note 12922: remember the new height before returning, otherwise every
                // later user scroll (including back to the bottom) was ignored.
                chatHeightSeen = chat.clientHeight;
                return;
            }
            // No need to tell our own scrolls apart: sticking lands at the bottom, which
            // keeps following on. Only the user scrolling up turns following off.
            // For #164: the smooth scroll started by "New reply" passes through positions that are not at
            // the bottom yet; those must not turn following off again. A wheel or touch cancels the guard.
            if (performance.now() < pillScrollUntil && chat.scrollHeight - chat.scrollTop - chat.clientHeight >= 40) return;
            chatFollow = chat.scrollHeight - chat.scrollTop - chat.clientHeight < 40;
            if (chatFollow) hideNewReplyPill();
        }, { passive: true });
        const cancelPillScroll = () => { pillScrollUntil = 0; };
        chat.addEventListener("wheel", cancelPillScroll, { passive: true });
        chat.addEventListener("touchstart", cancelPillScroll, { passive: true });
        chat.addEventListener("keydown", cancelPillScroll);
    }
    function stickChatToBottom(chat) {
        chat.scrollTop = chat.scrollHeight;
        chatHeightSeen = chat.clientHeight;
    }

    // For #164 (follow-up to #156/#163): on desktop the transcript box stops following when the user scrolls
    // it up to reread (by design). A reply that then arrives below the fold used to give no sign at all, and
    // the page itself was scrolled to the chat box. Now a "New reply" pill (#interview-new-reply, markup in
    // Interview.razor, shown only on desktop widths by app.css) appears over the bottom of the box. It is
    // shown only when Aria's reply arrives while following is paused; activating it scrolls the box (never
    // the page) to the newest bubble and turns following back on. Scrolling back to the bottom by hand,
    // a new transcript box, or a shorter transcript dismisses it too. Phones (<= 900px) are not touched.
    let assistantSeen = 0;
    let pillScrollUntil = 0;
    function newReplyPill() { return document.getElementById("interview-new-reply"); }
    function hideNewReplyPill() {
        const pill = newReplyPill();
        if (pill && !pill.hidden) pill.hidden = true;
    }
    function countAssistant(chat) { return chat.querySelectorAll(":scope > .bubble.assistant").length; }
    // Called whenever the transcript grew or resized. Returns nothing; only toggles the pill.
    // Follow-up to #164 (QA note 13583): the interview is over once the "Interview complete" notice (closing at the
    // question limit) or the "Nothing to keep yet" finish card is on the page. The transcript box stays in both, so
    // the pill is cleared here as well as not being rendered by Interview.razor. A saved story replaces the whole
    // live stage, so the pill leaves with it.
    function newReplyPillEnded() {
        return !!document.querySelector(".interview-complete-notice, #finish-card, .interview-stage .story-saved-card");
    }
    function syncNewReplyPill(chat) {
        const pill = newReplyPill();
        if (!pill) return;
        if (newReplyPillEnded()) { assistantSeen = countAssistant(chat); hideNewReplyPill(); return; }
        const n = countAssistant(chat);
        const seen = assistantSeen;
        assistantSeen = n;
        const atBottom = chat.scrollHeight - chat.scrollTop - chat.clientHeight < 40;
        // Not paused (following, near the bottom, or not a desktop box): nothing to announce.
        if (chatFollow || atBottom || isPhone() || !chatFollowLayout()) { hideNewReplyPill(); return; }
        // A shorter transcript means a new session reused the box: start over.
        if (n < seen) { hideNewReplyPill(); return; }
        if (n > seen) pill.hidden = false;
    }
    // True while a desktop user is reading earlier messages (following paused): the page must not be
    // pulled to the transcript or the composer when a reply arrives (QA on #156).
    window.storytimeChatReadingEarlier = () => {
        const chat = document.getElementById("interview-chat");
        return !!chat && !isPhone() && chatFollowLayout() && !chatFollow
            && chat.scrollHeight - chat.scrollTop - chat.clientHeight >= 40;
    };
    // For #179 (QA on #165/#178): on a desktop typed interview whose composer (Send, its last control) is already
    // fully on screen, nothing needs to bring the transcript or the composer into view. The page used to be scrolled
    // to the top of the transcript box after every reply (scrollY 409 elder ON, 205-279 elder OFF at 1280x800), which
    // pushed the title row and "I'm done / Save for later" off the top. Phones (<= 900px, handled by the reveal),
    // desktop voice (no typed composer) and a composer that is really below the fold (stacked < 1024px, short
    // viewports) are not "in view" here, so they keep their scroll.
    window.storytimeDesktopComposerInView = () => !isPhone() && typedChatLayout() && composerInView();
    function showLatestFromPill() {
        const chat = document.getElementById("interview-chat");
        hideNewReplyPill();
        if (newReplyPillEnded()) return;
        if (!chat) return;
        chatFollow = true;
        assistantSeen = countAssistant(chat);
        const reduce = !!window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
        if (reduce || typeof chat.scrollTo !== "function") {
            stickChatToBottom(chat);
        } else {
            pillScrollUntil = performance.now() + 900;
            chat.scrollTo({ top: chat.scrollHeight, behavior: "smooth" });
        }
        // Reading is done: put the cursor in the reply box (without moving the page) so typing can start.
        const box = document.querySelector("#interview-type-composer textarea");
        if (box && !box.disabled) { try { box.focus({ preventScroll: true }); } catch { /* ignore */ } }
    }
    document.addEventListener("click", (e) => {
        const t = e.target;
        if (t && t.closest && t.closest("#interview-new-reply button")) showLatestFromPill();
    });

    // Blazor adds bubbles after the reveal call (and may re-render later), so also follow
    // content growth inside the chat while the user is following the conversation.
    let chatMutations = null;
    let chatResizes = null;
    function observeChatGrowth(chat) {
        if (typeof MutationObserver === "function" && !chatMutations) {
            chatMutations = new MutationObserver(() => {
                const c = document.getElementById("interview-chat");
                if (c && chatFollow && chatFollowLayout()) stickChatToBottom(c);
                if (c) syncNewReplyPill(c);
            });
        }
        if (chatMutations) {
            chatMutations.disconnect();
            chatMutations.observe(chat, { childList: true, subtree: true, characterData: true });
        }
        if (typeof ResizeObserver === "function") {
            if (chatResizes) chatResizes.disconnect();
            chatResizes = new ResizeObserver(() => {
                const c = document.getElementById("interview-chat");
                if (c && chatFollow && chatFollowLayout()) stickChatToBottom(c);
                if (c) syncNewReplyPill(c);
            });
            for (const b of chat.children) chatResizes.observe(b);
            // The chat box itself also resizes when blocks above it appear or go (mic error,
            // photo panel) or the keyboard opens: keep the newest reply in view (#27 r5).
            chatResizes.observe(chat);
        }
    }

    // Start following as soon as the typed phone layout exists, even if Blazor never calls the
    // reveal (e.g. it was rendered before this script ran).
    function ensureChatObserver() {
        const chat = document.getElementById("interview-chat");
        if (!chat || !chatFollowLayout()) return;
        trackChat(chat);
        if (chat.dataset.typedFollowObserved === "1") return;
        chat.dataset.typedFollowObserved = "1";
        // A transcript box seen for the first time starts at its newest bubble (#163): a scroll-up
        // left over from an earlier box must not stop the new one from following.
        chatFollow = true;
        assistantSeen = countAssistant(chat);
        hideNewReplyPill();
        observeChatGrowth(chat);
        if (chatFollow) stickChatToBottom(chat);
    }
    if (typeof MutationObserver === "function") {
        new MutationObserver(() => {
            ensureChatObserver();
            // Follow-up to #164 (QA note 13583): clear the pill as soon as the closing notice or the finish card
            // appears, or when the pill has no transcript box any more; and never leave it visible without its box.
            const pill = newReplyPill();
            if (!pill) return;
            const chat = document.getElementById("interview-chat");
            if (!chat || newReplyPillEnded()) hideNewReplyPill();
        }).observe(document.documentElement, { childList: true, subtree: true });
    }

    // For #180 (QA note 13625 on #179): at 1280x800 with elder mode on, "Type my answers" on the mic-check screen sits
    // below the fold, so the user scrolls the page down to tap it (scrollY 254). Switching to typed mode then kept that
    // scroll, and the "Aria · Seed interview" title row was cut off at the top (stage top -29.9) for the whole session.
    // When the typed composer first appears on the desktop two-column layout (>= 1024px) and the stage top together with
    // Send would fit on screen from the top of the page, put the page back at the top. Only the first reveal acts
    // (afterTurn=false); phones, stacked widths (< 1024px) and a stage that does not fit from the top keep their scroll.
    function desktopTypedStageFitsFromTop(composer) {
        if (!window.matchMedia || !window.matchMedia("(min-width: 1024px)").matches) return false;
        const stage = composer.closest(".interview-stage");
        if (!stage) return false;
        const send = composer.querySelector('button[type="submit"]') || composer;
        const y = window.scrollY;
        const stageTopAtTop = stage.getBoundingClientRect().top + y;
        const sendBottomAtTop = send.getBoundingClientRect().bottom + y;
        return stageTopAtTop >= 0 && sendBottomAtTop <= window.innerHeight - GAP;
    }
    function resetDesktopTypedEntryScroll(composer) {
        if (!(window.scrollY > 0) || !typedChatLayout()) return;
        if (!desktopTypedStageFitsFromTop(composer)) return;
        markProgrammatic();
        window.scrollTo({ top: 0, left: 0, behavior: "auto" });
        followingBottom = true;
    }
    window.storytimeRevealTypedComposer = (afterTurn) => {
        const composer = document.getElementById("interview-type-composer");
        if (!composer) return -1;
        if (!afterTurn) resetDesktopTypedEntryScroll(composer);
        if (typedPhoneLayout()) {
            const chat = document.getElementById("interview-chat");
            if (settleStop) settleStop();
            if (chat) {
                trackChat(chat);
                observeChatGrowth(chat);
                if (!afterTurn) chatFollow = true;
                if (chatFollow) stickChatToBottom(chat);
            }
            return 1;
        }
        if (typedChatLayout()) {
            // For #156 (desktop typed layout; the phone branch above already returned): follow the
            // newest bubble inside the transcript box unless the user scrolled it up to reread.
            // The first reveal (composer just appeared) always follows; later turns follow only
            // while chatFollow is on (the chat's own scroll handler turns it off when the user
            // scrolls up and back on when they return to the bottom). The page is not touched.
            const deskChat = document.getElementById("interview-chat");
            if (deskChat) {
                trackChat(deskChat);
                observeChatGrowth(deskChat);
                if (!afterTurn) chatFollow = true;
                if (chatFollow) stickChatToBottom(deskChat);
            }
            // For #164: the user scrolled the transcript up to reread (following is paused): leave the
            // page where it is (no scroll to the chat or the composer). The "New reply" pill tells them.
            if (afterTurn && !isPhone() && window.storytimeChatReadingEarlier()) return 2;
        }
        if (afterTurn && !followingBottom && !composerInView()) {
            // The user scrolled up to reread: stop following so later layout changes don't pull them down.
            if (settleStop) settleStop();
            return 2;
        }
        // Follow-up turn while the user had scrolled up, but Send is still fully visible: leave
        // the page and the follow state alone (no gap nudge, no watch).
        const keepUserScroll = afterTurn && !followingBottom;
        if (keepUserScroll) return isPhone() ? 1 : 0;
        followingBottom = true;
        if (!isPhone()) return 0;
        const chat = document.getElementById("interview-chat");
        if (chat) chat.scrollTop = chat.scrollHeight;
        const dock = document.getElementById("interview-dock") || composer;
        // Only move the page when the composer is actually under the bottom nav. If it is
        // already fully above the nav (e.g. landscape, where it sits beside the HUD), leave the
        // scroll position alone so a user who scrolled up is not moved (#27 QA 12-09).
        if (composer.getBoundingClientRect().bottom > navLimit() - GAP) {
            markProgrammatic();
            dock.scrollIntoView({ behavior: "auto", block: "start" });
            // Short phones: if Send still sits under the fixed bottom nav, nudge it up.
            liftComposerAboveNav(composer);
        }
        // Keep watching after every reveal (first load and follow-up turns) so later growth
        // cannot push the composer back under the nav. A user who scrolled up never gets here
        // (returns 2 above), and a manual scroll stops the watch.
        watchSettling(composer);
        return 1;
    };
})();

window.storytimeScrollToId = (id) => {
    // For #164: the same rule for desktop voice (#163): do not move the page while the user rereads the transcript.
    if (id === "interview-chat" && window.storytimeChatReadingEarlier && window.storytimeChatReadingEarlier()) return;
    // For #179: a desktop typed composer that is already fully visible needs no page scroll after a reply.
    if (id === "interview-chat" && window.storytimeDesktopComposerInView && window.storytimeDesktopComposerInView()) return;
    document.getElementById(id)?.scrollIntoView({ behavior: "smooth", block: "start" });
};

// For #170 (QA on #161/!110): the voice view is a page-scrolled column, and the page keeps the scroll offset
// it had in portrait when the phone is rotated to landscape, so the photo could land mostly off screen
// (27-94% visible). When the viewport turns landscape (short and narrow) and the photo is not fully on screen,
// bring it fully into view once, only when the viewport turns from portrait to landscape. Not on every resize,
// not when a portrait phone only gets shorter, and not in the typed layout (it has its own photo rules).
(function () {
    if (!window.matchMedia) return;
    // Review note 13301: (max-height: 500px) is also true for a portrait phone whose height shrinks (on-screen
    // keyboard), so require a real landscape orientation as well: landscape means width > height.
    const mq = window.matchMedia("(max-width: 900px) and (max-height: 500px) and (orientation: landscape)");
    const isLandscape = () => mq.matches && window.innerWidth > window.innerHeight;
    let wasLandscape = isLandscape();
    let timer = 0;
    // Follow-up to #170 (QA note 13361): the sticky site header covers the top of the viewport and the fixed bottom
    // nav the bottom, so "in view" means between the header's bottom edge and the nav's top edge. The photo and
    // its caption (the whole figure) must both clear them; scrollIntoView({block: "nearest"}) knew only the
    // viewport edges, so the top of the photo ended up under the header.
    function chromeEdges() {
        const hdr = document.querySelector(".rail");
        const hs = hdr ? getComputedStyle(hdr) : null;
        const hdrFixed = !!hs && (hs.position === "sticky" || hs.position === "fixed") && hs.display !== "none";
        const top = hdrFixed ? Math.max(0, hdr.getBoundingClientRect().bottom) : 0;
        // The fixed bottom nav covers the bottom of the viewport: the photo counts as visible only above it.
        const nav = document.querySelector(".mobile-bottom-nav");
        const navShown = !!nav && getComputedStyle(nav).display !== "none" && nav.getBoundingClientRect().height > 0;
        const bottom = navShown ? Math.min(window.innerHeight, nav.getBoundingClientRect().top) : window.innerHeight;
        return { top, bottom };
    }
    function showPhoto() {
        const fig = document.querySelector(".interview-live:not(.interview-live--typed) .interview-photo");
        if (!fig) return;
        const r = fig.getBoundingClientRect();
        const edges = chromeEdges();
        const headerBottom = edges.top;
        const navTop = edges.bottom;
        if (r.top >= headerBottom && r.bottom <= navTop) return;
        // Leave a few px of air where there is room: the browser rounds a scroll to whole pixels, so landing exactly
        // on the edge could leave the last row of the caption half a pixel under the nav.
        const gap = Math.max(0, Math.min(8, Math.floor((navTop - headerBottom - r.height) / 2)));
        let dy = 0;
        if (r.bottom > navTop - gap) dy = Math.ceil(r.bottom - (navTop - gap));
        if (r.top - dy < headerBottom + gap) dy = Math.floor(r.top - (headerBottom + gap));
        // The top edge wins if the figure is taller than the space (the CSS cap keeps it from being), so the
        // picture itself is never the part that is cut.
        window.scrollBy({ top: dy, left: 0, behavior: "auto" });
    }
    window.addEventListener("resize", () => {
        const now = isLandscape();
        const turned = now && !wasLandscape;
        wasLandscape = now;
        if (!turned) return;
        clearTimeout(timer);
        timer = setTimeout(showPhoto, 150); // let the layout settle first
    });
    window.storytimeShowVoicePhoto = showPhoto;
})();

window.storytimeDownloadText = (filename, text, mime) => {
  const blob = new Blob([text], { type: mime || "text/plain" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  a.click();
  URL.revokeObjectURL(url);
};

window.storytimeDownloadBytes = (filename, base64, mime) => {
  const binary = atob(base64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  const blob = new Blob([bytes], { type: mime || "application/octet-stream" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  a.click();
  URL.revokeObjectURL(url);
};

/** Downloads the whole account through /bff/export. Returns the HTTP status, or 0 if the download broke off. */
window.storytimeDownloadExport = async (filename, token) => {
  try {
    const res = await fetch("/bff/export", {
      method: "POST",
      headers: { Authorization: "Bearer " + token }
    });
    if (!res.ok) return res.status;
    const url = URL.createObjectURL(await res.blob());
    const a = document.createElement("a");
    a.href = url;
    a.download = filename;
    a.click();
    // A large file may still be saving when click() returns.
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    return res.status;
  } catch {
    return 0;
  }
};

/**
 * Persistent Web audio session — the same pattern used by voice-message PWAs
 * (WhatsApp Web, Telegram, Otter): one MediaStream, one HTMLAudioElement,
 * MediaRecorder for capture, Notification API for background prompts.
 *
 * Do not re-acquire the microphone or construct a new Audio() after the
 * user-gesture. iOS/Safari autoplay and getUserMedia both require that.
 */

/** Fetches an imported recording with the sign-in token. The caller revokes the returned blob URL. */
window.storytimeLoadRecording = async (path, token) => {
  try {
    const res = await fetch(path, { headers: { Authorization: "Bearer " + token } });
    if (!res.ok) return { status: res.status, url: null };
    return { status: res.status, url: URL.createObjectURL(await res.blob()) };
  } catch {
    return { status: 0, url: null };
  }
};

window.storytimeOpenHtmlDocument = (html) => {
  const blob = new Blob([html], { type: "text/html;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const win = window.open(url, "_blank", "noopener,noreferrer");
  if (!win) {
    URL.revokeObjectURL(url);
    throw new Error("Popup blocked");
  }
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
};

window.storytimeBindSpeechAliases = function storytimeBindSpeechAliases() {
  const api = window.storytimeSpeech;
  if (!api) return;
  window.storytimeSpeechSpeak = function (text, base64Audio, mime, options) {
    return api.speak(text, base64Audio, mime, options || {});
  };
  window.storytimeSpeechListen = function (options, levelRef) {
    return api.listen(options || {}, levelRef);
  };
  window.storytimeSpeechStopAll = function () {
    return api.stopAll();
  };
  window.storytimeSpeechCancelListen = function () {
    return api.cancelListen();
  };
  window.storytimeSpeechEndListen = function () {
    return api.endListen ? api.endListen() : api.cancelListen();
  };
  window.storytimeSpeechUnlock = function () {
    return api.unlock ? api.unlock() : true;
  };
  window.storytimeSpeechIdle = function () {
    return api.idle ? api.idle() : api.stopAll();
  };
  window.storytimeSpeechReady = function () {
    return !!(api && typeof api.speak === "function" && typeof api.listen === "function");
  };
  window.storytimeSpeechIsMicLive = function () {
    return !!(api && typeof api.isMicLive === "function" && api.isMicLive());
  };
  window.storytimeSpeechMicLost = function () {
    const api = window.storytimeSpeech;
    return !!(api && typeof api.takeMicLost === "function" && api.takeMicLost());
  };
  window.storytimeSpeechMonitorLevel = function (levelRef) {
    return api.monitorLevel ? api.monitorLevel(levelRef) : Promise.resolve(false);
  };
  window.storytimeSpeechStopMonitor = function () {
    return api.stopMonitor ? api.stopMonitor() : undefined;
  };
  window.storytimeNotifyBackground = function (title, body, url) {
    if (window.storytimePermissions && window.storytimePermissions.notifyIfHidden)
      return window.storytimePermissions.notifyIfHidden(title, body, url);
  };
};

try {
window.storytimeSpeech = (() => {
  const SILENT_WAV =
    "data:audio/wav;base64,UklGRigAAABXQVZFZm10IBAAAAABAAEARKwAAIhYAQACABAAZGF0YQQAAAAAAA==";
  const AUDIO_CONSTRAINTS = {
    audio: {
      echoCancellation: true,
      noiseSuppression: true,
      autoGainControl: true,
      channelCount: 1
    }
  };

  let mediaStream = null;
  let recorder = null;
  let chunks = [];
  let recordMime = "audio/webm";
  let listenAbort = null;
  let speakResolve = null;
  let audioCtx = null;
  let resumeWatchdog = null;
  let playbackUrl = null;
  let sessionPromise = null;
  let pendingMic = null;
  let pendingMicAt = 0;
  let speakGeneration = 0;
  let vadGraph = null;
  let hardwareUnlocked = false;
  let levelMonitor = null;
  const ECHO_SETTLE_MS = 280;
  const VAD_ECHO_TAIL_MS = 80;
  const VAD_ECHO_TAIL_MS_APPLE = 250;

  const isAppleBrowser = () => {
    const ua = navigator.userAgent || "";
    if (/iPad|iPhone|iPod/.test(ua)) return true;
    if (navigator.platform === "MacIntel" && (navigator.maxTouchPoints || 0) > 1) return true;
    if (/Macintosh/.test(ua) && /Safari/.test(ua) && !/Chrome|Chromium|Edg|CriOS|FxiOS|OPR\//.test(ua))
      return true;
    return false;
  };

  const getPlaybackElement = () => {
    let el = document.getElementById("storytime-playback");
    if (!el) {
      el = document.createElement("audio");
      el.id = "storytime-playback";
      document.body.appendChild(el);
    }
    el.classList.add("storytime-playback");
    el.removeAttribute("hidden");
    el.hidden = false;
    el.setAttribute("playsinline", "true");
    el.setAttribute("webkit-playsinline", "true");
    el.playsInline = true;
    el.preload = "auto";
    return el;
  };

  const ensureAudioCtx = () => {
    const AudioCtx = window.AudioContext || window.webkitAudioContext;
    if (!AudioCtx) return null;
    try {
      if (!audioCtx || audioCtx.state === "closed") {
        try {
          audioCtx = new AudioCtx({ latencyHint: "interactive" });
        } catch {
          audioCtx = new AudioCtx();
        }
      }
      if (audioCtx.state === "suspended")
        audioCtx.resume().catch(() => {});
      return audioCtx;
    } catch {
      return null;
    }
  };

  const ensureAudioCtxRunning = async () => {
    const ctx = ensureAudioCtx();
    if (ctx && ctx.state === "suspended" && typeof ctx.resume === "function") {
      try { await ctx.resume(); } catch { /* ignore */ }
    }
    return ctx;
  };

  const requestNotifications = () => {
    if (window.storytimePermissions)
      window.storytimePermissions.requestNotificationsIfNeeded();
  };

  const notifyIfHidden = (title, body) => {
    if (window.storytimePermissions && window.storytimePermissions.notifyIfHidden)
      window.storytimePermissions.notifyIfHidden(title, body, "/interview");
  };

  const liveTracks = (stream) => {
    if (!stream || typeof stream.getTracks !== "function") return [];
    return stream.getTracks().filter((t) => t && t.readyState === "live");
  };

  /**
   * Drop an in-flight ensureMic Promise.race so a new micCheckAttempt (e.g.
   * Allow after soft-timeout) does not join a nearly-expired 12s timer.
   * Live tracks are left alone — the session mic stays open.
   */
  const invalidateInFlightSession = (opts) => {
    if (liveTracks(mediaStream).length) return false;
    sessionPromise = null;
    if (!(opts && opts.preservePending)) {
      pendingMic = null;
      pendingMicAt = 0;
    }
    return true;
  };

  const setMicEnabled = (on) => {
    if (!mediaStream || typeof mediaStream.getAudioTracks !== "function") return;
    // Safari: toggling MediaStreamTrack.enabled often permanently silences
    // the track until the next getUserMedia gesture.
    if (isAppleBrowser()) return;
    mediaStream.getAudioTracks().forEach((t) => {
      try { t.enabled = !!on; } catch { /* ignore */ }
    });
  };

  const stopTracks = (stream) => {
    if (!stream || typeof stream.getTracks !== "function") return;
    try {
      stream.getTracks().forEach((t) => {
        try { t.stop(); } catch { /* ignore */ }
      });
    } catch { /* ignore */ }
  };

  const disconnectVad = () => {
    if (!vadGraph) return;
    try { vadGraph.source.disconnect(); } catch { /* ignore */ }
    try { vadGraph.analyser.disconnect(); } catch { /* ignore */ }
    try { vadGraph.mute.disconnect(); } catch { /* ignore */ }
    vadGraph = null;
  };

  const sniffMime = (bytes, fallback) => {
    if (!bytes || bytes.length < 4) return fallback || "audio/mpeg";
    if (bytes[0] === 0x52 && bytes[1] === 0x49 && bytes[2] === 0x46 && bytes[3] === 0x46) return "audio/wav";
    if ((bytes[0] === 0x49 && bytes[1] === 0x44 && bytes[2] === 0x33)
      || (bytes[0] === 0xff && (bytes[1] & 0xe0) === 0xe0)) return "audio/mpeg";
    if (bytes[0] === 0x4f && bytes[1] === 0x67 && bytes[2] === 0x67 && bytes[3] === 0x53) return "audio/ogg";
    if (bytes[0] === 0x1a && bytes[1] === 0x45 && bytes[2] === 0xdf && bytes[3] === 0xa3) return "audio/webm";
    if (bytes.length >= 8 && bytes[4] === 0x66 && bytes[5] === 0x74 && bytes[6] === 0x79 && bytes[7] === 0x70)
      return "audio/mp4";
    return fallback === undefined ? "audio/mpeg" : fallback;
  };

  const looksLikeAudio = (bytes) => {
    if (!bytes || bytes.length < 12) return false;
    return sniffMime(bytes, "") !== "";
  };

  const bytesToBase64 = (bytes) => {
    let binary = "";
    const chunk = 0x8000;
    for (let i = 0; i < bytes.length; i += chunk)
      binary += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
    return btoa(binary);
  };

  const readAuthToken = () => {
    try {
      const raw = sessionStorage.getItem("storytime.auth");
      if (!raw) return "";
      const auth = JSON.parse(raw);
      return (auth && (auth.Token || auth.token)) || "";
    } catch {
      return "";
    }
  };

  const transcribeViaBff = async (blob, mime, options) => {
    const archiveId = options && options.archiveId;
    const url = (options && options.transcribeUrl) || "/bff/transcribe";
    const token = readAuthToken();
    if (!archiveId || !token || !blob || !blob.size) return { ok: false };
    const fileName = "turn." + extensionForMime(mime);
    const form = new FormData();
    form.append("archiveId", archiveId);
    form.append("file", blob, fileName);
    const res = await fetch(url, {
      method: "POST",
      headers: { Authorization: "Bearer " + token },
      body: form
    });
    if (res.status === 401 || res.status === 403)
      return { ok: false, unauthorized: true };
    if (!res.ok) return { ok: false };
    const body = await res.json();
    const text = body && body.transcript;
    if (typeof text !== "string" || !text.trim() || text.trim().charAt(0) === "[")
      return { ok: false };
    return { ok: true, transcript: text.trim() };
  };

  const extensionForMime = (mime) => {
    if (!mime) return "webm";
    if (mime.includes("mp4") || mime.includes("aac") || mime.includes("m4a")) return "m4a";
    if (mime.includes("ogg")) return "ogg";
    if (mime.includes("wav")) return "wav";
    return "webm";
  };

  const pickRecorderMime = () => {
    if (typeof MediaRecorder === "undefined") return null;
    const apple = isAppleBrowser();
    const candidates = apple
      ? ["audio/mp4", "audio/aac", "audio/webm;codecs=opus", "audio/webm", "audio/ogg;codecs=opus"]
      : ["audio/webm;codecs=opus", "audio/webm", "audio/mp4", "audio/aac", "audio/ogg;codecs=opus"];
    if (typeof MediaRecorder.isTypeSupported === "function") {
      for (const type of candidates) {
        if (MediaRecorder.isTypeSupported(type)) return type;
      }
    }
    return apple ? "audio/mp4" : "";
  };

  const createRecorder = (stream) => {
    if (typeof MediaRecorder === "undefined")
      throw new Error("This browser cannot record audio. Try Chrome or Edge, or type your reply.");
    const mime = pickRecorderMime();
    recordMime = mime || (isAppleBrowser() ? "audio/mp4" : "audio/webm");
    try {
      // 64 kbps is plenty for speech and keeps a five-minute answer near 2.5 MB,
      // well under the 8 MB circuit limit if the direct upload fails.
      const quality = { audioBitsPerSecond: 64000 };
      return new MediaRecorder(stream, mime ? { ...quality, mimeType: mime } : quality);
    } catch {
      return new MediaRecorder(stream);
    }
  };

  const startRecorder = (rec) => {
    // Safari/WebKit accepts start(timeslice) for audio/mp4 but the slices
    // are not a valid MPEG-4 file — Whisper then hears nothing. One blob
    // on stop() is the complete container.
    if (isAppleBrowser()) {
      try {
        rec.start();
        return;
      } catch { /* fall through */ }
    }
    try {
      rec.start(100);
    } catch {
      rec.start();
    }
  };

  const stopRecorder = (rec) => new Promise((resolve) => {
    if (!rec || rec.state === "inactive") {
      resolve();
      return;
    }
    let done = false;
    const finish = () => {
      if (done) return;
      done = true;
      resolve();
    };
    rec.onstop = finish;
    setTimeout(finish, 1500);
    try {
      // requestData() mid-take on Apple mp4 emits a truncated fragment.
      if (!isAppleBrowser() && typeof rec.requestData === "function" && rec.state === "recording")
        rec.requestData();
      rec.stop();
    } catch {
      finish();
    }
  });

  const revokePlaybackUrl = () => {
    if (!playbackUrl) return;
    try { URL.revokeObjectURL(playbackUrl); } catch { /* ignore */ }
    playbackUrl = null;
  };

  const finishSpeak = () => {
    if (speakResolve) {
      const r = speakResolve;
      speakResolve = null;
      r();
    }
  };

  const haltPlayback = () => {
    const audio = document.getElementById("storytime-playback");
    if (audio) {
      try { audio.pause(); } catch { /* ignore */ }
      try { audio.removeAttribute("src"); } catch { /* ignore */ }
      try { audio.load(); } catch { /* ignore */ }
    }
    if (window.speechSynthesis) {
      try { window.speechSynthesis.cancel(); } catch { /* ignore */ }
    }
    revokePlaybackUrl();
  };

  const stopPlayback = (opts) => {
    haltPlayback();
    if (!opts || !opts.keepWaiting) finishSpeak();
  };

  const waitForSpeakIdle = () => new Promise((resolve) => {
    const started = Date.now();
    const tick = () => {
      const audio = document.getElementById("storytime-playback");
      const playing = !!(audio && audio.src && !audio.paused && !audio.ended);
      const talking = !!(window.speechSynthesis && window.speechSynthesis.speaking);
      if (!playing && !talking) {
        resolve();
        return;
      }
      if (Date.now() - started > 90000) {
        resolve();
        return;
      }
      setTimeout(tick, 120);
    };
    tick();
  });

  const startResumeWatchdog = () => {
    if (resumeWatchdog || !window.speechSynthesis) return;
    resumeWatchdog = setInterval(() => {
      try {
        if (window.speechSynthesis.speaking && window.speechSynthesis.paused)
          window.speechSynthesis.resume();
      } catch { /* ignore */ }
    }, 200);
  };

  const stopResumeWatchdog = () => {
    if (!resumeWatchdog) return;
    clearInterval(resumeWatchdog);
    resumeWatchdog = null;
  };

  /**
   * Must run in the same JS turn as a click/touch. Unlocks HTMLAudio + AudioContext
   * per the Web Audio autoplay policy (Chrome, Safari, Firefox).
   */
  const unlock = () => {
    startResumeWatchdog();
    ensureAudioCtx();
    requestNotifications();
    if (hardwareUnlocked) {
      try {
        if (window.speechSynthesis) window.speechSynthesis.resume();
      } catch { /* ignore */ }
      return true;
    }
    hardwareUnlocked = true;
    try {
      const audio = getPlaybackElement();
      // Silent WAV is already silence. Muting the first play() does not
      // unlock unmuted TTS on iOS — the gesture must play audible-policy audio.
      audio.muted = false;
      audio.volume = 1;
      audio.src = SILENT_WAV;
      const played = audio.play();
      if (played && typeof played.catch === "function")
        played.catch(() => {});
    } catch { /* ignore */ }
    try {
      if (window.speechSynthesis) {
        window.speechSynthesis.getVoices();
        try { window.speechSynthesis.resume(); } catch { /* ignore */ }
        const warm = new SpeechSynthesisUtterance(" ");
        warm.volume = 0;
        warm.rate = 2;
        window.speechSynthesis.speak(warm);
      }
    } catch { /* ignore */ }
    return true;
  };

  /**
   * Permissions API: granted | denied | prompt | unknown.
   * Safari often lacks microphone in permissions.query — treat that as unknown.
   * Do not await this before getUserMedia in a tap turn (iOS loses the gesture).
   */
  let cachedMicPermission = "";
  let watchingMicPermission = false;
  const queryMicPermission = async () => {
    try {
      if (navigator.permissions && typeof navigator.permissions.query === "function") {
        const status = await navigator.permissions.query({ name: "microphone" });
        if (status && status.state) {
          cachedMicPermission = status.state;
          if (!watchingMicPermission && typeof status.addEventListener === "function") {
            watchingMicPermission = true;
            status.addEventListener("change", () => {
              if (status.state) cachedMicPermission = status.state;
            });
          }
          return cachedMicPermission;
        }
      }
    } catch { /* Safari / unsupported name */ }
    return cachedMicPermission || "unknown";
  };

  // For #181 follow-up: failures that mean "the mic is on the device but unusable right now".
  const MIC_UNAVAILABLE_MESSAGE =
    "mic-unavailable: Aria can’t use the microphone right now. It may be turned off for this browser, or another app may be using it.";
  const MIC_UNAVAILABLE_NAMES = ["NotReadableError", "TrackStartError", "AbortError"];
  const MIC_NO_DEVICE_NAMES = ["NotFoundError", "DevicesNotFoundError", "OverconstrainedError", "ConstraintNotSatisfiedError"];
  const MIC_TAP_WINDOW_MS = 2000;
  const MIC_TRACK_SETTLE_MS = 250;
  const MIC_TRACK_MUTE_GRACE_MS = 700;
  let micLost = false;

  const micGestureAgeMs = () => {
    try {
      const at = Number(sessionStorage.getItem("storytime.micGestureAt") || 0);
      return at > 0 ? Date.now() - at : Number.MAX_SAFE_INTEGER;
    } catch {
      return Number.MAX_SAFE_INTEGER;
    }
  };

  const micIsIos = () => {
    try {
      const ua = navigator.userAgent || "";
      const plat = navigator.platform || "";
      return /iPad|iPhone|iPod/.test(ua)
        || ((/Mac/.test(plat) || /Macintosh/.test(ua)) && (navigator.maxTouchPoints || 0) > 1);
    } catch {
      return false;
    }
  };

  /**
   * True when the stream has a live, flowing audio track: not ended (now or in the next moment) and not stuck
   * muted. A track that reports "muted" is given a short grace period to unmute (Chrome starts muted for a frame).
   */
  const micTrackIsUsable = async (stream) => {
    try {
      const tracks = !stream ? []
        : typeof stream.getAudioTracks === "function" ? stream.getAudioTracks()
        : typeof stream.getTracks === "function" ? stream.getTracks() : [];
      if (!tracks.length) return false;
      const track = tracks[0];
      if (!track || track.readyState === "ended") return false;
      const waitFor = (ms, until) => new Promise((resolve) => {
        let timer = 0;
        const done = () => {
          clearTimeout(timer);
          try { track.removeEventListener("ended", done); track.removeEventListener("unmute", done); } catch { /* ignore */ }
          resolve();
        };
        try {
          track.addEventListener("ended", done);
          if (until === "unmute") track.addEventListener("unmute", done);
        } catch { /* ignore */ }
        timer = setTimeout(done, ms);
      });
      await waitFor(MIC_TRACK_SETTLE_MS, "ended");
      if (track.readyState === "ended") return false;
      if (track.muted) {
        await waitFor(MIC_TRACK_MUTE_GRACE_MS, "unmute");
        if (track.readyState === "ended" || track.muted) return false;
      }
      return true;
    } catch {
      return true;
    }
  };

  /**
   * Acquire (or reuse) the session microphone. Tracks stay live until stopAll().
   * Named ensureMic so production probes and tests still find the identifier.
   */
  const ensureMic = async () => {
    if (liveTracks(mediaStream).length)
      return mediaStream;
    if (sessionPromise) return sessionPromise;

    const devices = navigator.mediaDevices;
    if (!devices || typeof devices.getUserMedia !== "function") {
      throw new Error("Microphone access needs a secure page (https or localhost). Try Chrome or Edge.");
    }

    // For #181 follow-up: how old the last tap's mic warmup is when this attempt starts. A refusal on an attempt that
    // started inside a tap is a real refusal (the page cannot ask for another tap that would help).
    const tapAgeMs = micGestureAgeMs();
    sessionPromise = (async () => {
      // Always call getUserMedia — that is the OS/browser permission prompt
      // (or a silent reuse when this site is already allowed). Do not await
      // the Permissions API first or Safari/iOS loses the user gesture.
      const permissionPromise = queryMicPermission();
      const gumTimeoutMs = 12000;
      const withGumTimeout = (p) => {
        let timer;
        const timeout = new Promise((_, reject) => {
          timer = setTimeout(() => reject(new Error("mic-timeout: Still waiting for the browser mic prompt. Tap Allow microphone to try again, or type your answers.")), gumTimeoutMs);
        });
        return Promise.race([p, timeout]).finally(() => { try { clearTimeout(timer); } catch { /* ignore */ } });
      };
      let stream;
      try {
        stream = await withGumTimeout(devices.getUserMedia(AUDIO_CONSTRAINTS));
      } catch (first) {
        if (first && String(first.message || "").indexOf("mic-timeout") >= 0) throw first;
        try {
          stream = await withGumTimeout(devices.getUserMedia({ audio: true }));
        } catch (second) {
          if (second && String(second.message || "").indexOf("mic-timeout") >= 0) throw second;
          const permission = await permissionPromise.catch(() => cachedMicPermission || "unknown");
          const name = (second && second.name) || (first && first.name) || "";
          const detail = String((second && second.message) || (first && first.message) || "");
          // For #181 follow-up: the mic opened but is unusable (another app has it, the capture was interrupted, or on
          // iPad/iPhone the Settings switch for the browser went off after access was allowed). Same recovery panel as
          // a refusal, with copy that does not claim the cause. NotFound / Overconstrained only count on iPad/iPhone,
          // where a mic always exists, so it points at access; elsewhere it still reads "No microphone was found".
          if (MIC_UNAVAILABLE_NAMES.indexOf(name) >= 0
            || (MIC_NO_DEVICE_NAMES.indexOf(name) >= 0 && micIsIos())) {
            throw new Error(MIC_UNAVAILABLE_MESSAGE);
          }
          if (permission === "denied") {
            throw new Error("mic-denied: The microphone is blocked for this site.");
          }
          // For #181: NotAllowedError is a refusal (the site's permission, or on iPad/iPhone the OS switch for
          // the browser in the Settings app). iOS WebKit often reports "granted", "prompt" or nothing from the
          // Permissions API then, so the error name decides. The page shows the re-enable steps and Try again for
          // "mic-denied". Only a refusal that did not start in a tap while the permission reads "granted" is a
          // missing tap (the old "Tap Continue talking" prompt); inside a tap it is never a gesture problem.
          if (name === "NotAllowedError" || name === "PermissionDeniedError") {
            // A dismissed prompt (Chrome: "Permission dismissed") is not a block: ask again from the next tap.
            if (/dismiss/i.test(detail) && permission !== "granted") {
              throw new Error("mic-needs-gesture: Tap Continue talking so Aria can hear you.");
            }
            if (permission === "granted" && tapAgeMs > MIC_TAP_WINDOW_MS) {
              throw new Error("mic-needs-gesture: Tap Continue talking so Aria can hear you.");
            }
            throw new Error("mic-denied: The microphone is blocked for this site.");
          }
          throw second;
        }
      }
      // For #181 follow-up: a stream can resolve and still be dead (the track ends at once, or stays muted) when the
      // OS switch for the browser is off or capture is interrupted. Check briefly, then route it to the recovery panel
      // instead of reporting "ready" and falling into the Continue talking loop.
      if (!(await micTrackIsUsable(stream))) {
        stopTracks(stream);
        throw new Error(MIC_UNAVAILABLE_MESSAGE);
      }
      stopTracks(mediaStream);
      mediaStream = stream;
      micLost = false;
      setMicEnabled(false);
      requestNotifications();
      stream.getTracks().forEach((t) => {
        t.addEventListener("ended", () => {
          if (liveTracks(mediaStream).length) return;
          // The browser or OS ended the mic (stopAll() stops tracks without firing "ended"). Remember it so the page
          // shows the recovery panel instead of "Mic was released", and fail a listen in progress the same way.
          micLost = true;
          try {
            if (listenAbort) listenAbort({ error: new Error(MIC_UNAVAILABLE_MESSAGE) });
          } catch { /* ignore */ }
          listenAbort = null;
          mediaStream = null;
          recorder = null;
          sessionPromise = null;
        });
      });
      return stream;
    })();

    try {
      return await sessionPromise;
    } finally {
      sessionPromise = null;
    }
  };

  const playViaHtmlAudio = async (bytes, mime, generation) => {
    const audio = getPlaybackElement();
    const actualMime = sniffMime(bytes, mime || "audio/mpeg");
    revokePlaybackUrl();
    playbackUrl = URL.createObjectURL(new Blob([bytes], { type: actualMime }));
    audio.volume = 1;
    setMicEnabled(false);

    const waitCanPlay = () => new Promise((resolve) => {
      let settled = false;
      const done = () => {
        if (settled) return;
        settled = true;
        audio.removeEventListener("canplay", done);
        audio.removeEventListener("loadeddata", done);
        resolve();
      };
      // Listener before src/load — Safari can fire canplay during load().
      audio.addEventListener("canplay", done);
      audio.addEventListener("loadeddata", done);
      audio.src = playbackUrl;
      if (audio.readyState >= 2) {
        done();
        return;
      }
      try { audio.load(); } catch { /* ignore */ }
      setTimeout(done, 2500);
    });
    await waitCanPlay();

    const awaitPlay = async () => {
      audio.muted = false;
      let playPromise;
      try { playPromise = audio.play(); } catch { return false; }
      if (!playPromise || typeof playPromise.then !== "function")
        return !audio.paused;
      let timer;
      let winner;
      try {
        winner = await Promise.race([
          playPromise.then(() => "ok"),
          new Promise((resolve) => { timer = setTimeout(() => resolve("timeout"), 2500); })
        ]);
      } catch {
        return false;
      } finally {
        if (timer) clearTimeout(timer);
      }
      if (winner === "timeout")
        return !!(!audio.paused && !audio.ended);
      return true;
    };

    if (!await awaitPlay() && !await awaitPlay()) {
      revokePlaybackUrl();
      return false;
    }

    if (generation !== speakGeneration) return false;

    return await new Promise((resolve) => {
      let settled = false;
      let poll = null;
      let maxWait = null;
      const done = (ok) => {
        if (settled) return;
        settled = true;
        if (poll) clearInterval(poll);
        if (maxWait) clearTimeout(maxWait);
        speakResolve = null;
        resolve(ok);
      };
      speakResolve = () => done(true);
      audio.onended = () => done(generation === speakGeneration);
      audio.onerror = () => done(false);
      poll = setInterval(() => {
        if (generation !== speakGeneration) {
          done(false);
          return;
        }
        if (audio.ended)
          done(true);
      }, 120);
      maxWait = setTimeout(() => done(generation === speakGeneration), 90000);
    });
  };

  const speakWithBrowser = async (text, options, generation) => {
    if (!text || !window.speechSynthesis) return false;
    startResumeWatchdog();
    let voices = window.speechSynthesis.getVoices() || [];
    if (!voices.length) {
      voices = await Promise.race([
        apiEnsureVoices(),
        new Promise((resolve) => setTimeout(() => resolve([]), 250))
      ]);
    }
    const voice = pickBrowserVoice(voices, { lang: (options && options.lang) || "en-US" });
    try { window.speechSynthesis.resume(); } catch { /* ignore */ }
    setMicEnabled(false);

    await new Promise((resolve) => {
      const mine = resolve;
      speakResolve = resolve;
      const utter = new SpeechSynthesisUtterance(text);
      utter.lang = (options && options.lang) || "en-US";
      if (voice) utter.voice = voice;
      utter.rate = typeof (options && options.rate) === "number" ? options.rate : 0.96;
      utter.pitch = typeof (options && options.pitch) === "number" ? options.pitch : 1.02;
      const clearSpeakTimers = () => {
        clearInterval(localWatch);
        clearTimeout(maxWait);
      };
      const finishMine = () => {
        clearSpeakTimers();
        if (speakResolve === mine) finishSpeak();
        else mine();
      };
      const localWatch = setInterval(() => {
        if (generation !== speakGeneration) {
          finishMine();
          return;
        }
        try {
          if (window.speechSynthesis.paused) window.speechSynthesis.resume();
        } catch { /* ignore */ }
      }, 200);
      const maxWait = setTimeout(() => {
        try { window.speechSynthesis.cancel(); } catch { /* ignore */ }
        finishMine();
      }, Math.min(90000, Math.max(4000, 1800 + String(text).length * 70)));
      utter.onend = () => finishMine();
      utter.onerror = () => finishMine();
      const queueSpeak = () => {
        window.speechSynthesis.speak(utter);
        setTimeout(() => {
          try { window.speechSynthesis.resume(); } catch { /* ignore */ }
        }, 40);
      };
      // iOS often drops speak() if it runs in the same turn as cancel().
      if (isAppleBrowser())
        setTimeout(queueSpeak, 60);
      else
        queueSpeak();
    });
    return generation === speakGeneration;
  };

  const apiEnsureVoices = async () => {
    if (!window.speechSynthesis) return [];
    const existing = window.speechSynthesis.getVoices();
    if (existing && existing.length) return existing;
    return await new Promise((resolve) => {
      let done = false;
      const finish = () => {
        if (done) return;
        done = true;
        resolve(window.speechSynthesis.getVoices() || []);
      };
      window.speechSynthesis.onvoiceschanged = finish;
      setTimeout(finish, 400);
    });
  };

  const pickBrowserVoice = (voices, options) => {
    options = options || {};
    const list = voices || [];
    if (!list.length) return null;
    const wantLang = (options.lang || "en-US").toLowerCase();
    const langRoot = wantLang.split(/[-_]/)[0] || "en";

    const scoreLang = (v) => {
      const lang = (v.lang || "").toLowerCase().replace("_", "-");
      if (lang === wantLang || lang.replace("-", "") === wantLang.replace("-", "")) return 3;
      if (lang.startsWith("en-us")) return 3;
      if (lang.startsWith(langRoot + "-us") || lang === "en") return 2;
      if (lang.startsWith(langRoot)) return 1;
      return 0;
    };

    const femaleName =
      /female|zira|samantha|susan|karen|moira|victoria|aria|jenny|sara|michelle|linda|hazel|natasha|emma|ava|allison|joanna|salli|kimberly|ivy|ruth|nova|shimmer/i;
    const maleName =
      /male|\b(david|mark|daniel|alex|fred|tom|george|james|brian|guy|onyx|echo)\b/i;

    let best = null;
    let bestScore = -1;
    for (const v of list) {
      const langScore = scoreLang(v);
      if (langScore === 0) continue;
      let score = langScore * 10;
      const name = v.name || "";
      if (femaleName.test(name)) score += 5;
      if (maleName.test(name)) score -= 4;
      if (/natural|neural|online|premium|enhanced/i.test(name)) score += 2;
      if (/google us english/i.test(name)) score += 3;
      if (/microsoft aria|microsoft jenny|microsoft michelle/i.test(name)) score += 4;
      if (score > bestScore) {
        bestScore = score;
        best = v;
      }
    }
    if (best) return best;
    return list.find((v) => scoreLang(v) > 0) || list[0] || null;
  };

  const resumePlaybackIfInterrupted = () => {
    ensureAudioCtx();
    const audio = document.getElementById("storytime-playback");
    if (audio && audio.src && audio.paused && !audio.ended) {
      const played = audio.play();
      if (played && typeof played.catch === "function")
        played.catch(() => {});
    }
    try {
      if (window.speechSynthesis && window.speechSynthesis.paused)
        window.speechSynthesis.resume();
    } catch { /* ignore */ }
  };

  if (typeof document !== "undefined") {
    document.addEventListener("visibilitychange", () => {
      if (document.visibilityState === "visible")
        resumePlaybackIfInterrupted();
    });
  }
  if (typeof window !== "undefined") {
    const releaseHardware = () => {
      try {
        if (listenAbort) listenAbort({ cancelled: true });
        listenAbort = null;
        haltPlayback();
        finishSpeak();
        stopResumeWatchdog();
        disconnectVad();
        if (recorder && recorder.state !== "inactive") {
          try { recorder.stop(); } catch { /* ignore */ }
        }
        stopTracks(mediaStream);
        mediaStream = null;
        recorder = null;
        sessionPromise = null;
        pendingMic = null;
        pendingMicAt = 0;
        hardwareUnlocked = false;
      } catch { /* ignore */ }
    };
    window.addEventListener("pagehide", releaseHardware);
    document.addEventListener("freeze", releaseHardware);
  }

  return {
    unlock,
    ensureMic,
    queryMicPermission,
    ensureSession: ensureMic,
    pickBrowserVoice,
    ensureVoices: apiEnsureVoices,

    isMicLive() {
      return liveTracks(mediaStream).length > 0;
    },

    /** True once, after the browser or OS ended the mic (not after stopAll). */
    takeMicLost() {
      const lost = micLost;
      micLost = false;
      return lost;
    },

    warmup() {
      try { sessionStorage.setItem("storytime.micGestureAt", String(Date.now())); } catch { /* ignore */ }
      unlock();
      requestNotifications();
      // New micCheckAttempt (Allow after soft-timeout): do not join a prior
      // ensureMic race whose 12s timer may be seconds from firing. Same-gesture
      // pointer/mouse/touch duplicates must still share one pendingMic.
      if (!liveTracks(mediaStream).length) {
        const stalePending = !pendingMic || (Date.now() - pendingMicAt) > 2000;
        if (stalePending) invalidateInFlightSession();
      }
      if (pendingMic) return pendingMic;
      try {
        // Same turn as the tap — do not wrap ensureMic in .then().
        pendingMicAt = Date.now();
        pendingMic = Promise.resolve(ensureMic())
          .then(() => ({ ok: true }))
          .catch((err) => ({ ok: false, error: err }));
      } catch (err) {
        pendingMicAt = Date.now();
        pendingMic = Promise.resolve({ ok: false, error: err });
      }
      return pendingMic;
    },

    invalidateInFlightSession,

    async acquire() {
      if (pendingMic) {
        const result = await pendingMic;
        pendingMic = null;
        if (!result.ok) throw result.error;
        if (liveTracks(mediaStream).length) return;
      }
      if (liveTracks(mediaStream).length) return;
      await ensureMic();
    },

    idle() {
      this.stopMonitor();
      this.cancelListen();
      stopPlayback();
      setMicEnabled(false);
      if (recorder && recorder.state !== "inactive") {
        try { recorder.stop(); } catch { /* ignore */ }
      }
      recorder = null;
    },

    stopAll() {
      this.stopMonitor();
      this.cancelListen();
      stopPlayback();
      stopResumeWatchdog();
      disconnectVad();
      if (recorder && recorder.state !== "inactive") {
        try { recorder.stop(); } catch { /* ignore */ }
      }
      stopTracks(mediaStream);
      mediaStream = null;
      recorder = null;
      sessionPromise = null;
      pendingMic = null;
      pendingMicAt = 0;
      hardwareUnlocked = false;
    },

    async start() {
      const stream = await ensureMic();
      setMicEnabled(true);
      chunks = [];
      recorder = createRecorder(stream);
      recorder.ondataavailable = (e) => { if (e.data && e.data.size > 0) chunks.push(e.data); };
      startRecorder(recorder);
      return true;
    },

    async stop() {
      if (!recorder) return null;
      const active = recorder;
      const mime = recordMime || active.mimeType || "audio/webm";
      await stopRecorder(active);
      recorder = null;
      setMicEnabled(false);
      try {
        const blob = new Blob(chunks, { type: mime });
        const buf = await blob.arrayBuffer();
        return bytesToBase64(new Uint8Array(buf));
      } catch {
        return null;
      }
    },

    async speak(text, base64Audio, mime, options) {
      options = options || {};
      const generation = ++speakGeneration;
      stopPlayback({ keepWaiting: true });
      if (!text && !base64Audio) return false;
      startResumeWatchdog();
      ensureAudioCtx();
      setMicEnabled(false);
      notifyIfHidden("Aria is speaking", text || "Aria has a question for you.");

      let played = false;
      if (base64Audio) {
        try {
          const binary = atob(base64Audio);
          const bytes = new Uint8Array(binary.length);
          for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
          if (looksLikeAudio(bytes))
            played = await playViaHtmlAudio(bytes, mime, generation);
        } catch {
          played = false;
        }
      }

      if (generation !== speakGeneration) {
        await waitForSpeakIdle();
        return true;
      }
      if (!played)
        played = await speakWithBrowser(text, options, generation);
      if (generation !== speakGeneration) {
        await waitForSpeakIdle();
        return true;
      }
      return played;
    },

    playBase64(base64, mime) {
      return this.speak(null, base64, mime);
    },

    cancelListen() {
      if (listenAbort) listenAbort({ cancelled: true });
      listenAbort = null;
    },

    endListen() {
      if (listenAbort) listenAbort({});
      listenAbort = null;
    },

    async monitorLevel(levelRef) {
      this.stopMonitor();
      const stream = await ensureMic();
      setMicEnabled(true);
      let ctx = null;
      let analyser = null;
      let data = null;
      try {
        disconnectVad();
        ctx = await ensureAudioCtxRunning();
        if (ctx) {
          const source = ctx.createMediaStreamSource(stream);
          analyser = ctx.createAnalyser();
          analyser.fftSize = 2048;
          source.connect(analyser);
          if (typeof ctx.createGain === "function" && typeof analyser.connect === "function") {
            const mute = ctx.createGain();
            mute.gain.value = 0;
            analyser.connect(mute);
            mute.connect(ctx.destination);
            vadGraph = { source, analyser, mute };
          }
          data = new Uint8Array(analyser.fftSize);
        }
      } catch {
        analyser = null;
        data = null;
      }
      let lastLevelSent = -1;
      let lastHearingSent = null;
      let lastLevelAt = 0;
      const tick = setInterval(() => {
        let level = 0.08;
        let hearing = false;
        if (analyser && data) {
          try {
            if (ctx && ctx.state === "suspended")
              ctx.resume().catch(() => {});
            analyser.getByteTimeDomainData(data);
            let sum = 0;
            for (let i = 0; i < data.length; i++) {
              const v = (data[i] - 128) / 128;
              sum += v * v;
            }
            const rms = Math.sqrt(sum / data.length);
            level = Math.min(1, rms / 0.08);
            hearing = rms > 0.02;
          } catch { /* keep idle pulse */ }
        }
        if (levelRef && typeof levelRef.invokeMethodAsync === "function") {
          const now = Date.now();
          const levelChanged = Math.abs(level - lastLevelSent) >= 0.08;
          const hearingChanged = hearing !== lastHearingSent;
          // Same throttle as listen reportLevel — mic-check floods Begin session.
          if (!hearingChanged && !levelChanged && now - lastLevelAt < 200)
            return;
          lastLevelSent = level;
          lastHearingSent = hearing;
          lastLevelAt = now;
          try { levelRef.invokeMethodAsync("OnMicLevel", level, hearing); } catch { /* ignore */ }
        }
      }, 120);
      levelMonitor = { tick };
      return true;
    },

    stopMonitor() {
      if (levelMonitor && levelMonitor.tick)
        clearInterval(levelMonitor.tick);
      levelMonitor = null;
      // Mic-check builds a muted analyser graph; tear it down with the monitor
      // so it does not outlive preflight / Begin session.
      disconnectVad();
    },

    /**
     * Conversational listen: Web Speech API on Chromium, otherwise MediaRecorder
     * on the session stream with AnalyserNode silence detection.
     */
    async listen(options, levelRef) {
      options = options || {};
      const silenceMs = typeof options.silenceMs === "number" ? options.silenceMs : 4000;
      const minMs = typeof options.minMs === "number" ? options.minMs : 700;
      // maxMs keeps one answer short enough to transcribe in one request.
      const maxMs = typeof options.maxMs === "number" ? options.maxMs : 300000;
      // Nobody has spoken yet: stop so Aria can offer encouragement.
      const noSpeechMs = Math.min(maxMs, typeof options.noSpeechMs === "number" ? options.noSpeechMs : 45000);
      // No sound level to judge pauses by: the "I'm done answering" button ends the answer.
      const timedOnlyMs = Math.min(maxMs, 120000);
      // Close to maxMs, a short pause is enough, so the limit does not land mid-sentence.
      const windDownMs = maxMs - 45000;
      const windDownSilenceMs = Math.min(silenceMs, 1400);
      this.stopMonitor();
      this.cancelListen();
      stopPlayback();
      setMicEnabled(false);

      let lastLevelSent = -1;
      let lastHearingSent = null;
      let lastLevelAt = 0;
      const echoMs = isAppleBrowser() ? 450 : ECHO_SETTLE_MS;
      await new Promise((r) => setTimeout(r, echoMs));
      // Interview already holds the MediaStream from the tap. If pagehide
      // released it during the echo gap, do not call getUserMedia here —
      // Safari ignores that outside a gesture.
      if (options.requireExistingMic && !liveTracks(mediaStream).length) {
        // Follow-up to #181 (QA note 13693): when the browser or OS ended the mic during this gap (the iPad Settings
        // switch, another app), fail the turn like a drop mid-listen, so the page shows the recovery panel instead of
        // "Paused — tap Continue talking". A stop by the page itself (pagehide, stopAll) stays a quiet cancel.
        if (micLost) {
          micLost = false;
          throw new Error(MIC_UNAVAILABLE_MESSAGE);
        }
        return { cancelled: true, audioBase64: null };
      }

      const reportPartial = (text) => {
        if (!levelRef || typeof levelRef.invokeMethodAsync !== "function") return;
        try { levelRef.invokeMethodAsync("OnPartialTranscript", (text || "").trim()); } catch { /* ignore */ }
      };

      let liveRec = null;
      let lastWordsAt = 0;
      let liveEarlier = "";
      const startLiveTranscript = () => {
        const LiveRec = window.SpeechRecognition || window.webkitSpeechRecognition;
        if (!LiveRec || liveRec) return;
        try {
          const rec = new LiveRec();
          let liveText = liveEarlier;
          let failed = false;
          liveRec = rec;
          rec.continuous = true;
          rec.interimResults = true;
          rec.lang = options.lang || "en-US";
          rec.onresult = (event) => {
            let text = liveEarlier;
            for (let i = 0; i < event.results.length; i++) {
              const piece = event.results[i][0] && event.results[i][0].transcript;
              if (piece) text += (text ? " " : "") + piece;
            }
            // Words still arriving mean a soft voice is talking, even below the level threshold.
            if (text !== liveText) lastWordsAt = Date.now();
            liveText = text;
            reportPartial(text);
          };
          rec.onerror = (e) => { if (!e || e.error !== "no-speech") failed = true; };
          // Browsers end recognition during a long answer. Carry on so the captions
          // do not freeze, except on Android, which beeps at every start, and on Apple,
          // where starting it outside a tap can disturb the microphone.
          rec.onend = () => {
            if (liveRec !== rec || failed || isAppleBrowser() || /Android/.test(navigator.userAgent || "")) return;
            setTimeout(() => {
              if (liveRec !== rec) return;
              liveRec = null;
              liveEarlier = liveText;
              startLiveTranscript();
            }, 300);
          };
          rec.start();
        } catch {
          liveRec = null;
        }
      };
      const stopLiveTranscript = () => {
        if (!liveRec) return;
        const rec = liveRec;
        liveRec = null;
        try { rec.stop(); } catch { /* ignore */ }
      };

      const reportLevel = (level, hearing) => {
        if (!levelRef || typeof levelRef.invokeMethodAsync !== "function") return;
        const now = Date.now();
        const levelChanged = Math.abs(level - lastLevelSent) >= 0.08;
        const hearingChanged = hearing !== lastHearingSent;
        // HTTPS Blazor is long-poll; 10 Hz JS→.NET plus StateHasChanged
        // floods the circuit. Heartbeat at 200ms still keeps it alive.
        if (!hearingChanged && !levelChanged && now - lastLevelAt < 200)
          return;
        lastLevelSent = level;
        lastHearingSent = hearing;
        lastLevelAt = now;
        try {
          levelRef.invokeMethodAsync("OnMicLevel", level, hearing);
        } catch { /* ignore */ }
      };

      notifyIfHidden("Aria is listening", "Start talking whenever you’re ready.");

      const SpeechRec = window.SpeechRecognition || window.webkitSpeechRecognition;
      const preferBrowser = options.preferBrowser === true && !!SpeechRec && !isAppleBrowser();

      if (preferBrowser) {
        try {
          setMicEnabled(true);
          return await new Promise((resolve, reject) => {
            const rec = new SpeechRec();
            rec.continuous = false;
            rec.interimResults = true;
            rec.lang = options.lang || "en-US";
            let finalText = "";
            let settled = false;
            const finish = (value) => {
              if (settled) return;
              settled = true;
              listenAbort = null;
              reportLevel(0, false);
              setMicEnabled(false);
              try { rec.stop(); } catch { /* ignore */ }
              resolve(value);
            };
            listenAbort = (opts) => {
              if (opts && opts.cancelled) finish({ transcript: finalText.trim() || null, cancelled: true });
              else finish({ transcript: finalText.trim() || null });
            };
            const maxTimer = setTimeout(() => finish({ transcript: finalText.trim() || null }), maxMs);
            rec.onresult = (event) => {
              let interim = "";
              for (let i = event.resultIndex; i < event.results.length; i++) {
                const piece = event.results[i][0] && event.results[i][0].transcript;
                if (!piece) continue;
                if (event.results[i].isFinal) finalText += piece;
                else interim += piece;
              }
              const heard = !!(finalText || interim).trim();
              reportLevel(heard ? 0.7 : 0.15, heard);
              const live = (finalText + " " + interim).trim();
              reportPartial(live);
              if (typeof options.onPartial === "function")
                options.onPartial(live);
            };
            rec.onerror = (e) => {
              clearTimeout(maxTimer);
              if (e.error === "aborted" || e.error === "no-speech")
                finish({ transcript: finalText.trim() || null });
              else
                reject(new Error(e.error || "speech recognition failed"));
            };
            rec.onend = () => {
              clearTimeout(maxTimer);
              finish({ transcript: finalText.trim() || null });
            };
            rec.start();
          });
        } catch {
          // Fall through to MediaRecorder on the session stream.
        }
      }

      const stream = await ensureMic();
      setMicEnabled(true);
      chunks = [];
      recorder = createRecorder(stream);
      const mime = recordMime || recorder.mimeType || "audio/webm";
      recorder.ondataavailable = (e) => { if (e.data && e.data.size > 0) chunks.push(e.data); };
      startRecorder(recorder);
      startLiveTranscript();

      let ctx = null;
      let analyser = null;
      let data = null;
      try {
        disconnectVad();
        ctx = await ensureAudioCtxRunning();
        if (ctx) {
          const source = ctx.createMediaStreamSource(stream);
          analyser = ctx.createAnalyser();
          analyser.fftSize = 2048;
          source.connect(analyser);
          // WebKit skips AnalyserNode processing unless the graph reaches
          // destination. Mute so the mic is never played back.
          if (typeof ctx.createGain === "function" && typeof analyser.connect === "function") {
            const mute = ctx.createGain();
            mute.gain.value = 0;
            analyser.connect(mute);
            mute.connect(ctx.destination);
            vadGraph = { source, analyser, mute };
          }
          data = new Uint8Array(analyser.fftSize);
        }
      } catch {
        ctx = null;
        analyser = null;
        data = null;
        vadGraph = null;
      }

      const startedAt = Date.now();
      let heardSpeech = false;
      let lastLoudAt = Date.now();
      let settled = false;
      let noiseFloor = 0.012;
      let samples = 0;
      const timedOnly = !analyser || !data;
      const vadEchoTailMs = isAppleBrowser() ? VAD_ECHO_TAIL_MS_APPLE : VAD_ECHO_TAIL_MS;

      return await new Promise((resolve, reject) => {
        const finish = async (opts) => {
          if (settled) return;
          settled = true;
          listenAbort = null;
          clearInterval(tick);
          stopLiveTranscript();
          reportLevel(0, false);
          try {
            await stopRecorder(recorder);
          } catch { /* ignore */ }
          setMicEnabled(false);
          recorder = null;
          disconnectVad();

          if (opts && opts.error) {
            reject(opts.error);
            return;
          }
          if (opts && opts.cancelled) {
            resolve({ audioBase64: null, cancelled: true });
            return;
          }
          try {
            const blob = new Blob(chunks, { type: mime });
            const fileName = "turn." + extensionForMime(mime);
            if (!blob.size) {
              resolve({ transcript: null, audioBase64: null, mime, fileName });
              return;
            }
            if (!heardSpeech && !timedOnly) {
              resolve({ transcript: null, audioBase64: null, mime, fileName });
              return;
            }
            try {
              if (levelRef && typeof levelRef.invokeMethodAsync === "function")
                levelRef.invokeMethodAsync("OnSpeechStatus", "Transcribing…");
              const bff = await transcribeViaBff(blob, mime, options);
              if (bff && bff.unauthorized) {
                if (levelRef && typeof levelRef.invokeMethodAsync === "function")
                  levelRef.invokeMethodAsync("OnSpeechStatus", "");
                resolve({ unauthorized: true, transcript: null, audioBase64: null, mime, fileName });
                return;
              }
              if (bff && bff.ok && bff.transcript) {
                if (levelRef && typeof levelRef.invokeMethodAsync === "function")
                  levelRef.invokeMethodAsync("OnSpeechStatus", "");
                resolve({ transcript: bff.transcript, mime, fileName });
                return;
              }
            } catch { /* fall back to SignalR base64 */ }
            if (levelRef && typeof levelRef.invokeMethodAsync === "function")
              levelRef.invokeMethodAsync("OnSpeechStatus", "");
            const buf = await blob.arrayBuffer();
            resolve({
              audioBase64: bytesToBase64(new Uint8Array(buf)),
              mime,
              fileName
            });
          } catch (err) {
            if (levelRef && typeof levelRef.invokeMethodAsync === "function") {
              try { levelRef.invokeMethodAsync("OnSpeechStatus", ""); } catch { /* ignore */ }
            }
            reject(err);
          }
        };

        listenAbort = (opts) => finish(opts || {});

        const tick = setInterval(() => {
          const now = Date.now();
          const elapsed = now - startedAt;
          let displayLevel = timedOnly ? (elapsed % 1000 < 500 ? 0.25 : 0.1) : 0;
          if (!timedOnly) {
            try {
              if (ctx && ctx.state === "suspended")
                ctx.resume().catch(() => {});
              analyser.getByteTimeDomainData(data);
              let sum = 0;
              for (let i = 0; i < data.length; i++) {
                const v = (data[i] - 128) / 128;
                sum += v * v;
              }
              const rms = Math.sqrt(sum / data.length);
              const pastEcho = elapsed >= vadEchoTailMs;
              if (pastEcho && elapsed < vadEchoTailMs + 500) {
                samples += 1;
                noiseFloor = ((noiseFloor * (samples - 1)) + rms) / samples;
              }
              const threshold = Math.max(0.02, Math.min(0.08, noiseFloor * 2.8 + 0.01));
              if (pastEcho && rms > threshold) {
                heardSpeech = true;
                lastLoudAt = now;
              }
              displayLevel = Math.min(1, rms / Math.max(threshold * 2.2, 0.05));
            } catch {
              // continue as timed recording
            }
          }
          reportLevel(displayLevel, heardSpeech && (now - Math.max(lastLoudAt, lastWordsAt)) < silenceMs);

          // End on trailing silence only after we actually heard the speaker.
          // Do not treat "thinking time" as end-of-turn — interviews pause
          // before answering. noSpeechMs / I'm-done still stop an empty take.
          const quietFor = now - Math.max(lastLoudAt, lastWordsAt);
          const pauseMs = elapsed >= windDownMs ? windDownSilenceMs : silenceMs;
          const pausedLongEnough = !timedOnly && heardSpeech && elapsed >= minMs && quietFor >= pauseMs;
          const limitMs = timedOnly ? timedOnlyMs : heardSpeech ? maxMs : noSpeechMs;
          if (elapsed >= limitMs || pausedLongEnough)
            finish({});
        }, 100);
      });
    }
  };
})();
window.__storytimeSpeechLoaded = true;
window.storytimeBindSpeechAliases();
} catch (err) {
  console.error("storytime speech.js failed to initialize", err);
  window.__storytimeSpeechLoaded = false;
}

/**
 * Start hardware in the same JS turn as the tap. Keep the stream — do not
 * stop tracks here. Blazor's later storytimeAcquireMic awaits this promise.
 */
(function () {
  window.storytimeHasRecentMicGesture = function storytimeHasRecentMicGesture(maxMs) {
    try {
      const at = Number(sessionStorage.getItem("storytime.micGestureAt") || 0);
      return at > 0 && (Date.now() - at) < (maxMs || 20000);
    } catch {
      return false;
    }
  };

  window.storytimeInvalidateMicSession = function storytimeInvalidateMicSession(preservePending) {
    const api = window.storytimeSpeech;
    if (api && typeof api.invalidateInFlightSession === "function")
      return api.invalidateInFlightSession({ preservePending: !!preservePending });
    return false;
  };

  window.storytimeWarmupMic = function storytimeWarmupMic() {
    try { sessionStorage.setItem("storytime.micGestureAt", String(Date.now())); } catch { /* ignore */ }
    const api = window.storytimeSpeech;
    if (api && typeof api.warmup === "function") {
      api.warmup();
      return;
    }
    try { if (api && api.unlock) api.unlock(); } catch { /* ignore */ }
    if (window.storytimePermissions)
      window.storytimePermissions.requestNotificationsIfNeeded();
    if (!api || typeof api.ensureMic !== "function") return;
    try {
      Promise.resolve(api.ensureMic())
        .then(() => ({ ok: true }))
        .catch(() => ({ ok: false }));
    } catch { /* ignore */ }
  };

  /**
   * For #181: which "turn the mic back on" steps to show first. Chrome on iPad/iPhone (CriOS) is the main case.
   * iPadOS browsers often send a Mac desktop UA ("Request desktop website" is the iPad default), so a Mac
   * platform with more than one touch point is iOS; Chrome there may drop CriOS from the UA but still
   * injects window.__gCrWeb.
   */
  window.storytimeMicPlatform = function storytimeMicPlatform() {
    try {
      const ua = navigator.userAgent || "";
      const plat = navigator.platform || "";
      const touch = (navigator.maxTouchPoints || 0) > 1;
      const ios = /iPad|iPhone|iPod/.test(ua) || ((/Mac/.test(plat) || /Macintosh/.test(ua)) && touch);
      if (ios) {
        if (/CriOS\//.test(ua) || typeof window.__gCrWeb !== "undefined") return "ios-chrome";
        if (/FxiOS\/|EdgiOS\/|OPiOS\/|OPT\//.test(ua)) return "ios-other";
        return "ios-safari";
      }
      if (/Android/.test(ua)) return "other";
      if (/Edg\//.test(ua)) return "desktop-edge";
      if (/Firefox\//.test(ua)) return "desktop-firefox";
      if (/Chrome\/|Chromium\//.test(ua)) return "desktop-chrome";
      if (/Macintosh/.test(ua) && /Safari\//.test(ua)) return "desktop-safari";
    } catch { /* ignore */ }
    return "other";
  };

  /**
   * Follow-up to #181 (QA note 13675): when the blocked-mic panel opens, bring Try again (and Type my answers) into
   * view instead of leaving them below the fold (phones with elder mode on: the card sits 1-2 screens down).
   * - Nothing moves when Try again and the whole button row are already between the sticky header and the bottom nav.
   * - On the page: prefer the card's top edge at the top of the view when Try again still fits under it, otherwise
   *   put the button row at the bottom (Try again alone when the row is taller than the view).
   * - In the #167 sheet (its own scroll, Close pinned at the bottom): scroll the sheet, keeping step 1 in view when
   *   Try again still fits with it. On short landscape phones the buttons column is sticky, so the sheet scrolls
   *   only as far as step 1 needs (QA note 13693, 568x320).
   * - Smooth, or instant under prefers-reduced-motion. A wheel, touch, pointer or key press while a smooth scroll runs
   *   stops it, on the page and in the sheet, so a user who starts scrolling is never fought.
   * Follow-up to #181 (QA note 13693):
   * - The caller runs it once, after the panel has its final steps (the platform is known before the first render),
   *   so there is a single scroll against the final layout: no overshoot and snap-back.
   * - The top limit is the bottom of every sticky / fixed bar at the top of the screen plus a margin (740x360 left
   *   Try again partly under the 44px top bar).
   * - mode "retry" (after a failed Try again): the least scroll that shows the buttons, not the first-open alignment.
   * Follow-up to #181 (QA note 13720): the thing that must stay in view is the whole action group (Try again,
   * Reload page and Type my answers instead), measured between the sticky top bar and the bottom nav (or, in the
   * sheet, the pinned Close button). A failed retry adds the "still blocked" line and pushes the group down ~85px
   * while Try again itself can stay in view, so "Try again is visible" no longer ends the check.
   * - focusSelector (the Reload page button after a failed retry): focus moves only after the group has been scrolled
   *   into view (instantly, so there is no frame where the focused button is under the nav), and never to a button
   *   that is still covered (Try again gets it then).
   */
  window.storytimeRevealMicHelp = function storytimeRevealMicHelp(el, mode, focusSelector) {
    try {
      if (!el || !el.isConnected) return false;
      let root = el.classList && el.classList.contains("mic-blocked-help") ? el : el.querySelector(".mic-blocked-help");
      // Follow-up to #181 (QA note 13746, item 1): the mic-check card without the blocked panel (no microphone found,
      // Allow the microphone) reveals its own button row, Type my answers included.
      if (!root && el.classList && el.classList.contains("interview-miccheck") && el.querySelector(".interview-phone__actions")) root = el;
      if (!root) return false;
      const reduce = !!window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
      const retryOnly = mode === "retry";
      // Asked to focus a button: scroll first and instantly, so focus never lands on a covered button mid-scroll.
      const behavior = reduce || focusSelector ? "auto" : "smooth";
      const PAD = 8;
      const HEADER_GAP = 12;
      // Short landscape sheet: the intro sentence keeps INTRO_EDGE px of the sheet's top inset, and step 1 must still show
      // INTRO_STEP_PEEK px (a line or two) for the intro to win over scrolling all of step 1 into view.
      const INTRO_EDGE = 2;
      const INTRO_STEP_PEEK = 44;
      const shown = (n) => !!n && n.isConnected && n.getClientRects().length > 0;
      // A wheel, touch, pointer or key press while the smooth scroll runs stops it where it is.
      const stopOnUserInput = (scroller) => {
        if (behavior !== "smooth") return;
        const evs = ["wheel", "touchstart", "pointerdown", "mousedown", "keydown"];
        let timer = 0;
        const done = () => {
          clearTimeout(timer);
          for (const e of evs) window.removeEventListener(e, stop, true);
        };
        const stop = () => {
          done();
          try {
            if (scroller) scroller.scrollTo({ top: scroller.scrollTop, left: 0, behavior: "auto" });
            else window.scrollTo({ top: window.scrollY, left: 0, behavior: "auto" });
          } catch { /* ignore */ }
        };
        for (const e of evs) window.addEventListener(e, stop, { capture: true, passive: true });
        timer = setTimeout(done, 1200);
      };
      // The lowest bottom edge of a sticky / fixed bar pinned at the top of the screen (the site header, .rail on phones).
      const topChromeBottom = () => {
        let bottom = 0;
        const cands = document.querySelectorAll(".rail, .landing-chrome, .auth-chrome, body > header, .page > header");
        for (const n of cands) {
          if (!shown(n) || root.contains(n) || n.contains(root)) continue;
          const cs = getComputedStyle(n);
          if (cs.display === "none" || cs.visibility === "hidden") continue;
          if (cs.position !== "sticky" && cs.position !== "fixed") continue;
          const r = n.getBoundingClientRect();
          // Only bars at the top: a sticky aside that is a full-height column (desktop rail) is not a top bar.
          if (r.top > 1 || r.height <= 0 || r.height > window.innerHeight * 0.5) continue;
          bottom = Math.max(bottom, r.bottom);
        }
        return bottom;
      };
      // Focus the requested button once the group is in place, if it is really inside the visible area.
      const focusWithin = (top, bottom, retry) => {
        if (!focusSelector) return;
        try {
          const want = root.querySelector(focusSelector);
          const inside = (n) => {
            if (!shown(n)) return false;
            const b = n.getBoundingClientRect();
            // 1px of slack: a scroll lands on device pixels, and the bounds already carry an 8px margin.
            return b.top >= top - 1 && b.bottom <= bottom + 1;
          };
          const target = inside(want) ? want : inside(retry) ? retry : null;
          if (target && typeof target.focus === "function") target.focus({ preventScroll: true });
        } catch { /* focus is a convenience */ }
      };
      const run = () => {
        // A hidden copy (display: none under the chip, or a closed sheet) is skipped. In the short landscape sheet the panel
        // is display: contents (no box of its own), so there Try again being shown is what counts (QA note 13693).
        const contents = getComputedStyle(root).display === "contents";
        if (!contents && !shown(root)) return;
        const retry = root.querySelector(".mic-blocked-help__retry") || root.querySelector(".interview-phone__actions > .btn");
        if (!shown(retry)) return;
        const actions = root.querySelector(".mic-blocked-help__actions") || root.querySelector(".interview-phone__actions") || retry;
        // Follow-up to #181 (QA note 13746, item 1): the group is every shown button in it as well as its own box (a
        // wrapped or overflowing button still counts), so "in view" means Try again, Reload page and Type my answers
        // are all fully in view, and the scroll target reaches the lowest of them.
        const groupRect = () => {
          const b = actions.getBoundingClientRect();
          let top = b.top, bottom = b.bottom;
          for (const n of actions.querySelectorAll(".btn")) {
            if (!shown(n)) continue;
            const nb = n.getBoundingClientRect();
            top = Math.min(top, nb.top);
            bottom = Math.max(bottom, nb.bottom);
          }
          return { top, bottom, height: bottom - top };
        };
        // Follow-up to #181 (QA note 13746, item 2): in the short landscape sheet the buttons and the "still blocked"
        // line are one sticky box (.mic-blocked-help__side).
        const side = root.querySelector(".mic-blocked-help__side");
        const sheet = root.closest(".interview-mic-chip__detail");
        if (sheet) {
          const sr = sheet.getBoundingClientRect();
          const close = sheet.querySelector(".interview-mic-chip__close");
          const cr = shown(close) ? close.getBoundingClientRect() : null;
          // The sticky Close button (and its 0.5rem halo) covers the bottom of the sheet's scroll area.
          const top = sr.top + PAD;
          const bottom = (cr && cr.top > sr.top ? cr.top : sr.bottom) - PAD;
          const r = retry.getBoundingClientRect();
          const a = groupRect();
          const retryIn = r.top >= top && r.bottom <= bottom;
          const step1 = root.querySelector(".mic-blocked-help__steps li");
          const s1 = shown(step1) ? step1.getBoundingClientRect() : null;
          const s1In = !s1 || (s1.top >= top && s1.bottom <= sheet.getBoundingClientRect().bottom - PAD);
          const stickyRow = getComputedStyle(actions).position === "sticky" || (!!side && getComputedStyle(side).position === "sticky");
          let dy;
          if (stickyRow) {
            // Short landscape: the buttons column stays put while the sheet scrolls, so scroll only as far as step 1
            // needs (its bottom above the sheet's bottom edge), never past its top.
            if (retryIn && s1In) return focusWithin(top, bottom, retry);
            // After a failed Try again the group is pinned and in view, so nothing moves (the sheet keeps its place).
            if (retryOnly && retryIn) return focusWithin(top, bottom, retry);
            const sb = sr.bottom - PAD;
            dy = s1 ? s1.bottom - sb : 0;
            if (s1 && s1.top - dy < top) dy = s1.top - top;
            // Follow-up to #181 (QA note 13720, 568x320): do not scroll the intro sentence's top out of the sheet while step 1
            // still starts in view (at least INTRO_STEP_PEEK of it) with the smaller scroll.
            const intro = sheet.querySelector(".interview-mic-chip__text");
            if (s1 && shown(intro) && dy > 0) {
              const keep = Math.max(0, intro.getBoundingClientRect().top - (sr.top + INTRO_EDGE));
              if (keep < dy && s1.top - keep <= sb - INTRO_STEP_PEEK) dy = keep;
            }
          } else {
            if (retryIn && a.top >= top && a.bottom <= bottom) return focusWithin(top, bottom, retry);
            // Follow-up to #181 (QA note 13720): the whole action group comes first (step 1's top may scroll out when
            // the sheet is too short for both), Try again always stays in view.
            dy = Math.max(r.bottom - bottom, a.bottom - bottom);
            if (r.top - dy < top) dy = r.top - top;
          }
          if (Math.abs(dy) < 1) return focusWithin(top, bottom, retry);
          stopOnUserInput(sheet);
          sheet.scrollBy({ top: dy, left: 0, behavior });
          return focusWithin(top, bottom, retry);
        }
        const nav = document.querySelector(".mobile-bottom-nav");
        const navShown = shown(nav) && nav.getBoundingClientRect().height > 0;
        const chrome = topChromeBottom();
        const top = (chrome > 0 ? chrome + HEADER_GAP : 0) + PAD;
        const bottom = (navShown ? Math.min(window.innerHeight, nav.getBoundingClientRect().top) : window.innerHeight) - PAD;
        const r = retry.getBoundingClientRect();
        const a = groupRect();
        const retryIn = r.top >= top && r.bottom <= bottom;
        const rowFits = a.height <= bottom - top;
        // Nothing moves when the whole action group is in view (or, when it cannot all fit, when Try again is).
        if (retryIn && (!rowFits || (a.top >= top && a.bottom <= bottom))) return focusWithin(top, bottom, retry);
        // Follow-up to #181 (QA note 13732, item 4): after a failed Try again, a group that is already fully on screen
        // (below the sticky header, above the bottom nav, inside the viewport) is left where it is, even when it sits
        // inside the 8px / 12px margins the scroll aims for. At 1024x1366 the first retry scrolled the page although
        // the whole group was in view.
        const visTop = chrome > 0 ? chrome : 0;
        const visBottom = navShown ? Math.min(window.innerHeight, nav.getBoundingClientRect().top) : window.innerHeight;
        // 1px of slack: layout lands on fractions of a pixel (a group ending at 1490.3 in a 1490px window is fully on screen).
        if (retryOnly && rowFits && a.top >= visTop - 1 && a.bottom <= visBottom + 1) return focusWithin(top, bottom, retry);
        const target = rowFits ? a : r;
        let dy = target.bottom - bottom; // bottom-align the buttons
        // Prefer the card's own top edge at the top of the view when Try again still fits underneath it.
        const card = root.closest(".interview-miccheck") || root;
        const cardTop = card.getBoundingClientRect().top;
        const dyCard = cardTop - top;
        if (!retryOnly && dyCard > 0 && r.bottom - dyCard <= bottom && (!rowFits || a.bottom - dyCard <= bottom)) dy = dyCard;
        if (target.top - dy < top) dy = target.top - top; // the top edge of the buttons wins over the bottom
        // The page cannot scroll past its end: aim no further than it can go, so a smooth scroll never overshoots.
        const maxY = Math.max(0, document.documentElement.scrollHeight - window.innerHeight);
        if (window.scrollY + dy > maxY) dy = maxY - window.scrollY;
        if (window.scrollY + dy < 0) dy = -window.scrollY;
        if (Math.abs(dy) < 1) return focusWithin(top, bottom, retry);
        stopOnUserInput(null);
        window.scrollBy({ top: dy, left: 0, behavior });
        focusWithin(top, bottom, retry);
      };
      requestAnimationFrame(() => requestAnimationFrame(run));
      return true;
    } catch { return false; }
  };

  window.storytimeMicPermission = async function storytimeMicPermission() {
    const api = window.storytimeSpeech;
    if (api && typeof api.queryMicPermission === "function")
      return await api.queryMicPermission();
    return "unknown";
  };

  window.storytimeAcquireMic = async function storytimeAcquireMic() {
    const api = window.storytimeSpeech;
    if (api && typeof api.acquire === "function") {
      await api.acquire();
      return;
    }
    if (!api || typeof api.ensureMic !== "function") {
      throw new Error("Microphone access needs a secure page (https or localhost). Try Chrome or Edge.");
    }
    await api.ensureMic();
  };
})();
