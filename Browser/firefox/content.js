// KnobFlyout Browser-Bridge – läuft in jedem Frame jeder Seite, wird aber nur auf erkannten Seiten aktiv
// (YouTube, Twitch, TikTok, Instagram, Netflix, Prime Video, Disney+, Eurosport, discovery+, Crunchyroll, Joyn, Jellyfin; Erkennung in sites.js, weitere Seiten in hosters.js).
// YouTube: wrappedJSObject gibt direkten Zugriff auf die Player-API der Seite (setVolume/mute), ohne ein Skript
// in die Seite einzuschleusen. Andere Seiten: video.volume/muted direkt am Element.
(() => {
  const youtube = KnobSites.byHost() === "YouTube";
  let port = null;
  let last = "";
  let lastError = 0;
  let unknownSent = false;

  // Fehler landen in knob_service.log (höchstens einer pro Minute)
  function report(e) {
    const now = Date.now();
    if (!port || now - lastError < 60000) return;
    lastError = now;
    port.postMessage({ type: "error", message: String((e && e.message) || e) });
  }

  // YouTube: das spielende Video samt Player (Video-Seite, Shorts, Miniplayer); ohne spielendes Video das erste
  // mit Player. Vorschauen beim Überfahren von Vorschaubildern zählen nicht.
  function ytCurrent() {
    let first = null;
    for (const v of document.querySelectorAll("video")) {
      if (v.closest("ytd-video-preview, #inline-preview-player")) continue;
      const box = v.closest(".html5-video-player");
      const p = box && box.wrappedJSObject;
      if (!p || typeof p.setVolume !== "function") continue;
      if (!v.paused && !v.ended) return { v, p };
      if (!first) first = { v, p };
    }
    return first;
  }

  function ytState() {
    const c = ytCurrent();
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
    // seekToLiveHead hängt den Player in Firefox oft auf (danach keine Daten mehr) → ans Ende des Live-Bereichs, 2 s davor,
    // damit er nicht erst aufs nächste Segment wartet
    c.p.seekTo(Math.max(ps.current, ps.seekableEnd - 2), true);
    if (c.v.paused || c.v.ended) c.p.playVideo();
    return { ...st(), wentlive: true };
  }

  // Sprung um by Sekunden über den Player (seekTo puffert wie die Pfeiltasten); Livestream im Bereich, in den man springen kann
  function ytSeek(c, by) {
    if (!isFinite(by)) return { ...ytState(), seeked: false };
    // Livestream: innerhalb des Bereichs, in den man springen kann (vorwärts höchstens bis 2 s vor den Live-Punkt)
    const lp = liveProgress(c);
    if (lp) {
      const start = isFinite(lp.seekableStart) ? lp.seekableStart : 0;
      const pos = Math.max(start, Math.min(lp.seekableEnd - 2, lp.current + by));
      const moved = by < 0 ? pos < lp.current : pos > lp.current;
      if (moved) c.p.seekTo(pos, true);
      return { ...ytState(), seeked: true, pos: moved ? pos : lp.current, dur: 0 };
    }
    const dur = c.p.getDuration();
    const live = typeof c.p.getVideoData === "function" && c.p.getVideoData().isLive;
    if (live || !isFinite(dur) || dur <= 0) return { ...ytState(), seeked: false };
    const pos = Math.max(0, Math.min(dur - 0.25, c.p.getCurrentTime() + by));
    c.p.seekTo(pos, true);
    return { ...ytState(), seeked: true, pos, dur };
  }

  function ytCommand(m) {
    const c = ytCurrent();
    if (!c) return null;
    if (m.op === "seek") return ytSeek(c, Number(m.value));
    if (m.op === "seekto") return ytSeek(c, Number(m.value) - c.p.getCurrentTime());
    if (m.op === "rate") return rateTo(c, Number(m.value), ytState);
    if (m.op === "golive") return goLive(c, ytState);
    if (m.op === "set") c.p.setVolume(Math.max(0, Math.min(100, Math.round(m.value))));
    else if (m.op === "mute") m.value ? c.p.mute() : c.p.unMute();
    else if (m.op === "play") c.p.playVideo();
    else if (m.op === "pause") c.p.pauseVideo();
    else if (m.op === "toggle") { if (!c.v.paused && !c.v.ended) c.p.pauseVideo(); else c.p.playVideo(); }
    else if (m.op === "next") c.p.nextVideo();
    else if (m.op === "prev") c.p.previousVideo();
    return ytState();
  }

  const state = () => (youtube ? ytState() : KnobSites.state());
  const command = (m) => (youtube ? ytCommand(m) : KnobSites.command(m));

  function connect() {
    port = browser.runtime.connect({ name: "ytb" });
    port.onMessage.addListener((m) => {
      if (m.type !== "cmd") return;
      let s = null;
      try { s = command(m); } catch (e) { s = null; report(e); }
      if (s) last = keyOf(s);
      port.postMessage({ type: "res", rid: m.rid, state: s });
    });
  }

  function push() {
    if (!youtube && !KnobSites.detect()) {
      // Nur für den Test: Video auf einer nicht erkannten Seite einmal melden
      if (!unknownSent && KnobSites.unknownPlaying()) {
        unknownSent = true;
        browser.runtime.sendMessage({ type: "unknown", host: KnobSites.host, frame: window !== window.top });
      }
      return;
    }
    if (!port) connect();
    let s = null;
    try { s = state(); } catch (e) { report(e); return; }
    const key = keyOf(s);
    if (key === last) return;
    last = key;
    port.postMessage({ type: "state", state: s });
  }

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

  // Nur bei Ereignissen abfragen statt dauernd (stört die Seiten und andere Add-ons am wenigsten).
  // Medien-Ereignisse steigen nicht auf → in der Capture-Phase am Dokument mithören.
  for (const ev of ["play", "playing", "pause", "ended", "emptied", "volumechange", "loadedmetadata", "durationchange", "ratechange"])
    document.addEventListener(ev, () => schedule(false), true);
  // Gesprungen: neue Position melden (sonst nur bei Änderungen ohne Position)
  document.addEventListener("seeked", () => schedule(true), true);
  // Titelwechsel und alles ohne Ereignis – nur auf erkannten Seiten
  setInterval(() => { if (port) push(); }, 2000);
  push();
})();
