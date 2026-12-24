/**
 * LiveKit-based Aria interview session (open-source WebRTC voice stack).
 * Falls back is handled by Interview.razor when the token endpoint returns Enabled=false.
 */
window.storytimeLiveKit = (() => {
  let room = null;
  let active = false;
  let statusHandler = null;

  const emit = (phase, detail) => {
    if (typeof statusHandler === "function") {
      try { statusHandler({ phase, detail: detail || null }); } catch { /* ignore */ }
    }
  };

  const ensureClient = async () => {
    if (window.LivekitClient) return window.LivekitClient;
    // Official browser SDK — mic, playback, reconnect, Safari Autoplays handled here.
    await new Promise((resolve, reject) => {
      const s = document.createElement("script");
      s.src = "https://cdn.jsdelivr.net/npm/livekit-client@2.9.9/dist/livekit-client.umd.min.js";
      s.onload = resolve;
      s.onerror = () => reject(new Error("Could not load livekit-client"));
      document.head.appendChild(s);
    });
    if (!window.LivekitClient) throw new Error("livekit-client failed to initialize");
    return window.LivekitClient;
  };

  return {
    onStatus(handler) {
      statusHandler = handler;
    },

    async start(connection) {
      await this.stop();
      if (!connection || !connection.url || !connection.token) {
        throw new Error("LiveKit connection is not configured");
      }
      const LK = await ensureClient();
      room = new LK.Room({
        adaptiveStream: true,
        dynacast: true,
        audioCaptureDefaults: {
          autoGainControl: true,
          echoCancellation: true,
          noiseSuppression: true
        }
      });

      room.on(LK.RoomEvent.TrackSubscribed, (track) => {
        if (track.kind === LK.Track.Kind.Audio) {
          const el = track.attach();
          el.autoplay = true;
          el.playsInline = true;
          document.body.appendChild(el);
          emit("speaking", "Aria is on the line");
          el.play().catch(() => { /* gesture already unlocked by Start tap */ });
        }
      });
      room.on(LK.RoomEvent.TrackUnsubscribed, (track) => {
        track.detach().forEach((el) => el.remove());
      });
      room.on(LK.RoomEvent.Disconnected, () => {
        active = false;
        emit("paused", "Disconnected");
      });
      room.on(LK.RoomEvent.ParticipantConnected, (p) => {
        if (p.isAgent) emit("listening", "Aria joined");
      });

      emit("thinking", "Connecting…");
      await room.connect(connection.url, connection.token);
      await room.localParticipant.setMicrophoneEnabled(true);
      active = true;
      emit("listening", "Connected — talk with Aria");
      if (window.storytimePermissions) window.storytimePermissions.requestNotificationsIfNeeded();
      return true;
    },

    async stop() {
      active = false;
      if (!room) return;
      try {
        room.localParticipant.setMicrophoneEnabled(false);
      } catch { /* ignore */ }
      try {
        await room.disconnect(true);
      } catch { /* ignore */ }
      room = null;
      emit("paused", null);
    },

    isActive() {
      return active;
    }
  };
})();
