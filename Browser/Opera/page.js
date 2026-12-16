// KnobFlyout YT-Bridge (Chrome) – läuft in der Seite (world: MAIN) und hat so direkten Zugriff auf die
// Player-API von YouTube (setVolume/mute). Mit der Erweiterung spricht es über content.js per DOM-Ereignis.
(() => {
  const TO_EXT = "knobflyout-ytb-out";
  const FROM_EXT = "knobflyout-ytb-in";
  let last = "";
  let lastError = 0;

  function send(msg) {
    document.dispatchEvent(new CustomEvent(TO_EXT, { detail: JSON.stringify(msg) }));
  }

  // Fehler landen in knob_service.log (höchstens einer pro Minute)
  function report(e) {
    const now = Date.now();
    if (now - lastError < 60000) return;
    lastError = now;
    send({ type: "error", message: String((e && e.message) || e) });
  }

  // Das spielende Video samt Player (Video-Seite, Shorts, Miniplayer); ohne spielendes Video das erste
  // mit Player. Vorschauen beim Überfahren von Vorschaubildern zählen nicht.
  function current() {
    let first = null;
    for (const v of document.querySelectorAll("video")) {
      if (v.closest("ytd-video-preview, #inline-preview-player")) continue;
      const p = v.closest(".html5-video-player");
      if (!p || typeof p.setVolume !== "function") continue;
      if (!v.paused && !v.ended) return { v, p };
      if (!first) first = { v, p };
    }
    return first;
  }

  function state() {
    const c = current();
    if (!c) return null;
    const md = navigator.mediaSession && navigator.mediaSession.metadata;
    const vd = typeof c.p.getVideoData === "function" ? c.p.getVideoData() : null;
    const live = !!(vd && vd.isLive);
    const dur = c.p.getDuration();
    const art = md && md.artwork && md.artwork.length ? md.artwork[md.artwork.length - 1].src : null;
    return {
      site: "YouTube",
      volume: c.p.getVolume(),
      muted: c.p.isMuted(),
      // getPlayerState() liefert während Werbung -1, deshalb das video-Element fragen
      playing: !c.v.paused && !c.v.ended,
      title: (md && md.title) || document.title,
      artist: (md && md.artist) || (vd && vd.author) || "",
      // Vorschaubild fürs Flyout, wenn KnobFlyout diesen Tab zeigt
      art: vd && vd.video_id ? "https://i.ytimg.com/vi/" + vd.video_id + "/mqdefault.jpg" : art ? String(art) : null,
      // Zeitleiste fürs Flyout (KnobFlyout rechnet beim Spielen selbst weiter)
      pos: c.p.getCurrentTime(),
      dur: live || !isFinite(dur) ? 0 : dur,
      live,
      rate: c.v.playbackRate,
    };
  }

  // Vorspulen (Skip-Hotkey gehalten): Tempo am Video setzen (die Player-API kennt nur bis 2×), 0 = wieder wie vorher.
  // Pausiert → rated: false, KnobFlyout skippt dann weiter. Livestream: spult auch vor (holt den Puffer auf, auch auf Live);
  // ist kaum noch etwas gepuffert, wieder das alte Tempo, sonst stockt er
  const LIVE_MIN_AHEAD = 1; // Sekunden Puffer
  let rateBefore = null, rateVideo = null, rateGuard = 0;
  function ahead(v) {
    const b = v.buffered;
    for (let i = b.length - 1; i >= 0; i--) if (b.start(i) <= v.currentTime + 0.1) return b.end(i) - v.currentTime;
    return 0;
  }
  function stopGuard() {
    if (rateGuard) clearInterval(rateGuard);
    rateGuard = 0;
  }
  function rateTo(c, speed, st) {
    stopGuard();
    if (!(speed > 0)) {
      if (rateVideo && rateBefore != null) rateVideo.playbackRate = rateBefore;
      rateBefore = rateVideo = null;
      return { ...st(), rated: true };
    }
    const vd = typeof c.p.getVideoData === "function" ? c.p.getVideoData() : null;
    const live = !!(vd && vd.isLive);
    const dur = c.p.getDuration();
    if ((!live && (!isFinite(dur) || dur <= 0)) || c.v.paused || c.v.ended) return { ...st(), rated: false };
    const v = c.v;
    if (rateVideo !== v) { rateBefore = v.playbackRate; rateVideo = v; }
    v.playbackRate = speed;
    if (live)
      rateGuard = setInterval(() => {
        if (rateVideo !== v) return stopGuard();
        if (ahead(v) < LIVE_MIN_AHEAD) { v.playbackRate = rateBefore != null ? rateBefore : 1; stopGuard(); }
      }, 200);
    return { ...st(), rated: true };
  }

  // Zustand ohne Position: die ändert sich beim Spielen ständig, gemeldet wird nur bei echten Änderungen (und nach Sprüngen)
  function keyOf(s) {
    if (!s) return "null";
    const { pos, ...rest } = s;
    return JSON.stringify(rest);
  }

  // Zu Live springen („Skip vor“ gehalten): nur bei Livestreams, die gerade hinter Live liegen (wie „LIVE“ im Player) →
  // wentlive: true; liegt er schon auf Live: false (KnobFlyout spult dann vor). Abstand zum Live-Punkt aus der Player-API
  // (getProgressState); auf Live pendelt er mit jedem neuen Segment zwischen 0 und ~15 s (isAtLiveHead flackert deshalb),
  // erst ab YT_LIVE_SLACK gilt „hinter Live“. Während Werbung gehören die Werte zur Werbung → kein Sprung
  const YT_LIVE_SLACK = 25;
  function liveProgress(c) {
    const vd = typeof c.p.getVideoData === "function" ? c.p.getVideoData() : null;
    const ad = c.p.classList && (c.p.classList.contains("ad-showing") || c.p.classList.contains("ad-interrupting"));
    if (!(vd && vd.isLive) || ad || typeof c.p.getProgressState !== "function") return null;
    const ps = c.p.getProgressState();
    return ps && isFinite(ps.seekableEnd) && isFinite(ps.current) ? ps : null;
  }
  function goLive(c, st) {
    const ps = liveProgress(c);
    if (!ps || !(ps.seekableEnd - ps.current > YT_LIVE_SLACK)) return { ...st(), wentlive: false };
    c.p.seekToLiveHead ? c.p.seekToLiveHead() : c.p.seekTo(ps.seekableEnd, true);
    if (c.v.paused || c.v.ended) c.p.playVideo();
    return { ...st(), wentlive: true };
  }

  // Sprung um by Sekunden über den Player (seekTo puffert wie die Pfeiltasten); Livestream im Bereich, in den man springen kann
  function seek(c, by) {
    if (!isFinite(by)) return { ...state(), seeked: false };
    // Livestream: innerhalb des Bereichs, in den man springen kann (vorwärts höchstens bis 2 s vor den Live-Punkt)
    const lp = liveProgress(c);
    if (lp) {
      const start = isFinite(lp.seekableStart) ? lp.seekableStart : 0;
      const pos = Math.max(start, Math.min(lp.seekableEnd - 2, lp.current + by));
      const moved = by < 0 ? pos < lp.current : pos > lp.current;
      if (moved) c.p.seekTo(pos, true);
      return { ...state(), seeked: true, pos: moved ? pos : lp.current, dur: 0 };
    }
    const dur = c.p.getDuration();
    const live = typeof c.p.getVideoData === "function" && c.p.getVideoData().isLive;
    if (live || !isFinite(dur) || dur <= 0) return { ...state(), seeked: false };
    const pos = Math.max(0, Math.min(dur - 0.25, c.p.getCurrentTime() + by));
    c.p.seekTo(pos, true);
    return { ...state(), seeked: true, pos, dur };
  }

  function push() {
    let s = null;
    try { s = state(); } catch (e) { report(e); return; }
    const key = keyOf(s);
    if (key === last) return;
    last = key;
    send({ type: "state", state: s });
  }

  document.addEventListener(FROM_EXT, (e) => {
    let m;
    try { m = JSON.parse(e.detail); } catch (err) { return; }
    if (m.type === "resync") { last = ""; push(); return; } // Hintergrund neu gestartet
    if (m.type !== "cmd") return;
    let s = null;
    try {
      const c = current();
      if (c && m.op === "seek") s = seek(c, Number(m.value));
      else if (c && m.op === "seekto") s = seek(c, Number(m.value) - c.p.getCurrentTime());
      else if (c && m.op === "rate") s = rateTo(c, Number(m.value), state);
      else if (c && m.op === "golive") s = goLive(c, state);
      else if (c) {
        if (m.op === "set") c.p.setVolume(Math.max(0, Math.min(100, Math.round(m.value))));
        else if (m.op === "mute") m.value ? c.p.mute() : c.p.unMute();
        else if (m.op === "play") c.p.playVideo();
        else if (m.op === "pause") c.p.pauseVideo();
        else if (m.op === "toggle") { if (!c.v.paused && !c.v.ended) c.p.pauseVideo(); else c.p.playVideo(); }
        else if (m.op === "next") c.p.nextVideo();
        else if (m.op === "prev") c.p.previousVideo();
        s = state();
      }
    } catch (err) {
      s = null;
      report(err);
    }
    if (s) last = keyOf(s);
    send({ type: "res", rid: m.rid, state: s });
  });

  // Mehrere Ereignisse kurz hintereinander (play, playing, volumechange …) → eine Abfrage; force = auch ohne Änderung melden
  let pending = 0, force = false;
  function schedule(forceSend) {
    if (forceSend) force = true;
    if (pending) return;
    pending = setTimeout(() => {
      pending = 0;
      if (force) { force = false; last = ""; }
      push();
    }, 50);
  }

  // Player nur bei Ereignissen abfragen statt dauernd (stört YouTube und andere Erweiterungen am wenigsten).
  // Medien-Ereignisse steigen nicht auf → in der Capture-Phase am Dokument mithören.
  for (const ev of ["play", "playing", "pause", "ended", "emptied", "volumechange", "loadedmetadata", "durationchange", "ratechange"])
    document.addEventListener(ev, () => schedule(false), true);
  // Gesprungen: neue Position melden (sonst nur bei Änderungen ohne Position)
  document.addEventListener("seeked", () => schedule(true), true);
  setInterval(push, 2000); // Titelwechsel und alles ohne Ereignis
  push();
})();
