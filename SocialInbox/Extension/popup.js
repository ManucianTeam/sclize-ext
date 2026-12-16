"use strict";

const list = document.querySelector("#sites");
const statusLabel = document.querySelector("#status");
const connection = document.querySelector("#connection");
const privacy = document.querySelector("#privacy");
const demo = document.querySelector("#demo");
const check = document.querySelector("#check");
const connectionLabels = {
  online: "Đã kết nối với Windows",
  offline: "Cầu nối đang ngoại tuyến",
  unknown: "Chưa kiểm tra kết nối"
};

function showConnection(state) {
  connection.dataset.state = state;
  connection.textContent = connectionLabels[state] || connectionLabels.unknown;
}

async function initialize() {
  try {
    const state = await chrome.runtime.sendMessage({ type: "settings" });
    showConnection(state.connection);
    privacy.checked = state.keepContent;
    privacy.disabled = false;
    for (const [site, source] of Object.entries(SocialSites)) {
      const label = document.createElement("label");
      const box = document.createElement("input");
      box.type = "checkbox";
      box.checked = !state.disabled.includes(site);
      box.addEventListener("change", async () => {
        box.disabled = true;
        try {
          const reply = await chrome.runtime.sendMessage({ type: "toggle", site, enabled: box.checked });
          box.checked = !reply.disabled.includes(site);
        } catch (_) {
          box.checked = !box.checked;
          statusLabel.textContent = "Chưa đổi được cài đặt.";
        } finally {
          box.disabled = false;
        }
      });
      label.append(box, source.name);
      list.append(label);
    }
    if (state.queued) statusLabel.textContent = state.queued + " thông báo đang đợi gửi.";
  } catch (_) {
    showConnection("unknown");
    statusLabel.textContent = "Hãy tải lại tiện ích rồi thử lại.";
  }
}

privacy.addEventListener("change", async () => {
  privacy.disabled = true;
  try {
    const reply = await chrome.runtime.sendMessage({ type: "privacy", enabled: privacy.checked });
    if (typeof reply.keepContent !== "boolean") throw new Error("Setting rejected");
    privacy.checked = reply.keepContent;
    statusLabel.textContent = reply.keepContent ? "Nội dung mới sẽ lưu trong lịch sử Windows."
      : "Thông báo mới chỉ lưu tên nguồn.";
  } catch (_) {
    privacy.checked = !privacy.checked;
    statusLabel.textContent = "Chưa đổi được cài đặt.";
  } finally {
    privacy.disabled = false;
  }
});

async function testConnection(type) {
  demo.disabled = true;
  check.disabled = true;
  statusLabel.textContent = "Đang kết nối…";
  try {
    const result = await chrome.runtime.sendMessage({ type });
    showConnection(result.connection || "unknown");
    statusLabel.textContent = result.ok
      ? (type === "demo" ? "Đã gửi. Mở Social Inbox trên Windows để xem." : "Cầu nối hoạt động.")
      : result.error;
  } catch (_) {
    showConnection("unknown");
    statusLabel.textContent = "Hãy tải lại tiện ích rồi thử lại.";
  } finally {
    demo.disabled = false;
    check.disabled = false;
  }
}

demo.addEventListener("click", () => { testConnection("demo"); });
check.addEventListener("click", () => { testConnection("check"); });
initialize();
