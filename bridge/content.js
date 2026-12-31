"use strict";
if (window.top === window) {
  const bar = document.createElement("div");
  bar.id = "minatube-bar";
  bar.style.cssText =
    "position:fixed;left:50%;bottom:18px;transform:translateX(-50%);z-index:2147483647;display:flex;gap:6px;" +
    "padding:6px;border-radius:999px;background:rgba(38,38,36,.92);box-shadow:0 6px 24px rgba(0,0,0,.35);" +
    "transition:opacity .4s;font:14px system-ui,sans-serif";
  const add = (label, title, action) => {
    const b = document.createElement("button");
    b.textContent = label;
    b.title = title;
    b.style.cssText =
      "border:0;border-radius:999px;padding:8px 16px;cursor:pointer;background:transparent;color:#faf9f5;font:inherit";
    b.onmouseenter = () => (b.style.background = "#d97757");
    b.onmouseleave = () => (b.style.background = "transparent");
    b.onclick = action;
    bar.appendChild(b);
  };
  add("← Back", "Quay lại", () => history.back());
  add("↻ Refresh", "Tải lại", () => location.reload());
  add("⌂ Home", "Về trang chủ MiNa-Tube", () => browser.runtime.sendMessage("home"));

  let timer;
  const show = () => {
    if (!bar.isConnected) document.documentElement.appendChild(bar);
    bar.style.opacity = "1";
    bar.style.pointerEvents = "auto";
    clearTimeout(timer);
    timer = setTimeout(() => {
      if (bar.matches(":hover")) return show();
      bar.style.opacity = "0";
      bar.style.pointerEvents = "none";
    }, 3000);
  };
  window.addEventListener("mousemove", show, true);
  show();
}
