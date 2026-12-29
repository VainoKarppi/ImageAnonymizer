'use strict';

const $ = id => document.getElementById(id);

let items = [];
let selected = 0;
let busy = false;
let completed = 0;
let batchVersion = 0;
let maxBytes = 15 * 1024 * 1024;
let maxParallelJobs = 1;
let settingsTouched = false;
let processedOptions = null;
let progressTimer = null;
let progressHideTimer = null;
let progressStartedAt = 0;
let editing = false;
let edit = null;
let editDeleteTimer = null;

const divider = $('divider');
function split(percent) {
  const value = Math.max(0, Math.min(100, percent));
  $('comparison').style.setProperty('--split', value + '%');
  divider.setAttribute('aria-valuenow', Math.round(value));
  divider.setAttribute('aria-valuetext', t('original') + ' ' + Math.round(value) + '%');
  const width = $('comparison').clientWidth;
  document.querySelector('.before').hidden = width * value / 100 < 100;
  document.querySelector('.after').hidden = width * (100 - value) / 100 < 120;
}

divider.onpointerdown = event => {
  if (event.isPrimary && event.button === 0) divider.setPointerCapture(event.pointerId);
};
divider.onpointermove = event => {
  if (!divider.hasPointerCapture(event.pointerId)) return;
  const rect = $('comparison').getBoundingClientRect();
  split(100 * (event.clientX - rect.left) / rect.width);
};
divider.onkeydown = event => {
  const value = Number(divider.getAttribute('aria-valuenow'));
  const keys = { ArrowLeft: value - 2, ArrowRight: value + 2, Home: 0, End: 100 };
  if (Object.hasOwn(keys, event.key)) {
    event.preventDefault();
    split(keys[event.key]);
  }
};

function enlarge() {
  if (editing) return;
  $('largeStage').append($('comparison'));
  $('lightboxTitle').textContent = items[selected].file.name;
  $('lightbox').showModal();
}
$('expand').onclick = enlarge;
$('stage').onclick = event => {
  if (!editing && !divider.contains(event.target) && !$('expand').hidden) enlarge();
};
$('lightboxClose').onclick = () => $('lightbox').close();
$('lightbox').onclick = event => {
  if (event.target === $('lightbox')) $('lightbox').close();
};
$('lightbox').onclose = () => $('stage').append($('comparison'));

const supportedTypes = [
  'image/jpeg', 'image/png', 'image/webp', 'image/bmp', 'image/x-ms-bmp',
  'image/avif', 'image/tiff', 'application/pdf'
];
const supportedExtension = /\.(jpe?g|png|webp|bmp|avif|tiff?|pdf)$/i;

function formatDuration(ms) {
  return ms < 1000
    ? Math.round(ms) + ' ms'
    : (ms / 1000).toFixed(2) + ' s';
}

function updateProgress() {
  const elapsedMs = performance.now() - progressStartedAt;
  const percent = items.length > 1
    ? 100 * completed / items.length
    : Math.min(95, 5 + 90 * (1 - Math.exp(-elapsedMs / 8000)));

  $('progressBar').style.width = percent + '%';
  $('progressTime').textContent = formatDuration(elapsedMs);
  $('progress').setAttribute('aria-valuenow', Math.round(percent));
}

function startProgress() {
  clearProgress();
  progressStartedAt = performance.now();
  $('progress').hidden = false;
  $('progressBar').style.width = '5%';
  $('progressTime').textContent = '0 ms';
  updateProgress();
  progressTimer = setInterval(updateProgress, 100);
}

function clearProgress() {
  if (progressTimer) {
    clearInterval(progressTimer);
    progressTimer = null;
  }
  if (progressHideTimer) {
    clearTimeout(progressHideTimer);
    progressHideTimer = null;
  }

  $('progress').hidden = true;
  $('progressBar').style.width = '0';
  $('progressTime').textContent = '0 ms';
  $('progress').setAttribute('aria-valuenow', '0');
}

function completeProgress(elapsedMs) {
  if (progressTimer) {
    clearInterval(progressTimer);
    progressTimer = null;
  }

  $('progress').hidden = false;
  $('progressBar').style.width = '100%';
  $('progressTime').textContent = formatDuration(elapsedMs);
  $('progress').setAttribute('aria-valuenow', '100');
  progressHideTimer = setTimeout(() => {
    progressHideTimer = null;
    clearProgress();
  }, 1000);
}

let currentStatus = () => t('check');

function status(message, kind = '') {
  currentStatus = message;
  $('status').textContent = message();
  $('status').className = 'status' + (kind ? ' ' + kind : '');
}

function formats() {
  return t('formats', maxBytes / 1048576 + ' MiB');
}

function updateDownloadLabel() {
  const result = items[selected]?.result;
  const format = result?.format === 'jpeg' ? 'JPEG' : result?.format === 'webp' ? 'WebP' : 'PNG';
  $('download').textContent = t('downloadFormat', format);
}

function updateZip() {
  const ready = items.filter(item => item.result).length;
  $('zip').textContent = $('zip').disabled ? t('preparing')
    : ready === items.length ? t('all') : t('some', ready);
}

function refreshWorkspace() {
  $('formats').textContent = formats();
  updateDownloadLabel();
  if (!items.length) $('fileInfo').textContent = t('empty');
  else if (items[selected].previewFailed) previewError();
  for (const item of items) {
    if (item.error) item.option.text = t('failed') + ' · ' + item.label;
  }
  $('status').textContent = currentStatus();
  split(Number(divider.getAttribute('aria-valuenow')));
  updateProcess();
  updateZip();
}

function hasTargets() {
  return $('faces').checked || $('plates').checked;
}

