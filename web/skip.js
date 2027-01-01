// Bỏ qua đoạn tài trợ / tự quảng cáo trong video theo dữ liệu SponsorBlock (sponsor.ajay.app).
// Dùng chung cho Windows (app tải dữ liệu hộ) và tiện ích Firefox (tự tải).
(() => {
  if (window.top !== window) return;
  const host = window.chrome && window.chrome.webview;
  let id = "", segments = [], done = new Set();

  const videoId = () => {
    const q = location.hash.indexOf("?"); // giao diện TV: /tv#/watch?v=...
    const v =
      new URLSearchParams(location.search).get("v") ||
      (q >= 0 ? new URLSearchParams(location.hash.slice(q + 1)).get("v") : null) ||
      (location.pathname.match(/^\/shorts\/([\w-]{11})/) || [])[1];
    return v && /^[\w-]{11}$/.test(v) ? v : "";
  };
  const receive = (video, list) => { if (video === id) segments = list; };
  window.__mnSegments = receive;

  async function request(video) {
    if (host) return host.postMessage({ sponsor: video });
    const hash = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(video));
    const prefix = [...new Uint8Array(hash).slice(0, 2)].map((b) => b.toString(16).padStart(2, "0")).join("");
    const res = await fetch(`https://sponsor.ajay.app/api/skipSegments/${prefix}?categories=["sponsor","selfpromo"]`);
    if (!res.ok) return; // 404: chưa ai đánh dấu
    const hit = (await res.json()).find((x) => x.videoID === video);
    if (hit) receive(video, hit.segments);
  }

  function toast() {
    const t = document.createElement("div");
    t.textContent = "Đã bỏ qua đoạn tài trợ";
    t.style.cssText =
      "position:fixed;right:24px;bottom:90px;z-index:2147483647;padding:10px 16px;border-radius:10px;" +
      "background:rgba(38,38,36,.92);color:#faf9f5;font:14px system-ui,sans-serif;pointer-events:none";
    (document.fullscreenElement || document.body).appendChild(t);
    setTimeout(() => t.remove(), 2500);
  }

  setInterval(() => {
    const now = videoId();
    if (now !== id) {
      id = now;
      segments = [];
      done = new Set();
      if (id) request(id).catch((e) => console.debug("MiNa-Tube: SponsorBlock", e));
    }
    const v = document.querySelector("#movie_player video") || document.querySelector("video");
    if (!v || !segments.length || document.querySelector(".ad-showing")) return;
    for (const s of segments) {
      const [start, end] = s.segment;
      // Mỗi đoạn chỉ tự bỏ một lần: tua lại thì vẫn xem được.
      if (done.has(s.UUID) || v.currentTime < start || v.currentTime >= end - 0.5) continue;
      if (s.videoDuration && Math.abs(v.duration - s.videoDuration) > 3) continue; // dữ liệu của bản video cũ
      done.add(s.UUID);
      v.currentTime = Math.min(end, v.duration || end);
      toast();
      break;
    }
  }, 250);
})();
