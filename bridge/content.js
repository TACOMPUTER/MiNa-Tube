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
  add("⌂ Home", "Về trang chủ YouTube (đóng cửa sổ để về màn Ai đang xem)", () =>
    location.assign(location.pathname.startsWith("/tv") ? "/tv" : "/")
  );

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

  if (location.pathname.startsWith("/tv")) {
    // Tự co theo cửa sổ. Thanh nút được phóng ngược lại để giữ nguyên cỡ.
    let pending;
    const fit = async () => {
      if (!window.innerWidth || !window.innerHeight) return;
      const zoom = await browser.runtime.sendMessage({ fit: { width: window.innerWidth, height: window.innerHeight } });
      if (zoom) bar.style.zoom = String(1 / zoom);
    };
    window.addEventListener("resize", () => {
      clearTimeout(pending);
      pending = setTimeout(fit, 150);
    });
    fit();

    // Giao diện TV không nhận con lăn: đổi thành phím mũi tên. Shift + lăn = sang ngang.
    let last = 0;
    window.addEventListener(
      "wheel",
      (e) => {
        e.preventDefault();
        e.stopPropagation();
        const dx = e.shiftKey ? e.deltaX || e.deltaY : e.deltaX;
        const dy = e.shiftKey ? 0 : e.deltaY;
        const horizontal = Math.abs(dx) > Math.abs(dy);
        const delta = horizontal ? dx : dy;
        if (!delta || Date.now() - last < 120) return;
        last = Date.now();
        const [key, keyCode] = horizontal
          ? delta > 0 ? ["ArrowRight", 39] : ["ArrowLeft", 37]
          : delta > 0 ? ["ArrowDown", 40] : ["ArrowUp", 38];
        const target = document.activeElement || document.body || document.documentElement;
        for (const type of ["keydown", "keyup"]) {
          target.dispatchEvent(
            new KeyboardEvent(type, { key, code: key, keyCode, which: keyCode, bubbles: true, cancelable: true, composed: true })
          );
        }
      },
      { capture: true, passive: false }
    );
  }
}
