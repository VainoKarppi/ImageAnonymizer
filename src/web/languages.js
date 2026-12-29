'use strict';

// Each file in ./localizations/ holds one language:
//   { "name": "English", "order": 0, "messages": { "key": "text" } }
// The server lists the files at ./localizations/languages.json, so adding a language
// only requires adding its JSON file. Missing keys fall back to English.
const language = document.getElementById('language');
const languageCookie = 'ImageAnonymizerLanguage=';
const manifestUrl = './localizations/languages.json';
const localizationDirectory = './localizations/';

let languageCodes = [];
let fallbackCode = 'en';
let messages = new Map();
let fallbackMessages = {};
let preferred = null;
let languageChosen = false;
let i18nLoaded = false;

function saveLanguage(code) {
  try { localStorage.setItem('language', code); } catch {}
  try {
    document.cookie = languageCookie + code + '; Path=/; Max-Age=31536000; SameSite=Lax';
  } catch {}
}

function readLanguage() {
  try {
    const cookie = document.cookie.split('; ').find(entry => entry.startsWith(languageCookie));
    const code = cookie?.slice(languageCookie.length);
    if (languageCodes.includes(code)) return code;
  } catch {}
  try { return localStorage.getItem('language'); } catch { return null; }
}

function resolveLanguage(defaultLanguage = fallbackCode, browserLanguages = navigator.languages) {
  if (languageCodes.includes(preferred)) return preferred;
  if (defaultLanguage !== 'automatic') {
    return languageCodes.includes(defaultLanguage) ? defaultLanguage : fallbackCode;
  }
  const candidates = browserLanguages?.length ? browserLanguages : [navigator.language || fallbackCode];
  return candidates.map(code => code.toLowerCase().split('-')[0])
    .find(code => languageCodes.includes(code)) || fallbackCode;
}

function t(key, ...values) {
  const template = messages.get(language.value)?.[key] ?? fallbackMessages[key];
  if (typeof template !== 'string') return key;
  return template.replace(/\{(\d+)\}/g, (_, i) => values[i]);
}

function translate() {
  if (!languageCodes.length) return;
  document.documentElement.lang = language.value;
  for (const element of document.querySelectorAll('[data-text]')) {
    element.textContent = t(element.dataset.text);
  }
  for (const element of document.querySelectorAll('[data-label]')) {
    element.setAttribute(element.matches('img') ? 'alt' : 'aria-label', t(element.dataset.label));
  }
}

function refreshWorkspaceIfReady() {
  if (typeof refreshWorkspace === 'function') refreshWorkspace();
}

function bindLanguageControls() {
  if (!language) return;
  language.onchange = () => {
    languageChosen = true;
    preferred = language.value;
    saveLanguage(preferred);
    window.external?.sendMessage?.('language:' + preferred);
    translate();
    refreshWorkspaceIfReady();
  };

  const desktop = window.external;
  if (!desktop?.receiveMessage || !desktop?.sendMessage) return;

  // The desktop WebView can reopen on a different port. Cookies follow the host,
  // while localStorage also supports older installs and clients that block cookies.
  desktop.receiveMessage(message => {
    if (languageChosen || typeof message !== 'string' || !message.startsWith('language:')) return;
    const saved = message.slice(9);
    if (!languageCodes.includes(saved)) return;
    preferred = language.value = saved;
    saveLanguage(saved);
    translate();
    refreshWorkspaceIfReady();
  });

  const requestSavedLanguage = () => desktop.sendMessage('language:get');
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', requestSavedLanguage);
  } else {
    requestSavedLanguage();
  }
}

const i18nReady = (async () => {
  try {
    const manifestResponse = await fetch(manifestUrl, { cache: 'no-store' });
    if (!manifestResponse.ok) throw Error();
    const codes = await manifestResponse.json();
    if (!Array.isArray(codes) || !codes.length) throw Error();

    const entries = (await Promise.all(codes.map(async code => {
      try {
        const response = await fetch(localizationDirectory + encodeURIComponent(code) + '.json', { cache: 'no-store' });
        if (!response.ok) return null;
        const data = await response.json();
        if (!data || !data.messages || typeof data.messages !== 'object') return null;
        return { code, name: typeof data.name === 'string' ? data.name : code, messages: data.messages };
      } catch {
        return null;
      }
    }))).filter(Boolean);
    if (!entries.length) throw Error();

    languageCodes = entries.map(entry => entry.code);
    fallbackCode = languageCodes.includes('en') ? 'en' : languageCodes[0];
    messages = new Map(entries.map(entry => [entry.code, entry.messages]));
    fallbackMessages = messages.get(fallbackCode) || {};

    if (language) {
      language.replaceChildren(...entries.map(entry => new Option(entry.name, entry.code)));
    }
    preferred = readLanguage();
    if (languageCodes.includes(preferred)) saveLanguage(preferred);
    if (language) language.value = resolveLanguage();
    i18nLoaded = true;
    translate();
    bindLanguageControls();
  } catch {
    // Standalone file:// mode or missing data: keep the page's built-in English text.
  }
})();

const licenseDialog = document.getElementById('licenseDialog');
const documentList = document.getElementById('documentList');
const licenseText = document.getElementById('licenseText');
document.getElementById('licenses').onclick = async () => {
  licenseDialog.showModal();
  if (documentList.length) return;
  licenseText.textContent = '…';
  try {
    const response = await fetch('./licenses');
    if (!response.ok) throw Error();
    const documents = await response.json();
    if (!Object.keys(documents).length) throw Error();
    documentList.replaceChildren(...Object.keys(documents).map(name => new Option(name)));
    documentList.onchange = () => {
      licenseText.textContent = documents[documentList.value];
      licenseText.scrollTop = 0;
    };
    documentList.onchange();
  } catch {
    licenseText.textContent = t('unavailable');
  }
};