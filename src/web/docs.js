'use strict';

// Standalone HTML mode: documentation is available with no backend or network.
if (location.protocol === 'file:') {
  document.querySelector('.back-link').href = './index.html';
  const syncView = () => document.body.dataset.view = location.hash ? 'docs' : 'app';
  window.addEventListener('hashchange', syncView);
  syncView();
  document.querySelectorAll('.server-only').forEach(element => {
    element.hidden = true;
  });
} else {
  document.getElementById('docsLink').href = './docs';
  const endpoint = new URL('./blur', location.href).href;
  for (const element of document.querySelectorAll('.blur-url')) element.textContent = endpoint;
  const base = new URL('./', location.href).href;
  for (const element of document.querySelectorAll('.api-base')) element.textContent = base;
}

for (const button of document.querySelectorAll('[data-copy]')) {
  button.addEventListener('click', async () => {
    const value = document.getElementById(button.dataset.copy).innerText;

    try {
      if (navigator.clipboard && window.isSecureContext) {
        await navigator.clipboard.writeText(value);
      } else {
        const area = document.createElement('textarea');
        area.value = value;
        area.style.position = 'fixed';
        area.style.opacity = '0';
        document.body.appendChild(area);
        area.select();

        const copied = document.execCommand('copy');
        area.remove();
        if (!copied) {
          throw Error('Copy unavailable');
        }
      }

      button.dataset.text = 'copied';
    } catch {
      button.dataset.text = 'copyFailed';
    }

    const label = () => i18nLoaded ? t(button.dataset.text)
      : {copy: 'Copy', copied: 'Copied', copyFailed: 'Select and copy the code manually'}[button.dataset.text];
    button.textContent = label();
    setTimeout(() => {
      button.dataset.text = 'copy';
      button.textContent = label();
    }, 1500);
  });
}
