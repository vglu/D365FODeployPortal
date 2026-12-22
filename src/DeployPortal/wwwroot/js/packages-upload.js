// Drop-zone upload with per-file XHR progress, failure reasons, and window-level drop guards.
const registry = new Map();

function uploadOne(url, form, onProgress) {
  return new Promise((resolve) => {
    const xhr = new XMLHttpRequest();
    xhr.open('POST', url);
    xhr.upload.onprogress = (ev) => {
      if (ev.lengthComputable) onProgress(Math.min(100, Math.round((ev.loaded / ev.total) * 100)));
    };
    xhr.onload = () => {
      if (xhr.status >= 200 && xhr.status < 300) { resolve({ ok: true }); return; }
      let reason = `HTTP ${xhr.status}`;
      try {
        const body = JSON.parse(xhr.responseText);
        const msg = body && (body.error || body.message || body.title || body.detail);
        if (msg) reason = String(msg);
      } catch (_) {
        if (xhr.responseText && xhr.responseText.length < 200) reason = xhr.responseText.trim() || reason;
      }
      resolve({ ok: false, reason });
    };
    xhr.onerror = () => resolve({ ok: false, reason: 'Network error' });
    xhr.onabort = () => resolve({ ok: false, reason: 'Upload aborted' });
    xhr.ontimeout = () => resolve({ ok: false, reason: 'Upload timed out' });
    xhr.send(form);
  });
}

let busyToast = null;
let busyToastTimer = 0;
function notifyBusy() {
  const text = 'An upload is already in progress — wait for it to finish, then drop again.';
  if (!busyToast) {
    busyToast = document.createElement('div');
    busyToast.setAttribute('role', 'status');
    busyToast.setAttribute('aria-live', 'polite');
    busyToast.style.cssText = 'position:fixed;left:50%;bottom:24px;transform:translateX(-50%);z-index:2000;' +
      'max-width:90vw;padding:12px 20px;border-radius:4px;background:#323232;color:#fff;' +
      'font:14px/1.4 Roboto,Helvetica,Arial,sans-serif;box-shadow:0 3px 10px rgba(0,0,0,.4);';
  }
  busyToast.textContent = text;
  if (!busyToast.isConnected) document.body.appendChild(busyToast);
  clearTimeout(busyToastTimer);
  busyToastTimer = setTimeout(() => { busyToast.remove(); }, 5000);
}

export function initDropZone(elementId, baseUri, dotNetRef) {
  disposeDropZone(elementId);
  const el = document.getElementById(elementId);
  if (!el) return;

  let depth = 0;
  let busy = false;
  const setActive = (v) => { dotNetRef.invokeMethodAsync('SetDropZoneActive', v).catch(() => {}); };
  const hasFiles = (e) => e.dataTransfer && Array.from(e.dataTransfer.types || []).includes('Files');

  const onEnter = (e) => {
    if (!hasFiles(e)) return;
    e.preventDefault();
    depth++;
    if (depth === 1) setActive(true);
  };
  const onOver = (e) => {
    if (!hasFiles(e)) return;
    e.preventDefault();
    e.stopPropagation();
  };
  const onLeave = (e) => {
    if (!hasFiles(e)) return;
    e.preventDefault();
    depth = Math.max(0, depth - 1);
    if (depth === 0) setActive(false);
  };
  const onDrop = async (e) => {
    e.preventDefault();
    e.stopPropagation();
    depth = 0;
    setActive(false);

    const dt = e.dataTransfer;
    if (!dt || !dt.files || dt.files.length === 0) return;
    if (busy) {
      // Keep the guard (no concurrent batch) but tell the user instead of dropping silently.
      // Not routed through the .NET callbacks: OnDropZoneUploadComplete would clear the running batch's progress.
      notifyBusy();
      return;
    }

    const all = Array.from(dt.files);
    const files = all.filter(f => f.name.toLowerCase().endsWith('.zip'));
    const ignored = all.length - files.length;
    if (files.length === 0) {
      await dotNetRef.invokeMethodAsync('OnDropZoneUploadComplete', 0, 0, '', ignored);
      return;
    }

    busy = true;
    let successCount = 0;
    let failCount = 0;
    const failures = [];
    try {
      const options = await dotNetRef.invokeMethodAsync('GetUploadOptions');
      for (let i = 0; i < files.length; i++) {
        const file = files[i];
        const prefix = files.length > 1 ? `Uploading ${i + 1}/${files.length}: ` : 'Uploading: ';
        const report = (pct) => dotNetRef.invokeMethodAsync('SetDropZoneProgress', `${prefix}${file.name} — ${pct}%`).catch(() => {});
        report(0);

        const form = new FormData();
        form.append('file', file);
        if (options.packageType) form.append('packageType', options.packageType);
        if (options.devOpsTaskUrl) form.append('devOpsTaskUrl', options.devOpsTaskUrl);

        let last = -1;
        const res = await uploadOne(`${baseUri}/api/packages/upload`, form, (pct) => {
          if (pct !== last) { last = pct; report(pct); }
        });
        if (res.ok) successCount++;
        else {
          failCount++;
          failures.push(`'${file.name}': ${res.reason}`.replace(/\n/g, ' '));
        }
      }
    } finally {
      busy = false;
      await dotNetRef.invokeMethodAsync('OnDropZoneUploadComplete', successCount, failCount, failures.join('\n'), ignored);
    }
  };

  // Stop the browser from opening a zip that is dropped outside the zone.
  const winOver = (e) => { if (hasFiles(e) && !el.contains(e.target)) { e.preventDefault(); e.dataTransfer.dropEffect = 'none'; } };
  const winDrop = (e) => { if (hasFiles(e) && !el.contains(e.target)) e.preventDefault(); };

  el.addEventListener('dragenter', onEnter);
  el.addEventListener('dragover', onOver);
  el.addEventListener('dragleave', onLeave);
  el.addEventListener('drop', onDrop);
  window.addEventListener('dragover', winOver);
  window.addEventListener('drop', winDrop);

  registry.set(elementId, () => {
    el.removeEventListener('dragenter', onEnter);
    el.removeEventListener('dragover', onOver);
    el.removeEventListener('dragleave', onLeave);
    el.removeEventListener('drop', onDrop);
    window.removeEventListener('dragover', winOver);
    window.removeEventListener('drop', winDrop);
  });
}

export function disposeDropZone(elementId) {
  const cleanup = registry.get(elementId);
  if (cleanup) { cleanup(); registry.delete(elementId); }
}
