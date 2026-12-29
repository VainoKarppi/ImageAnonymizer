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
let progressStartedAt = 0;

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
  $('largeStage').append($('comparison'));
  $('lightboxTitle').textContent = items[selected].file.name;
  $('lightbox').showModal();
}
$('expand').onclick = enlarge;
$('stage').onclick = event => {
  if (!divider.contains(event.target) && !$('expand').hidden) enlarge();
};
$('lightboxClose').onclick = () => $('lightbox').close();
$('lightbox').onclick = event => {
  if (event.target === $('lightbox')) $('lightbox').close();
};
$('lightbox').onclose = () => $('stage').append($('comparison'));

const supportedTypes = ['image/jpeg', 'image/png', 'image/webp'];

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

function updateZip() {
  const ready = items.filter(item => item.result).length;
  $('zip').textContent = $('zip').disabled ? t('preparing')
    : ready === items.length ? t('all') : t('some', ready);
}

function refreshWorkspace() {
  $('formats').textContent = formats();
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
  $('targetHint').hidden = hasTargets();
  $('saveDefaults').disabled = !hasTargets();
  $('process').disabled = busy || !items.length || !hasTargets();
  $('process').textContent = busy ? t('busy')
    : items.length > 1 ? t('batch', items.length) : t('process');
}

function setBusy(value) {
  busy = value;
  for (const id of ['file', 'mode', 'resolution', 'faceConfidence', 'plateConfidence', 'faces', 'plates']) {
    $(id).disabled = value;
  }
  updateResolution();
  updateProcess();
}

function clearResults() {
  batchVersion++;
  for (const item of items) {
    if (item.result) URL.revokeObjectURL(item.result.url);
    item.result = null;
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
  $('download').disabled = !result;
  $('processed').hidden = $('overlay').hidden = $('processedMeta').hidden = true;
  $('processed').removeAttribute('src');
  if (result) {
    $('processed').src = result.url;
    $('processed').hidden = $('overlay').hidden = $('processedMeta').hidden = false;
    $('processedMeta').textContent = '→ ' + result.size;
    split(50);
  }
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
  selected = index;
  const { file, url } = items[index];
  $('images').selectedIndex = index;
  $('prev').disabled = index === 0;
  $('next').disabled = index === items.length - 1;
  $('toolbar').hidden = items.length === 1;
  $('empty').hidden = true;
  $('stage').hidden = $('expand').hidden = true;
  $('originalMeta').textContent = '';
  $('fileInfo').textContent = file.name + ' · ' + (file.size / 1048576).toFixed(2) + ' MiB';
  $('original').src = url;
  renderResult();
}

$('original').onload = () => {
  const { naturalWidth, naturalHeight } = $('original');
  $('comparison').style.setProperty('--ratio', naturalWidth / naturalHeight);
  $('originalMeta').textContent = naturalWidth + ' × ' + naturalHeight;
  $('stage').hidden = $('expand').hidden = false;
  if (items[selected].result) split(50);
};
$('original').onerror = previewError;
function previewError() {
  items[selected].previewFailed = true;
  $('fileInfo').textContent = items[selected].file.name + ' · ' + t('invalid');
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
    (file.type ? supportedTypes.includes(file.type) : /\.(jpe?g|png|webp)$/i.test(file.name)));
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
        default_language: language.value
      })
    });
    if (!response.ok) throw Error();
    message.textContent = t('defaultsSaved');
  } catch {
    message.textContent = t('defaultsError');
  } finally {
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
    message.textContent = t('defaultsReset');
  } catch {
    message.textContent = t('defaultsResetError');
  } finally {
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

async function processImage(file, params) {
  const form = new FormData();
  form.append('file', file);
  const response = await fetch('./blur?' + params, {
    method: 'POST',
    body: form
  });

  if (!response.ok) {
    const key = {400: 'badImage', 413: 'tooLarge', 422: 'options'}[response.status] || 'failed';
    throw Object.assign(new Error(), {key, status: response.status});
  }

  const blob = await response.blob();
  if (blob.type !== 'image/png') {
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

  return {
    blob, url: image.src, counts,
    size: image.naturalWidth + ' × ' + image.naturalHeight,
    warning: counts.some(([count]) => count === 0)
  };
}

function download(url, name) {
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  link.click();
}

function outputName(file) {
  const stem = file.name.replace(/\.[^.]+$/, '').replace(/[\\/:*?"<>|\x00-\x1f]/g, '_');
  return (stem || 'image') + '-blurred.png';
}

$('download').onclick = () => {
  const { file, result } = items[selected];
  if (result) download(result.url, outputName(file));
};

$('zip').onclick = downloadZip;
async function downloadZip() {
  const version = batchVersion;
  const entries = items.flatMap(({ file, result }, index) => result
    ? [{ name: (index + 1) + '-' + outputName(file), blob: result.blob }]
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