function updateProcess() {
  const unchanged = processedOptions !== null && processedOptions === processingParams().toString();
  $('targetHint').hidden = hasTargets();
  $('saveDefaults').disabled = !hasTargets();
  $('process').disabled = busy || !items.length || !hasTargets() || unchanged;
  $('process').textContent = busy ? t('busy')
    : items.length > 1 ? t('batch', items.length) : t('process');
}

function setBusy(value) {
  busy = value;
  for (const id of ['file', 'mode', 'outputFormat', 'resolution', 'faceConfidence', 'plateConfidence', 'faces', 'plates']) {
    $(id).disabled = value;
  }
  $('edit').disabled = value;
  updateResolution();
  updateProcess();
}

function clearResults() {
  batchVersion++;
  endEdit();
  for (const item of items) {
    item.editVersion = (item.editVersion || 0) + 1;
    if (item.result) URL.revokeObjectURL(item.result.url);
    item.result = null;
    item.editBase = null;
    item.editOps = null;
    item.editHistory = null;
    item.editRedo = null;
    item.autoFallback = false;
    item.error = '';
    item.option.text = item.label;
  }
  completed = 0;
  processedOptions = null;
  $('zip').hidden = true;
  clearProgress();
}

function renderResult() {
  const { result } = items[selected];
  const comparison = $('comparison');
  $('download').disabled = !result || editing;
  $('edit').hidden = !result || editing;
  $('edit').disabled = busy;
  $('processed').hidden = $('overlay').hidden = $('processedMeta').hidden = true;
  $('processed').removeAttribute('src');
  if (result) {
    $('processed').src = result.url;
    $('processed').hidden = $('processedMeta').hidden = false;
    const single = !editing && ($('original').naturalWidth === 0 || items[selected].previewFailed);
    comparison.classList.toggle('single', single);
    $('original').hidden = single;
    $('overlay').hidden = single;
    if (single) {
      if (result.width && result.height) {
        comparison.style.setProperty('--ratio', result.width / result.height);
      }
      $('stage').hidden = $('expand').hidden = false;
    }
    $('processedMeta').textContent = '→ ' + result.size;
    if (!single) split(50);
  } else {
    comparison.classList.remove('single');
    $('original').hidden = false;
  }
  updateDownloadLabel();
  renderStatus();
}

function renderStatus() {
  const { result, error } = items[selected];
  if (busy) {
    status(() => t('busy') + ' ' + Math.min(completed + 1, items.length) + ' / ' + items.length);
  } else if (completed && processedOptions !== processingParams().toString()) {
    status(() => t('changed'), 'warning');
  } else if (completed) {
    const failed = items.filter(item => item.error).length;
    status(() => {
      const prefix = items.length > 1 ? t('ready') + ' ' + (completed - failed) + ' / ' + items.length + ' · ' : '';
      if (error) return prefix + error();
      const counts = result.counts.map(([count, key]) => t(key) + ': ' + count);
      return prefix + counts.join(' · ') + '. ' + t('review');
    }, error ? 'error' : failed || result.warning ? 'warning' : 'success');
  }
}

function preview(index) {
  endEdit();
  selected = index;
  const { file, url } = items[index];
  items[index].previewFailed = false;
  $('images').selectedIndex = index;
  $('prev').disabled = index === 0;
  $('next').disabled = index === items.length - 1;
  $('toolbar').hidden = items.length === 1;
  $('empty').hidden = true;
  $('stage').hidden = $('expand').hidden = true;
  $('comparison').classList.remove('single');
  $('original').hidden = false;
  $('originalMeta').textContent = '';
  $('fileInfo').textContent = file.name + ' · ' + (file.size / 1048576).toFixed(2) + ' MiB';
  $('original').src = url;
  renderResult();
}

$('original').onload = () => {
  const { naturalWidth, naturalHeight } = $('original');
  items[selected].previewFailed = false;
  $('comparison').classList.remove('single');
  $('original').hidden = false;
  $('comparison').style.setProperty('--ratio', naturalWidth / naturalHeight);
  $('originalMeta').textContent = naturalWidth + ' × ' + naturalHeight;
  $('stage').hidden = $('expand').hidden = false;
  if (items[selected].result) renderResult();
};
$('original').onerror = previewError;
function previewError() {
  items[selected].previewFailed = true;
  $('fileInfo').textContent = items[selected].file.name + ' · ' + t('invalid');
  if (items[selected].result) renderResult();
};
$('prev').onclick = () => preview(selected - 1);
$('next').onclick = () => preview(selected + 1);
$('images').onchange = () => preview($('images').selectedIndex);

async function selectFiles(files) {
  // FileList may be cleared when the change, drop or paste event returns.
  files = Array.from(files);
  await configReady;
  if (document.body.dataset.view !== 'app' || $('licenseDialog').open || busy || $('lightbox').open || !files.length) return;
  const valid = files.filter(file => file.size <= maxBytes &&
    (file.type ? supportedTypes.includes(file.type) || supportedExtension.test(file.name) : supportedExtension.test(file.name)));
  const skipped = files.length - valid.length;
  const warning = () => t('skipped') + ': ' + skipped + '. ' + formats();
  if (!valid.length) return status(warning, 'error');

  clearResults();
  for (const item of items) URL.revokeObjectURL(item.url);
  $('images').replaceChildren();
  items = valid.map((file, index) => {
    const label = (index + 1) + ' / ' + valid.length + ' · ' + file.name;
    const option = new Option(label);
    $('images').add(option);
    return { file, label, option, url: URL.createObjectURL(file) };
  });
  preview(0);
  updateProcess();
  status(skipped ? warning : () => t('start'), skipped ? 'warning' : '');
  if ($('autoProcess').checked && hasTargets()) $('settings').requestSubmit();
}

