"use strict";

// Nút Home: đóng cửa sổ (Firefox thoát sạch), launcher sẽ mở lại trang chủ.
browser.runtime.onMessage.addListener(async (msg) => {
  if (msg !== "home") return;
  for (const w of await browser.windows.getAll()) browser.windows.remove(w.id);
});

// Đóng tab phụ (ví dụ trang chào mừng của add-on) vì thanh tab đã bị ẩn.
let mainTab = null;
browser.tabs.query({}).then((tabs) => {
  const yt = tabs.find((t) => /youtube\.com/.test(t.url || "")) || tabs[0];
  mainTab = yt ? yt.id : null;
});
browser.tabs.onCreated.addListener((tab) => {
  if (mainTab !== null && tab.id !== mainTab) browser.tabs.remove(tab.id);
});

// Lấy tên tài khoản từ phản hồi của chính YouTube.
function findName(node) {
  const found = [];
  (function walk(n) {
    if (!n || typeof n !== "object") return;
    const a = n.accountName;
    if (a) {
      const text = a.simpleText || (a.runs || []).map((r) => r.text).join("");
      if (text) found.push({ text, selected: n.isSelected === true });
    }
    Object.values(n).forEach(walk);
  })(node);
  const hit = found.find((f) => f.selected) || (found.length === 1 ? found[0] : null);
  return hit && hit.text;
}

browser.webRequest.onBeforeRequest.addListener(
  (details) => {
    const filter = browser.webRequest.filterResponseData(details.requestId);
    const decoder = new TextDecoder("utf-8");
    let text = "";
    filter.ondata = (e) => {
      text += decoder.decode(e.data, { stream: true });
      filter.write(e.data);
    };
    filter.onstop = () => {
      filter.close();
      try {
        const name = findName(JSON.parse(text + decoder.decode()));
        if (name) {
          fetch("http://127.0.0.1:47651/bridge/name", { method: "POST", body: JSON.stringify({ name }) });
        }
      } catch (e) {
        console.debug("MiNa-Tube: không đọc được tên", e);
      }
    };
    return {};
  },
  { urls: ["*://*.youtube.com/youtubei/v1/account/*"] },
  ["blocking"]
);
