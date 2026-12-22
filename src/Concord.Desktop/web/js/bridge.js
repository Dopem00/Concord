// The page side of the bridge (Protocol.cs, PROTOCOL.md): call(type, fields) -> Promise of the reply's data, rejected
// with {code, message}; on(event, fn) for what the host sends unasked. The real screens (lane gui-web) use this file as
// it is.
const V = 1;
let next = 1;
const waiting = new Map();
const listeners = new Map();

const wv = window.chrome && window.chrome.webview;

if (wv) {
  wv.addEventListener('message', (e) => {
    const m = e.data;
    if (!m || m.v !== V) return;
    if (m.re !== undefined && m.re !== null) {
      const w = waiting.get(m.re);
      if (!w) return;
      waiting.delete(m.re);
      if (m.ok) w.resolve(m.data); else w.reject(m.error || { code: 'unknown', message: 'no error text' });
      return;
    }
    if (m.event) for (const fn of listeners.get(m.event) || []) fn(m.data);
  });
}

export const inWindow = !!wv;

export function call(type, fields = {}) {
  if (!wv) return Promise.reject({ code: 'no-host', message: 'not inside Concord Desktop' });
  const id = 'p' + next++;
  return new Promise((resolve, reject) => {
    waiting.set(id, { resolve, reject });
    wv.postMessage({ v: V, id, type, ...fields });
  });
}

export function on(event, fn) {
  if (!listeners.has(event)) listeners.set(event, []);
  listeners.get(event).push(fn);
}