document.addEventListener('paste', event => selectFiles(event.clipboardData.files));
$('file').addEventListener('change', event => {
  selectFiles(event.target.files);
  event.target.value = '';
});

for (const event of ['dragenter', 'dragover']) {
  $('drop').addEventListener(event, eventObject => {
    eventObject.preventDefault();
    if (!busy) {
      $('drop').classList.add('over');
    }
  });
}

for (const event of ['dragleave', 'drop']) {
  $('drop').addEventListener(event, eventObject => {
    eventObject.preventDefault();
    $('drop').classList.remove('over');
  });
}

$('drop').addEventListener('drop', event => {
  selectFiles(event.dataTransfer.files);
});

document.addEventListener('dragover', event => event.preventDefault());
document.addEventListener('drop', event => event.preventDefault());

$('plateConfidence').addEventListener('input', () => {
  $('plateConfidenceValue').textContent = $('plateConfidence').value + '%';
});

$('faceConfidence').addEventListener('input', () => {
  $('faceConfidenceValue').textContent = $('faceConfidence').value + '%';
});

function updateResolution() {
  const custom = $('resolution').value === 'custom';
  $('customResolution').hidden = !custom;
  $('customResolution').disabled = !custom || busy;
}

$('resolution').addEventListener('change', updateResolution);
$('settings').addEventListener('input', event => {
  if (event.target.closest('.automation')) {
    event.target.dataset.changed = 'true';
    return;
  }
  settingsTouched = true;
  updateProcess();
  if (completed) renderStatus();
});

async function loadConfig() {
  try {
    const response = await fetch('./config', { cache: 'no-store' });
    if (!response.ok) {
      return;
    }

    const config = await response.json();
    $('defaults').hidden = !config.can_save_defaults;
    $('outputFormatGroup').hidden = !config.enable_output_format_selection;
    if (typeof config.output_format === 'string'
      && [...$('outputFormat').options].some(option => option.value === config.output_format)) {
      $('outputFormat').value = config.output_format;
    }
    language.value = resolveLanguage(config.default_language);
    translate();
    refreshWorkspace();
    if (document.body.dataset.view === 'docs') return;

    if (Number.isInteger(config.max_upload_bytes)) {
      maxBytes = config.max_upload_bytes;
      $('formats').textContent = formats();
    }

    if (Number.isInteger(config.max_parallel_jobs)) {
      maxParallelJobs = Math.max(1, config.max_parallel_jobs);
    }

    for (const [id, value] of [['autoProcess', config.auto_process], ['autoDownload', config.auto_download]]) {
      if (!$(id).dataset.changed && typeof value === 'boolean') $(id).checked = value;
    }

    if (settingsTouched || busy) {
      return;
    }

    const resolution = String(config.max_resolution);
    const knownResolution = [...$('resolution').options]
      .some(option => option.value === resolution);

    if (knownResolution) {
      $('resolution').value = resolution;
    } else if (Number.isInteger(config.max_resolution) && config.max_resolution > 0) {
      $('resolution').value = 'custom';
      $('customResolution').value = resolution;
    }

    for (const id of ['faces', 'plates']) {
      if (typeof config[id] === 'boolean') $(id).checked = config[id];
    }
    updateProcess();
    updateResolution();

    if (typeof config.plate_confidence === 'number') {
      $('plateConfidence').value = Math.round(config.plate_confidence * 100);
      $('plateConfidenceValue').textContent = $('plateConfidence').value + '%';
    }

    if (typeof config.face_confidence === 'number') {
      $('faceConfidence').value = Math.round(config.face_confidence * 100);
      $('faceConfidenceValue').textContent = $('faceConfidence').value + '%';
    }
  } catch {
    // Defaults remain usable if config is temporarily unavailable.
  }
}

$('saveDefaults').onclick = async () => {
  const message = $('defaultsMessage');
  message.hidden = true;
  $('saveDefaults').disabled = true;
  const resolution = $('resolution').value === 'custom'
    ? Number($('customResolution').value)
    : Number($('resolution').value);

  try {
    const response = await fetch('./settings/defaults', {
      method: 'POST',
      headers: {'Content-Type': 'application/json'},
      body: JSON.stringify({
        faces: $('faces').checked,
        plates: $('plates').checked,
        max_resolution: resolution,
        face_confidence: Number($('faceConfidence').value) / 100,
        plate_confidence: Number($('plateConfidence').value) / 100,
        auto_process: $('autoProcess').checked,
        auto_download: $('autoDownload').checked,
        default_language: language.value,
        output_format: $('outputFormat').value
      })
    });
    if (!response.ok) throw Error();
    message.dataset.text = 'defaultsSaved';
  } catch {
    message.dataset.text = 'defaultsError';
  } finally {
    message.textContent = t(message.dataset.text);
    message.hidden = false;
    updateProcess();
  }
};

$('resetDefaults').onclick = async () => {
  const message = $('defaultsMessage');
  message.hidden = true;
  $('resetDefaults').disabled = true;

  try {
    const response = await fetch('./settings/defaults/reset', { method: 'POST' });
    if (!response.ok) throw Error();
    settingsTouched = false;
    for (const id of ['autoProcess', 'autoDownload']) delete $(id).dataset.changed;
    await loadConfig();
    message.dataset.text = 'defaultsReset';
  } catch {
    message.dataset.text = 'defaultsResetError';
  } finally {
    message.textContent = t(message.dataset.text);
    message.hidden = false;
    $('resetDefaults').disabled = false;
    updateProcess();
  }
};

const configReady = (async () => {
  await i18nReady;
  if (!i18nLoaded) return;
  refreshWorkspace();
  if (location.protocol !== 'file:') await loadConfig();
})();

