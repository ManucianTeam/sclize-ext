"use strict";

globalThis.SocialSites = Object.freeze({
  facebook: { name: "Facebook", hosts: ["facebook.com", "www.facebook.com", "m.facebook.com", "web.facebook.com"] },
  messenger: { name: "Messenger", hosts: ["messenger.com", "www.messenger.com"] },
  instagram: { name: "Instagram", hosts: ["instagram.com", "www.instagram.com"] },
  tiktok: { name: "TikTok", hosts: ["tiktok.com", "www.tiktok.com"] },
  x: { name: "X", hosts: ["x.com", "www.x.com", "twitter.com", "www.twitter.com"] },
  reddit: { name: "Reddit", hosts: ["reddit.com", "www.reddit.com", "old.reddit.com"] },
  discord: { name: "Discord", hosts: ["discord.com", "www.discord.com"] },
  youtube: { name: "YouTube", hosts: ["youtube.com", "www.youtube.com", "m.youtube.com"] },
  threads: { name: "Threads", hosts: ["threads.com", "www.threads.com", "threads.net", "www.threads.net"] }
});

globalThis.socialSource = function (address) {
  let url;
  try { url = new URL(address); } catch (_) { return null; }
  if (url.protocol !== "https:") return null;
  const site = Object.keys(SocialSites).find(id => SocialSites[id].hosts.includes(url.hostname));
  if (site === "facebook" && /^\/messages(?:\/|$)/.test(url.pathname)) return "messenger";
  return site || null;
};

globalThis.socialBadge = function (title) {
  const match = /^(?:\((\d{1,4})(\+?)\)|\[(\d{1,4})(\+?)\])\s*(?=\S)/u.exec(title.trimStart());
  if (!match) return null;
  return { count: Number(match[1] ?? match[3]), more: (match[2] ?? match[4]) === "+" };
};
