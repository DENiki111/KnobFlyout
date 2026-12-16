// KnobFlyout Browser-Bridge – zusätzliche Video-Hoster und Anime-Seiten.
// Nur in den Paketen auf GitHub (Firefox, Chrome, Opera zum Selbstinstallieren); das Paket für den Chrome Web Store
// baut pack.ps1 ohne diese Datei. sites.js kommt ohne sie aus (dann gibt es nur die Seiten dort).
// Datei ist in Browser/firefox, Browser/chrome und Browser/Opera identisch.
var KnobHosters = (() => {
  const on = (host, domain) => host === domain || host.endsWith("." + domain);

  // VOE (feste Adresse oder Name als Muster)
  function voeByHost(h) {
    return on(h, "voe.sx") || /(^|\.)voe[a-z0-9-]*\./.test(h);
  }

  // Video-Hoster (meist als iframe auf Anime-/Serien-Seiten); wechseln oft die Adresse → Namensmuster + Endung egal
  function hoster(h) {
    if (/(^|\.)(dood|doodstream|dooood|d0+d|d000d|do0od|ds2play|ds2video|doodcdn)\.[a-z.]+$/.test(h)) return "Doodstream";
    if (/(^|\.)(streamtape|strtape|stape|strcloud|tapecontent|shavetape|tapeblocker|tapewithadblock|adblockstrtape|streamadblocker|watchadsontape)\.[a-z.]+$/.test(h) || h === "streamta.pe") return "Streamtape";
    if (/(^|\.)(vidoza|videzz)\.[a-z.]+$/.test(h)) return "Vidoza";
    if (/(^|\.)(filemoon|kerapoxy|moonplayer)\.[a-z.]+$/.test(h)) return "Filemoon";
    // Player von HiAnime/9anime
    if (/(^|\.)(megacloud|rapid-cloud|rabbitstream|vidwish|megaplay)\.[a-z.]+$/.test(h)) return "MegaCloud";
    return null;
  }

  function anime(h) {
    if (/(^|\.)(hianime|aniwatch|aniwatchtv)\.[a-z.]+$/.test(h)) return "HiAnime";
    if (/(^|\.)9anime(tv)?\.[a-z.]+$/.test(h)) return "9anime";
    return null;
  }

  // Seite mit fester Adresse bzw. Namensmuster
  function byHost(h) {
    if (voeByHost(h)) return "VOE";
    return hoster(h) || anime(h);
  }

  // VOE wechselt ständig die Adresse (Spiegel-Domains, meist als iframe auf anderen Seiten):
  // an Verweisen auf voe im Seitenquelltext erkennen
  function isVoe() {
    if (/^voe\b/i.test(document.title)) return true;
    for (const el of document.querySelectorAll("script[src], link[href], meta[content]")) {
      const v = el.getAttribute("src") || el.getAttribute("href") || el.getAttribute("content") || "";
      if (/(^|[\/.])voe\.sx\b|voe-?player/i.test(v)) return true;
    }
    for (const s of document.querySelectorAll("script:not([src])")) {
      const t = s.textContent;
      if (t.length < 200000 && /voe\.sx|voeplayer|voe_player|base_domain\s*=\s*'voe/i.test(t)) return true;
    }
    return false;
  }

  // Hoster auf einer noch unbekannten Spiegel-Adresse: am Seitentitel bzw. an Verweisen im Quelltext erkennen
  function hosterByPage() {
    const names = { doodstream: "Doodstream", streamtape: "Streamtape", vidoza: "Vidoza", filemoon: "Filemoon" };
    const find = (t) => { const m = /doodstream|streamtape|vidoza|filemoon/i.exec(t || ""); return m ? names[m[0].toLowerCase()] : null; };
    let r = find(document.title);
    if (r) return r;
    for (const el of document.querySelectorAll("script[src], link[href], meta[content]")) {
      r = find(el.getAttribute("src") || el.getAttribute("href") || el.getAttribute("content"));
      if (r) return r;
    }
    return null;
  }

  // Seite mit Video, aber unbekannter Adresse: am Inhalt erkennen
  function byPage() {
    if (isVoe()) return "VOE";
    return hosterByPage();
  }

  // Name fürs OSD: Hoster-Player auf HiAnime/9anime heißen wie die Anime-Seite, sonst wie der Hoster
  function displayName(host, topHost, site) {
    if (site && hoster(host)) return anime(topHost()) || site;
    return site;
  }

  return { byHost, byPage, displayName };
})();