function processingParams() {
  const resolution = $('resolution').value === 'custom'
    ? $('customResolution').value
    : $('resolution').value;
  return new URLSearchParams({
    mode: $('mode').value,
    output_format: $('outputFormat').value,
    face_confidence: String(Number($('faceConfidence').value) / 100),
    plate_confidence: String(Number($('plateConfidence').value) / 100),
    max_resolution: resolution,
    faces: String($('faces').checked),
    plates: String($('plates').checked)
  });
}

$('settings').addEventListener('submit', async event => {
  event.preventDefault();
  if (!items.length || busy || !hasTargets()) {
    return;
  }

  const params = processingParams();
  clearResults();
  processedOptions = params.toString();
  setBusy(true);
  renderResult();
  if (matchMedia('(max-width: 760px)').matches) {
    $('workspace').scrollIntoView({block: 'start'});
  }
  startProgress();
  const workers = Math.max(1, Math.min(items.length, maxParallelJobs));
  let next = 0;
  await Promise.all(Array.from({length: workers}, async () => {
    while (next < items.length) {
      const item = items[next++];
      try {
        item.result = await processImage(item.file, params);
        item.editBase = item.result.blob;
        item.editOps = (item.result.masks || []).map(op => ({ ...op }));
        item.editHistory = [];
        item.editRedo = [];
        item.option.text = '✓ ' + item.label;
      } catch (error) {
        item.error = () => t(error.key || 'connection') + (error.status ? ' (HTTP ' + error.status + ')' : '');
        item.option.text = t('failed') + ' · ' + item.label;
      }
      completed++;
      if (item === items[selected]) renderResult();
      else renderStatus();
    }
  }));
  completeProgress(performance.now() - progressStartedAt);
  setBusy(false);
  const ready = items.filter(item => item.result).length;
  $('zip').hidden = items.length < 2 || !ready;
  updateZip();
  renderStatus();
  if (ready && $('autoDownload').checked) {
    if (items.length === 1) $('download').click();
    else await downloadZip();
  }
});

async function normalizeUpload(file) {
  const isAvif = file.type === 'image/avif' || /\.avif$/i.test(file.name);
  if (!isAvif) return file;
  // AVIF decoding is unavailable in the bundled native image codec, so decode
  // it in the browser (which supports AVIF) and send a PNG to the server.
  const url = URL.createObjectURL(file);
  try {
    const image = new Image();
    image.src = url;
    await image.decode();
    const canvas = document.createElement('canvas');
    canvas.width = image.naturalWidth;
    canvas.height = image.naturalHeight;
    canvas.getContext('2d').drawImage(image, 0, 0);
    const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/png'));
    return blob ? new File([blob], file.name.replace(/\.avif$/i, '.png'), { type: 'image/png' }) : file;
  } catch {
    return file;
  } finally {
    URL.revokeObjectURL(url);
  }
}

async function processImage(file, params) {
  const form = new FormData();
  form.append('file', await normalizeUpload(file));
  const response = await fetch('./blur?' + params, {
    method: 'POST',
    body: form
  });

  if (!response.ok) {
    const key = {400: 'badImage', 413: 'tooLarge', 422: 'options'}[response.status] || 'failed';
    throw Object.assign(new Error(), {key, status: response.status});
  }

  const blob = await response.blob();
  if (!['image/png', 'image/jpeg', 'image/webp'].includes(blob.type)) {
    throw Object.assign(new Error(), {key: 'png'});
  }

  const image = new Image();
  image.src = URL.createObjectURL(blob);
  try {
    await image.decode();
  } catch (error) {
    URL.revokeObjectURL(image.src);
    throw Object.assign(new Error(), {key: 'png'});
  }
  const counts = [];
  if ($('faces').checked) {
    counts.push([Number(response.headers.get('X-Faces-Detected')), 'faces']);
  }
  if ($('plates').checked) {
    counts.push([Number(response.headers.get('X-Plates-Detected')), 'plates']);
  }

  const width = Number(response.headers.get('X-Output-Width')) || image.naturalWidth;
  const height = Number(response.headers.get('X-Output-Height')) || image.naturalHeight;
  const outputType = (response.headers.get('Content-Type') || 'image/png').split(';')[0].trim();
  const format = outputType === 'image/jpeg' ? 'jpeg' : outputType === 'image/webp' ? 'webp' : 'png';
  const extension = format === 'jpeg' ? '.jpg' : format === 'webp' ? '.webp' : '.png';
  const masks = (response.headers.get('X-Masks') || '')
    .split(';')
    .map(part => part.split(',').map(Number))
    .filter(([x, y, w, h]) => [x, y, w, h].every(Number.isFinite) && w > 0 && h > 0)
    .map(([x, y, w, h]) => ({ shape: 'rect', method: params.get('mode') || 'blur', x, y, w, h, auto: true }));

  return {
    blob, url: image.src, counts, width, height, format, extension, masks,
    size: image.naturalWidth + ' × ' + image.naturalHeight,
    warning: counts.some(([count]) => count === 0)
  };
}

function updateEditControls() {
  $('editUndo').disabled = !edit || !edit.history.length;
  $('editRedo').disabled = !edit || !edit.redo.length;
}

function cloneEditOps(ops) {
  return ops.map(op => ({ ...op }));
}

function pushEditHistory() {
  edit.history.push(cloneEditOps(edit.ops));
  edit.redo.length = 0;
}

function editPoint(event) {
  const canvas = $('editCanvas');
  const rect = canvas.getBoundingClientRect();
  return {
    x: Math.max(0, Math.min(canvas.width, (event.clientX - rect.left) * canvas.width / rect.width)),
    y: Math.max(0, Math.min(canvas.height, (event.clientY - rect.top) * canvas.height / rect.height))
  };
}

