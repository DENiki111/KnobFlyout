// KnobFlyout Browser-Bridge – Seiten-Erkennung und Video-Steuerung für alle Seiten außer YouTube.
// Läuft im Content-Script (isolierte Welt); video.volume/muted lassen sich von dort direkt setzen.
// Datei ist in Browser/firefox, Browser/chrome und Browser/Opera identisch. Weitere Seiten stehen in hosters.js
// (nur in den Paketen auf GitHub); fehlt die Datei, gibt es nur die Seiten hier.
var KnobSites = (() => {
  const host = location.hostname.toLowerCase();
  const on = (domain) => host === domain || host.endsWith("." + domain);
  const extra = typeof KnobHosters !== "undefined" ? KnobHosters : null;

  // Seiten mit fester Adresse
  function byHost() {
    if (on("youtube.com") || on("youtube-nocookie.com")) return "YouTube";
    if (on("crunchyroll.com")) return "Crunchyroll";
    if (on("twitch.tv")) return "Twitch";
    if (on("tiktok.com")) return "TikTok";
    if (on("joyn.de") || on("joyn.at") || on("joyn.ch")) return "Joyn";
    if (on("netflix.com")) return "Netflix";
    if (on("primevideo.com")) return "Prime Video";
    if (on("disneyplus.com")) return "Disney+";
    if (on("instagram.com")) return "Instagram";
    if (/(^|\.)eurosport\.[a-z.]+$/.test(host)) return "Eurosport";
    if (/(^|\.)discoveryplus\.[a-z.]+$/.test(host)) return "discovery+";
    return extra ? extra.byHost(host) : null;
  }

  // Seite, in die ein Player-iframe eingebettet ist (Chrome: ancestorOrigins, Firefox: Referrer)
  function topHost() {
    if (window === window.top) return host;
    try {
      const a = location.ancestorOrigins;
      if (a && a.length) return new URL(a[a.length - 1]).hostname.toLowerCase();
    } catch (e) { /* egal */ }
    try { return document.referrer ? new URL(document.referrer).hostname.toLowerCase() : ""; } catch (e) { return ""; }
  }

  // Name fürs OSD (Seiten aus hosters.js können ihn anpassen)
  function displayName() {
    return extra ? extra.displayName(host, topHost, site) : site;
  }

  // Jellyfin läuft auf dem eigenen Server (beliebige Adresse): an der Web-Oberfläche erkennen
  function isJellyfin() {
    const app = document.querySelector('meta[name="application-name"]');
    if (app && /jellyfin/i.test(app.content)) return true;
    return !!document.querySelector("video.htmlvideoplayer");
  }

  // Prime Video läuft auch auf amazon.de/.com usw. als Overlay – nur dort, wo der Prime-Player auf der Seite ist
  // (Produktvideos im Shop zählen nicht)
  const amazon = /(^|\.)amazon\.(com|de|at|co\.uk|fr|it|es|nl|ca|co\.jp|com\.au)$/.test(host);
  const isPrime = () => !!document.querySelector('[class*="atvwebplayersdk"], .webPlayerSDKContainer, #dv-web-player');

  let site = byHost();
  let lastCheck = 0;

  // Seite erkannt? Seiten ohne feste Adresse (Jellyfin) erst nachsehen, wenn ein Video da ist, und höchstens alle 5 s
  function detect() {
    if (site) return site;
    const now = Date.now();
    if (now - lastCheck < 5000 || !document.querySelector("video")) return null;
    lastCheck = now;
    if (amazon) { if (isPrime()) site = "Prime Video"; return site; }
    if (isJellyfin()) site = "Jellyfin";
    else if (extra) site = extra.byPage();
    return site;
  }

  // Jellyfin zeigt die Lautstärke kubisch an (Element = (Wert/100)^3), die anderen linear
  const toElement = (pct) => (site === "Jellyfin" ? Math.pow(pct / 100, 3) : pct / 100);
  const fromElement = (vol) => (site === "Jellyfin" ? Math.cbrt(vol) * 100 : vol * 100);

  // Twitch merkt sich die Lautstärke selbst und stellt sie beim Stumm/Laut wieder her (setzt beim Stummschalten
  // video.volume auf 0) → dort über den eigenen Regler und Stumm-Knopf des Players gehen
  const twitchSlider = () => (site === "Twitch" ? document.querySelector('input[data-a-target="player-volume-slider"]') : null);
  const twitchMute = () => document.querySelector('button[data-a-target="player-mute-unmute-button"]');

  function setSlider(input, value) {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set.call(input, String(value));
    input.dispatchEvent(new Event("input", { bubbles: true }));
    input.dispatchEvent(new Event("change", { bubbles: true }));
  }

  const playing = (v) => !v.paused && !v.ended && v.readyState > 2;

  // Alle Videos, auch in offenen Shadow-Roots (falls ein Player sein Video dort versteckt). Die Suche geht durch die
  // ganze Seite → ohne Fund höchstens alle 10 s (z. B. Crunchyroll: Seite ohne Video, der Player läuft im iframe)
  let shadowMissAt = 0;
  function videos() {
    const found = [...document.querySelectorAll("video")];
    if (found.length || !site) return found;
    const now = Date.now();
    if (now - shadowMissAt < 10000) return found;
    const walk = (root) => {
      for (const el of root.querySelectorAll("*")) {
        if (!el.shadowRoot) continue;
        found.push(...el.shadowRoot.querySelectorAll("video"));
        walk(el.shadowRoot);
      }
    };
    walk(document);
    if (!found.length) shadowMissAt = now;
    return found;
  }

  // Diese Seiten starten jedes neue Video (nächstes Video im Feed, nächste Folge, Werbung) wieder mit dem eigenen
  // Wert → zuletzt per Knopf gesetzten Wert auf jedes neu startende Video übertragen
  const STICKY = ["TikTok", "Joyn", "Netflix", "Prime Video", "Disney+", "Instagram", "Eurosport", "discovery+"];
  const sticky = () => STICKY.includes(site);
  // Gemerkt wird der Wert des Knopfs und auch eine Änderung am Regler der Seite. TikTok benutzt dasselbe video-Element für
  // das nächste Video weiter (nur die Quelle wechselt) und setzt dabei seinen eigenen Wert → je Element UND Quelle übertragen;
  // was die Seite kurz nach dem Übertragen selbst setzt, wird wieder überschrieben (SITE_RESET_MS).
  let kept = null;      // { volume (0–1 am Element), muted }
  let keptVideo = null; // Video, auf dem der Wert zuletzt gesetzt wurde
  let keptSrc = "";     // dessen Quelle (neues Video im selben Element = neue Quelle)
  let appliedAt = 0;    // wann der Wert zuletzt übertragen wurde
  const SITE_RESET_MS = 1500;

  function applyKept(v) {
    if (kept.volume != null && Math.abs(v.volume - kept.volume) > 0.001) v.volume = kept.volume;
    if (kept.muted != null && v.muted !== kept.muted) v.muted = kept.muted;
  }

  function keep(v) {
    if (!sticky() || !kept || !playing(v) || (v === keptVideo && v.currentSrc === keptSrc)) return;
    keptVideo = v;
    keptSrc = v.currentSrc;
    appliedAt = Date.now();
    applyKept(v);
  }

  // Lautstärke am Video geändert: kurz nach dem Übertragen = die Seite setzt ihren Wert fürs neue Video → wieder unseren;
  // sonst hat man am Regler der Seite gedreht → diesen Wert merken (sonst sprang das nächste Video auf den alten zurück)
  function onVolumeChange(e) {
    const v = e.target;
    if (!sticky() || !kept || v !== keptVideo || v.currentSrc !== keptSrc) return;
    if (Date.now() - appliedAt < SITE_RESET_MS) { applyKept(v); return; }
    kept = { volume: v.volume, muted: v.muted };
  }
  if (typeof document !== "undefined" && typeof document.addEventListener === "function")
    document.addEventListener("volumechange", onVolumeChange, true);

  // Das spielende Video; sonst das erste geladene. Kleine Vorschauen (Twitch-Startseite) zählen nicht.
  function current() {
    let first = null;
    for (const v of videos()) {
      if (v.offsetWidth < 160 && v.offsetHeight < 90) continue;
      if (playing(v)) return v;
      if (!first && (v.currentSrc || v.src)) first = v;
    }
    return first;
  }

  // Vorschaubild der Seite (Media Session, das größte zuletzt) – fürs Flyout, wenn KnobFlyout diesen Tab zeigt
  function artOf(md) {
    if (!md || !md.artwork || !md.artwork.length) return null;
    const a = md.artwork[md.artwork.length - 1];
    return a && a.src ? String(a.src) : null;
  }

  // Ohne Media-Session-Bild: das Standbild des Videos (poster). Jellyfin meldet bei Videos im Browser absichtlich keine
  // Media Session und setzt dort das Hintergrundbild der Folge bzw. Serie als poster – in voller Größe, deshalb verkleinert.
  function posterOf(v) {
    const p = v.poster ? String(v.poster) : "";
    if (!/^https?:/i.test(p)) return null;
    if (site === "Jellyfin" && /\/Images\//i.test(p) && !/[?&]maxWidth=/i.test(p))
      return p + (p.includes("?") ? "&" : "?") + "maxWidth=480&quality=90";
    return p;
  }

  // Livestream: unendliche Dauer oder (Media Source, z. B. Twitch) eine riesige
  const MAX_VIDEO_SECONDS = 7 * 24 * 3600;
  const isLive = (v) => !isFinite(v.duration) || v.duration > MAX_VIDEO_SECONDS;
  // Live-Punkt = Ende des Bereichs, in den man springen kann
  function liveEdge(v) {
    const r = v.seekable;
    return r && r.length ? r.end(r.length - 1) : NaN;
  }
  // Abstand zum Live-Punkt, den der Player beim Spielen auf Live hält (Latenz, z. B. hls.js ~3 Segmente): kleinster gemessener.
  // Neu gemessen bei neuem Video oder neuer Quelle (Twitch behält beim Kanalwechsel das video-Element); nicht beim Vorspulen und
  // kurz danach (dann ist der Puffer aufgebraucht und der Abstand kleiner, als der Player ihn sonst hält)
  const LAG_PAUSE_AFTER_RATE = 15000; // ms
  let lagVideo = null, lagSrc = "", lag = null, rateEndedAt = 0;
  function trackLag(v) {
    if (!isLive(v) || !playing(v)) return;
    const behind = liveEdge(v) - v.currentTime;
    if (!isFinite(behind) || behind < 0) return;
    if (lagVideo !== v || lagSrc !== v.currentSrc) { lagVideo = v; lagSrc = v.currentSrc; lag = behind; return; }
    if (rateVideo === v || Date.now() - rateEndedAt < LAG_PAUSE_AFTER_RATE) return; // beim Vorspulen und kurz danach nicht
    lag = Math.min(lag, behind);
  }
  const liveLag = (v) => (lagVideo === v && lagSrc === v.currentSrc && lag != null ? Math.min(lag, 30) : 3);

  function state() {
    const v = current();
    if (!v) return null;
    keep(v);
    trackLag(v);
    const md = navigator.mediaSession && navigator.mediaSession.metadata;
    const tw = twitchSlider();
    const dur = v.duration;
    return {
      site: displayName(),
      volume: Math.round(tw ? parseFloat(tw.value) * 100 : fromElement(v.volume)),
      muted: v.muted,
      playing: playing(v),
      // In iframes (z. B. Crunchyroll) ist der Titel oft leer – dann nimmt der Hintergrund den Tab-Titel
      title: (md && md.title) || (window === window.top ? document.title : ""),
      artist: (md && md.artist) || "",
      art: artOf(md) || posterOf(v),
      // Zeitleiste fürs Flyout (KnobFlyout rechnet beim Spielen selbst weiter; Livestream: unendliche Dauer)
      pos: isFinite(v.currentTime) ? v.currentTime : 0,
      dur: isFinite(dur) && dur > 0 && !isLive(v) ? dur : 0,
      live: isLive(v),
      rate: v.playbackRate,
    };
  }

  // Vorspulen (Skip-Hotkey gehalten): Tempo setzen, 0 = wieder das Tempo von vorher. Netflix, Pause → rated: false.
  // Livestream: spult auch vor (holt den Puffer auf, auch auf Live); ist kaum noch etwas gepuffert, wieder das alte Tempo,
  // sonst stockt er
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
  function rate(v, speed) {
    stopGuard();
    if (!(speed > 0)) {
      if (rateVideo && rateBefore != null) rateVideo.playbackRate = rateBefore;
      if (rateVideo) rateEndedAt = Date.now();
      rateBefore = rateVideo = null;
      return { ...state(), rated: true };
    }
    if (site === "Netflix" || !(v.duration > 0) || !playing(v)) return { ...state(), rated: false };
    if (rateVideo !== v) { rateBefore = v.playbackRate; rateVideo = v; }
    v.playbackRate = speed;
    if (isLive(v))
      rateGuard = setInterval(() => {
        if (rateVideo !== v) return stopGuard();
        if (ahead(v) < LIVE_MIN_AHEAD) { v.playbackRate = rateBefore != null ? rateBefore : 1; stopGuard(); }
      }, 200);
    return { ...state(), rated: true };
  }

  function play(v) {
    const p = v.play();
    if (p && p.catch) p.catch(() => { /* z. B. vom Browser blockiert */ });
  }

  // Zu Live springen („Skip vor“ gehalten): nur bei Livestreams, die gerade mehr als LIVE_SLACK Sekunden hinter dem Abstand
  // liegen, den der Player selbst hält (auf Live pendelt er mit jedem neuen Segment um einige Sekunden). Springt dorthin zurück
  // (wie „LIVE“ im Player) → wentlive: true; liegt er schon auf Live: false (KnobFlyout spult dann vor)
  const LIVE_SLACK = 15;
  function goLive(v) {
    const edge = liveEdge(v);
    if (!isLive(v) || !isFinite(edge)) return { ...state(), wentlive: false };
    const base = liveLag(v);
    if (edge - v.currentTime <= base + LIVE_SLACK) return { ...state(), wentlive: false };
    v.currentTime = Math.max(v.currentTime, edge - base);
    if (v.paused) play(v);
    return { ...state(), wentlive: true };
  }

  // Sprung um m.value Sekunden. Netflix stürzt bei direktem currentTime ab → seeked: false, KnobFlyout springt dann über Windows.
  // Livestream: innerhalb des Bereichs, in den man springen kann, vorwärts höchstens bis zum Abstand, den der Player auf Live hält
  function seek(v, by) {
    if (site === "Netflix" || !isFinite(by)) return { ...state(), seeked: false };
    if (isLive(v)) {
      const r = v.seekable;
      if (!r || !r.length) return { ...state(), seeked: false };
      const to = Math.max(r.start(0), Math.min(liveEdge(v) - liveLag(v), v.currentTime + by));
      if (by < 0 ? to < v.currentTime : to > v.currentTime) v.currentTime = to;
      return { ...state(), seeked: true, pos: v.currentTime, dur: 0 };
    }
    const dur = v.duration;
    if (!isFinite(dur) || dur <= 0) return { ...state(), seeked: false };
    v.currentTime = Math.max(0, Math.min(dur - 0.25, v.currentTime + by));
    return { ...state(), seeked: true, pos: v.currentTime, dur };
  }

  function command(m) {
    const v = current();
    if (!v) return null;
    if (m.op === "seek") return seek(v, Number(m.value));
    if (m.op === "seekto") return seek(v, Number(m.value) - v.currentTime);
    // Play/Pause je Tab („Nur eine App steuern“: Windows kennt im Browser nur das zuletzt gestartete Video)
    if (m.op === "play") { play(v); return state(); }
    if (m.op === "pause") { v.pause(); return state(); }
    if (m.op === "toggle") { if (playing(v)) v.pause(); else play(v); return state(); }
    if (m.op === "next" || m.op === "prev") return state(); // nur YouTube
    if (m.op === "rate") return rate(v, Number(m.value));
    if (m.op === "golive") return goLive(v);
    const pct = Math.max(0, Math.min(100, m.value));
    const tw = twitchSlider();
    if (m.op === "set") {
      if (tw) setSlider(tw, Math.round(pct) / 100);
      else v.volume = Math.max(0, Math.min(1, toElement(pct)));
      if (sticky()) { kept = { ...kept, volume: v.volume }; keptVideo = v; keptSrc = v.currentSrc; }
    } else if (m.op === "mute") {
      const btn = tw && twitchMute();
      if (btn) { if (v.muted !== !!m.value) btn.click(); }
      else v.muted = !!m.value;
      if (sticky()) { kept = { ...kept, muted: !!m.value }; keptVideo = v; keptSrc = v.currentSrc; }
    }
    return state();
  }

  // Spielt ein Video auf einer nicht erkannten Seite? Nur für den Test: KnobFlyout schreibt den Host ins Protokoll,
  // damit sich weitere Seiten nachtragen lassen. Nur mit hosters.js (Pakete auf GitHub), die Store-Fassung meldet keine Hosts
  function unknownPlaying() {
    if (site || !extra) return false;
    for (const v of document.querySelectorAll("video")) if (playing(v)) return true;
    return false;
  }

  return { byHost, detect, state, command, unknownPlaying, host };
})();