function normalizeDrag(start, end) {
  return {
    x: Math.min(start.x, end.x),
    y: Math.min(start.y, end.y),
    w: Math.abs(end.x - start.x),
    h: Math.abs(end.y - start.y)
  };
}

function editCorners(op) {
  return [
    ['nw', op.x, op.y],
    ['ne', op.x + op.w, op.y],
    ['sw', op.x, op.y + op.h],
    ['se', op.x + op.w, op.y + op.h]
  ];
}

function editHandleTolerance() {
  const canvas = $('editCanvas');
  return Math.max(9, Math.min(canvas.width, canvas.height) / 70);
}

function hitEditCorner(point) {
  if (!edit) return null;
  const tolerance = editHandleTolerance();
  let best = null;
  let bestDistance = tolerance;
  for (let i = edit.ops.length - 1; i >= 0; i--) {
    const op = edit.ops[i];
    for (const [corner, x, y] of editCorners(op)) {
      const distance = Math.hypot(point.x - x, point.y - y);
      if (distance <= bestDistance) {
        bestDistance = distance;
        best = { op, corner };
      }
    }
  }
  return best;
}

function hitEditOp(point) {
  if (!edit) return null;
  for (let i = edit.ops.length - 1; i >= 0; i--) {
    const op = edit.ops[i];
    if (point.x < op.x || point.y < op.y || point.x > op.x + op.w || point.y > op.y + op.h) continue;
    if (op.shape === 'circle') {
      const rx = op.w / 2;
      const ry = op.h / 2;
      const dx = (point.x - (op.x + rx)) / rx;
      const dy = (point.y - (op.y + ry)) / ry;
      if (dx * dx + dy * dy > 1) continue;
    }
    return op;
  }
  return null;
}

function strokeEditOutline(ctx, shape, x, y, w, h, lineWidth) {
  ctx.beginPath();
  if (shape === 'circle') {
    ctx.ellipse(x + w / 2, y + h / 2, Math.max(w / 2, .01), Math.max(h / 2, .01), 0, 0, Math.PI * 2);
  } else {
    ctx.rect(x, y, w, h);
  }
  ctx.stroke();
}

function drawEditHandles(ctx, op, canvas, lineWidth) {
  const size = Math.max(8, Math.min(canvas.width, canvas.height) / 80);
  ctx.save();
  ctx.setLineDash([]);
  ctx.fillStyle = '#fff';
  ctx.strokeStyle = '#087568';
  ctx.lineWidth = Math.max(1.5, lineWidth / 2);
  for (const [, x, y] of editCorners(op)) {
    ctx.fillRect(x - size / 2, y - size / 2, size, size);
    ctx.strokeRect(x - size / 2, y - size / 2, size, size);
  }
  ctx.restore();
}

function drawEditPreview() {
  if (!edit) return;
  const canvas = $('editCanvas');
  const ctx = canvas.getContext('2d');
  ctx.clearRect(0, 0, canvas.width, canvas.height);
  ctx.drawImage(edit.committed, 0, 0);
  const lineWidth = Math.max(2, Math.min(canvas.width, canvas.height) / 180);
  ctx.save();
  ctx.lineWidth = lineWidth;
  ctx.strokeStyle = '#69eed0';
  ctx.setLineDash([lineWidth * 3, lineWidth * 2]);
  if (edit.drag) {
    strokeEditOutline(ctx, $('editShape').value, edit.drag.x, edit.drag.y, edit.drag.w, edit.drag.h, lineWidth);
  } else {
    const op = edit.move?.op || edit.resize?.op || edit.hover;
    if (op) {
      strokeEditOutline(ctx, op.shape, op.x, op.y, op.w, op.h, lineWidth);
      drawEditHandles(ctx, op, canvas, lineWidth);
    }
  }
  ctx.restore();
}

function resizeEditOp(rect, corner, point, width, height) {
  const px = Math.max(0, Math.min(width, point.x));
  const py = Math.max(0, Math.min(height, point.y));
  const anchorX = corner === 'nw' || corner === 'sw' ? rect.x + rect.w : rect.x;
  const anchorY = corner === 'nw' || corner === 'ne' ? rect.y + rect.h : rect.y;
  const next = {
    x: Math.min(anchorX, px),
    y: Math.min(anchorY, py),
    w: Math.abs(anchorX - px),
    h: Math.abs(anchorY - py)
  };
  if (next.w < 4 || next.h < 4) return null;
  return next;
}

function positionEditDelete(op) {
  if (!edit) return;
  const canvas = $('editCanvas');
  const comparison = $('comparison');
  const rect = canvas.getBoundingClientRect();
  const parent = comparison.getBoundingClientRect();
  const button = $('editDelete');
  const size = button.offsetWidth || 28;
  const scale = rect.width / canvas.width;
  const offsetX = rect.left - parent.left;
  const offsetY = rect.top - parent.top;
  const centerX = offsetX + (op.x + op.w / 2) * scale;
  const above = offsetY + op.y * scale - size + 6;
  button.style.left = Math.max(2, Math.min(parent.width - size - 2, centerX - size / 2)) + 'px';
  button.style.top = (above < 2 ? offsetY + op.y * scale + 2 : above) + 'px';
}

function clearEditDeleteTimer() {
  if (editDeleteTimer) {
    clearTimeout(editDeleteTimer);
    editDeleteTimer = null;
  }
}

function hideEditHoverSoon() {
  clearEditDeleteTimer();
  editDeleteTimer = setTimeout(() => {
    editDeleteTimer = null;
    if (edit) setEditHover(null);
  }, 400);
}

function nearEditDelete(event) {
  const button = $('editDelete');
  if (button.hidden) return false;
  const rect = button.getBoundingClientRect();
  const margin = 16;
  return event.clientX >= rect.left - margin
    && event.clientX <= rect.right + margin
    && event.clientY >= rect.top - margin
    && event.clientY <= rect.bottom + margin;
}

function setEditHover(op) {
  if (!edit) return;
  clearEditDeleteTimer();
  if (edit.hover === op) {
    if (op) positionEditDelete(op);
    return;
  }
  edit.hover = op;
  const button = $('editDelete');
  if (op) {
    button.hidden = false;
    positionEditDelete(op);
  } else {
    button.hidden = true;
  }
  drawEditPreview();
}

// Mirrors Detectors.Mask on the server, using the processed image's pixel size.
function applyEditOperation(target, op) {
  const ctx = target.getContext('2d');
  const x0 = Math.max(0, Math.floor(op.x));
  const y0 = Math.max(0, Math.floor(op.y));
  const x1 = Math.min(target.width, Math.ceil(op.x + op.w));
  const y1 = Math.min(target.height, Math.ceil(op.y + op.h));
  const w = x1 - x0;
  const h = y1 - y0;
  if (w < 1 || h < 1) return;

  ctx.save();
  ctx.beginPath();
  if (op.shape === 'circle') {
    ctx.ellipse(x0 + w / 2, y0 + h / 2, w / 2, h / 2, 0, 0, Math.PI * 2);
  } else {
    ctx.rect(x0, y0, w, h);
  }
  ctx.clip();

  if (op.method === 'solid') {
    ctx.fillStyle = '#000';
    ctx.fillRect(x0, y0, w, h);
  } else if (op.method === 'pixelate') {
    const sw = Math.min(6, w);
    const sh = Math.min(6, h);
    const scaled = document.createElement('canvas');
    scaled.width = sw;
    scaled.height = sh;
    const small = scaled.getContext('2d');
    small.imageSmoothingEnabled = false;
    small.drawImage(target, x0, y0, w, h, 0, 0, sw, sh);
    ctx.imageSmoothingEnabled = false;
    ctx.drawImage(scaled, 0, 0, sw, sh, x0, y0, w, h);
    ctx.imageSmoothingEnabled = true;
  } else {
    const radius = Math.max(2, Math.max(w, h) / 9);
    if (typeof ctx.filter !== 'string') {
      // Older WebKit builds lack canvas filters; approximate with a smoothed downscale.
      const sw = Math.max(1, Math.round(w / radius));
      const sh = Math.max(1, Math.round(h / radius));
      const small = document.createElement('canvas');
      small.width = sw;
      small.height = sh;
      const sctx = small.getContext('2d');
      sctx.drawImage(target, x0, y0, w, h, 0, 0, sw, sh);
      ctx.imageSmoothingEnabled = true;
      ctx.drawImage(small, 0, 0, sw, sh, x0, y0, w, h);
      ctx.restore();
      return;
    }
    const pad = Math.ceil(radius * 3);
    const padded = document.createElement('canvas');
    padded.width = w + pad * 2;
    padded.height = h + pad * 2;
    const pctx = padded.getContext('2d');
    // Repeat border pixels so the blur matches SkiaSharp's clamp tile mode.
    pctx.drawImage(target, x0, y0, w, h, pad, pad, w, h);
    pctx.drawImage(target, x0, y0, w, 1, pad, 0, w, pad);
    pctx.drawImage(target, x0, y1 - 1, w, 1, pad, pad + h, w, pad);
    pctx.drawImage(target, x0, y0, 1, h, 0, pad, pad, h);
    pctx.drawImage(target, x1 - 1, y0, 1, h, pad + w, pad, pad, h);
    pctx.drawImage(target, x0, y0, 1, 1, 0, 0, pad, pad);
    pctx.drawImage(target, x1 - 1, y0, 1, 1, pad + w, 0, pad, pad);
    pctx.drawImage(target, x0, y1 - 1, 1, 1, 0, pad + h, pad, pad);
    pctx.drawImage(target, x1 - 1, y1 - 1, 1, 1, pad + w, pad + h, pad, pad);
    ctx.filter = `blur(${radius}px)`;
    ctx.drawImage(padded, 0, 0, padded.width, padded.height, x0 - pad, y0 - pad, padded.width, padded.height);
    ctx.filter = 'none';
  }
  ctx.restore();
}

function rebuildEdit() {
  const ctx = edit.committed.getContext('2d');
  ctx.clearRect(0, 0, edit.width, edit.height);
  ctx.drawImage(edit.base, 0, 0);
  for (const op of edit.ops) applyEditOperation(edit.committed, op);
}

async function commitEditResult() {
  if (!edit) return;
  const { item, committed } = edit;
  const version = item.editVersion = (item.editVersion || 0) + 1;
  const format = item.result?.format || 'png';
  const type = format === 'jpeg' ? 'image/jpeg' : format === 'webp' ? 'image/webp' : 'image/png';
  edit.pending = new Promise(resolve => committed.toBlob(resolve, type, format === 'png' ? undefined : 0.9));
  const blob = await edit.pending;
  if (!blob || item.editVersion !== version || !item.result) return;
  const url = URL.createObjectURL(blob);
  const previous = item.result.url;
  item.result = { ...item.result, blob, url };
  if (items[selected] === item) $('processed').src = url;
  if (previous && previous !== url) URL.revokeObjectURL(previous);
}

function endEdit() {
  if (!editing) return false;
  editing = false;
  edit = null;
  const canvas = $('editCanvas');
  canvas.hidden = true;
  canvas.style.cursor = '';
  canvas.onpointerdown = canvas.onpointermove = canvas.onpointerup = canvas.onpointercancel = canvas.onpointerleave = null;
  clearEditDeleteTimer();
  $('editDelete').hidden = true;
  $('comparison').classList.remove('editing');
  $('editBar').hidden = true;
  $('edit').hidden = !items[selected]?.result;
  $('edit').disabled = false;
  $('zip').disabled = false;
  return true;
}

function exitEdit() {
  if (!endEdit()) return;
  renderResult();
  updateZip();
}

async function enterEdit() {
  const item = items[selected];
  if (!item?.result || busy || editing || $('lightbox').open) return;
  if (!item.editOps) item.editOps = [];
  if (!item.editHistory) item.editHistory = [];
  if (!item.editRedo) item.editRedo = [];

  let reconstruct = Boolean(item.result.masks?.length) && !item.autoFallback;
  const image = new Image();
  let width;
  let height;
  if (reconstruct) {
    image.src = item.url;
    try {
      await image.decode();
    } catch {
      // The browser cannot preview this input format (for example TIFF or PDF):
      // fall back to the server result so manual masks still work.
      reconstruct = false;
      item.autoFallback = true;
      item.editOps = item.editOps.filter(op => !op.auto);
      item.editHistory = [];
      item.editRedo = [];
    }
  }
  if (reconstruct) {
    if (items[selected] !== item || busy || editing) return;
    width = item.result.width || image.naturalWidth;
    height = item.result.height || image.naturalHeight;
  } else {
    if (!item.editBase) item.editBase = item.result.blob;
    const baseUrl = URL.createObjectURL(item.editBase);
    image.src = baseUrl;
    try {
      await image.decode();
    } catch {
      URL.revokeObjectURL(baseUrl);
      return;
    }
    URL.revokeObjectURL(baseUrl);
    if (items[selected] !== item || busy || editing) return;
    width = image.naturalWidth;
    height = image.naturalHeight;
  }
  const base = document.createElement('canvas');
  base.width = width;
  base.height = height;
  const baseContext = base.getContext('2d');
  if (reconstruct) {
    baseContext.imageSmoothingEnabled = true;
    baseContext.imageSmoothingQuality = 'high';
    baseContext.drawImage(image, 0, 0, width, height);
  } else {
    baseContext.drawImage(image, 0, 0);
  }

  const committed = document.createElement('canvas');
  committed.width = width;
  committed.height = height;
  committed.getContext('2d').drawImage(base, 0, 0);
  for (const op of item.editOps) applyEditOperation(committed, op);

  const canvas = $('editCanvas');
  canvas.width = width;
  canvas.height = height;
  canvas.getContext('2d').drawImage(committed, 0, 0);
  canvas.hidden = false;

  edit = {
    item, width, height, base, committed,
    ops: item.editOps, history: item.editHistory, redo: item.editRedo,
    drag: null, move: null, resize: null, hover: null, pending: Promise.resolve()
  };
  editing = true;
  $('editMethod').value = $('mode').value;
  $('comparison').classList.add('editing');
  $('editBar').hidden = false;
  $('edit').hidden = true;
  $('download').disabled = true;
  $('zip').disabled = true;
  updateEditControls();
  split(0);
  status(() => t('editHint'));

  canvas.onpointerdown = event => {
    if (!edit || event.button !== 0 || !event.isPrimary) return;
    event.preventDefault();
    event.stopPropagation();
    canvas.setPointerCapture(event.pointerId);
    const point = editPoint(event);
    const corner = hitEditCorner(point);
    setEditHover(null);
    if (corner) {
      edit.resize = {
        op: corner.op,
        corner: corner.corner,
        start: point,
        rect: { x: corner.op.x, y: corner.op.y, w: corner.op.w, h: corner.op.h },
        pushed: false
      };
      drawEditPreview();
      return;
    }
    const op = hitEditOp(point);
    if (op) {
      edit.move = { op, start: point, x0: op.x, y0: op.y, pushed: false };
      drawEditPreview();
      return;
    }
    edit.start = point;
    edit.drag = { x: point.x, y: point.y, w: 0, h: 0 };
    drawEditPreview();
  };
  canvas.onpointermove = event => {
    if (!edit) return;
    const point = editPoint(event);
    if (edit.resize) {
      event.preventDefault();
      const { op, corner, rect } = edit.resize;
      const next = resizeEditOp(rect, corner, point, edit.width, edit.height);
      if (next) {
        if (!edit.resize.pushed) {
          pushEditHistory();
          edit.resize.pushed = true;
        }
        op.x = next.x;
        op.y = next.y;
        op.w = next.w;
        op.h = next.h;
        rebuildEdit();
        drawEditPreview();
      }
      return;
    }
    if (edit.move) {
      event.preventDefault();
      const { op, start, x0, y0 } = edit.move;
      const dx = Math.max(-x0, Math.min(edit.width - x0 - op.w, point.x - start.x));
      const dy = Math.max(-y0, Math.min(edit.height - y0 - op.h, point.y - start.y));
      if (!edit.move.pushed && (dx || dy)) {
        pushEditHistory();
        edit.move.pushed = true;
      }
      if (edit.move.pushed) {
        op.x = x0 + dx;
        op.y = y0 + dy;
        rebuildEdit();
        drawEditPreview();
      }
      return;
    }
    if (edit.drag) {
      event.preventDefault();
      edit.drag = normalizeDrag(edit.start, point);
      drawEditPreview();
      return;
    }
    const corner = hitEditCorner(point);
    const hit = corner ? corner.op : hitEditOp(point);
    canvas.style.cursor = corner
      ? (corner.corner === 'nw' || corner.corner === 'se' ? 'nwse-resize' : 'nesw-resize')
      : hit ? 'move' : 'crosshair';
    if (hit) setEditHover(hit);
    else if (edit.hover) {
      if (nearEditDelete(event)) hideEditHoverSoon();
      else setEditHover(null);
    }
  };
  const finish = event => {
    if (!edit) return;
    if (canvas.hasPointerCapture(event.pointerId)) canvas.releasePointerCapture(event.pointerId);
    if (edit.resize) {
      const changed = edit.resize.pushed;
      edit.resize = null;
      if (changed) {
        updateEditControls();
        commitEditResult();
      }
      setEditHover(hitEditOp(editPoint(event)));
      drawEditPreview();
      return;
    }
    if (edit.move) {
      const moved = edit.move.pushed;
      edit.move = null;
      if (moved) {
        updateEditControls();
        commitEditResult();
      }
      setEditHover(hitEditOp(editPoint(event)));
      drawEditPreview();
      return;
    }
    if (!edit.drag) return;
    const drag = edit.drag;
    edit.drag = null;
    if (drag.w >= 4 && drag.h >= 4) {
      const op = {
        shape: $('editShape').value,
        method: $('editMethod').value,
        ...drag
      };
      pushEditHistory();
      edit.ops.push(op);
      applyEditOperation(edit.committed, op);
      updateEditControls();
      commitEditResult();
    }
    drawEditPreview();
  };
  canvas.onpointerup = finish;
  canvas.onpointercancel = () => {
    if (!edit) return;
    if (edit.resize) {
      const { op, rect, pushed } = edit.resize;
      if (pushed) {
        edit.history.pop();
        op.x = rect.x;
        op.y = rect.y;
        op.w = rect.w;
        op.h = rect.h;
        rebuildEdit();
      }
      edit.resize = null;
    }
    if (edit.move) {
      const { op, x0, y0, pushed } = edit.move;
      if (pushed) {
        edit.history.pop();
        op.x = x0;
        op.y = y0;
        rebuildEdit();
      }
      edit.move = null;
    }
    edit.drag = null;
    drawEditPreview();
  };
  canvas.onpointerleave = event => {
    if (!edit || event.relatedTarget === $('editDelete')) return;
    setEditHover(null);
  };
}

function deleteEditOp(op) {
  if (!edit || !op) return;
  const index = edit.ops.indexOf(op);
  if (index < 0) return;
  pushEditHistory();
  edit.ops.splice(index, 1);
  clearEditDeleteTimer();
  edit.hover = null;
  $('editDelete').hidden = true;
  rebuildEdit();
  drawEditPreview();
  updateEditControls();
  commitEditResult();
}

function applyEditSnapshot(snapshot) {
  edit.ops.length = 0;
  edit.ops.push(...snapshot);
  clearEditDeleteTimer();
  edit.hover = null;
  $('editDelete').hidden = true;
  rebuildEdit();
  drawEditPreview();
  updateEditControls();
  commitEditResult();
}

function undoEdit() {
  if (!edit || !edit.history.length) return;
  edit.redo.push(cloneEditOps(edit.ops));
  applyEditSnapshot(edit.history.pop());
}

function redoEdit() {
  if (!edit || !edit.redo.length) return;
  edit.history.push(cloneEditOps(edit.ops));
  applyEditSnapshot(edit.redo.pop());
}

$('editDelete').onclick = () => deleteEditOp(edit?.hover);
$('editDelete').onpointerenter = clearEditDeleteTimer;
$('editDelete').onpointermove = clearEditDeleteTimer;
$('editDelete').onpointerleave = () => {
  if (edit) hideEditHoverSoon();
};

$('edit').onclick = enterEdit;
$('editDone').onclick = exitEdit;
$('editUndo').onclick = undoEdit;
$('editRedo').onclick = redoEdit;
document.addEventListener('keydown', event => {
  if (!editing || !edit) return;
  const target = event.target;
  if (target instanceof Element && target.closest('input, textarea, [contenteditable="true"]')) return;
  if (event.ctrlKey || event.metaKey) {
    const key = event.key.toLowerCase();
    if (key === 'z' && !event.shiftKey) {
      event.preventDefault();
      undoEdit();
    } else if (key === 'y' || (key === 'z' && event.shiftKey)) {
      event.preventDefault();
      redoEdit();
    }
    return;
  }
  if ((event.key === 'Delete' || event.key === 'Backspace') && edit.hover) {
    event.preventDefault();
    deleteEditOp(edit.hover);
  }
});

function download(url, name) {
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  link.click();
}

function outputName(file, result) {
  const stem = file.name.replace(/\.[^.]+$/, '').replace(/[\\/:*?"<>|\x00-\x1f]/g, '_');
  return (stem || 'image') + '-blurred' + (result?.extension || '.png');
}

$('download').onclick = () => {
  const { file, result } = items[selected];
  if (result) download(result.url, outputName(file, result));
};

$('zip').onclick = downloadZip;
async function downloadZip() {
  const version = batchVersion;
  const entries = items.flatMap(({ file, result }, index) => result
    ? [{ name: (index + 1) + '-' + outputName(file, result), blob: result.blob }]
    : []);
  const button = $('zip');
  button.disabled = true;
  updateZip();
  try {
    const archive = await createZip(entries);
    if (version !== batchVersion) return;
    const url = URL.createObjectURL(archive);
    download(url, 'anonymized-images.zip');
    setTimeout(() => URL.revokeObjectURL(url), 60000);
  } catch (error) {
    if (version === batchVersion) status(() => t('zipError'), 'error');
  } finally {
    button.disabled = false;
    updateZip();
  }
}
