'use strict';
const $ = (selector, root = document) => root.querySelector(selector);
const all = (selector, root = document) => [...root.querySelectorAll(selector)];
const reduced = matchMedia('(prefers-reduced-motion: reduce)');
const pointer = matchMedia('(hover: hover) and (pointer: fine)');
const header = $('header');
const menu = $('.burger');
const navLinks = all('#links a');
const sections = [...navLinks.map(a => $(a.hash)), $('#download')];
const hero = $('#overview');

function showMenu(open) {
  menu.setAttribute('aria-expanded', String(open));
  header.classList.toggle('open', open);
}
menu.addEventListener('click', () => {
  const open = !header.classList.contains('open');
  showMenu(open);
  if (open) navLinks[0].focus();
});
document.addEventListener('click', e => {
  if (!menu.contains(e.target)) showMenu(false);
});
document.addEventListener('focusin', e => {
  if (!header.contains(e.target)) showMenu(false);
});
document.addEventListener('keydown', e => {
  if (e.key === 'Escape' && header.classList.contains('open')) {
    showMenu(false);
    menu.focus();
  }
});
matchMedia('(max-width:720px)').addEventListener('change', () => showMenu(false));
let navFrame;
function updateNav() {
  navFrame = null;
  header.classList.toggle('solid', scrollY > 32);
  const current = sections.filter(s => s.getBoundingClientRect().top <= innerHeight * .33).pop();
  for (const a of navLinks) {
    if (current && a.hash === '#' + current.id) a.setAttribute('aria-current', 'location');
    else a.removeAttribute('aria-current');
  }
}
function scheduleNav() {
  if (!navFrame) navFrame = requestAnimationFrame(updateNav);
}
addEventListener('scroll', scheduleNav, { passive: true });
addEventListener('resize', scheduleNav);
updateNav();

if ('IntersectionObserver' in window && !reduced.matches) {
  const observer = new IntersectionObserver(entries => {
    for (const entry of entries) if (entry.isIntersecting) {
      entry.target.classList.remove('waiting');
      observer.unobserve(entry.target);
    }
  }, { rootMargin: '0px 0px 45px' });
  for (const block of all('.reveal')) {
    if (block.getBoundingClientRect().top > innerHeight) block.classList.add('waiting');
    observer.observe(block);
  }
}
const stars = $('.stars');
for (let i = 0; i < 125; i++) {
  const star = document.createElement('i');
  const size = i % 7 ? 1 : 2;
  Object.assign(star.style, {
    width: size + 'px', height: size + 'px',
    left: (i * 37.739 % 100) + '%', top: (i * i * .718 % 63) + '%',
    opacity: .32 + i % 6 / 10
  });
  stars.append(star);
}
const landing = $('.landing');
function tilt(x, y) {
  landing.style.setProperty('--rx', y + 'deg');
  landing.style.setProperty('--ry', x + 'deg');
}
hero.addEventListener('pointermove', event => {
  if (reduced.matches || !pointer.matches || innerWidth <= 940) return;
  tilt((event.clientX / innerWidth - .5) * 7, (.5 - event.clientY / innerHeight) * 6);
});
hero.addEventListener('pointerleave', () => tilt(0, 0));

// Decode before switching. A slower request must never replace a newer selection.
const sources = new Map();
function ready(src) {
  if (!sources.has(src)) {
    const image = new Image();
    image.src = src;
    sources.set(src, image.decode().catch(() => { sources.delete(src); }));
  }
  return sources.get(src);
}
function swap(image, src, alt) {
  if (image.getAttribute('src') === src) return;
  if (!reduced.matches && image.animate) {
    const previous = image.cloneNode();
    previous.alt = '';
    previous.removeAttribute('loading');
    previous.style.cssText = 'position:absolute;inset:0;pointer-events:none;z-index:auto';
    image.after(previous);
    const fade = previous.animate([{opacity:1},{opacity:0}], {duration:430, easing:'ease-out'});
    fade.onfinish = fade.oncancel = () => previous.remove();
  }
  image.src = src;
  image.alt = alt;
}
function choice(selector, onSelect) {
  const buttons = all(selector);
  for (const [index, button] of buttons.entries()) {
    button.addEventListener('click', () => {
      buttons.forEach(b => b.setAttribute('aria-pressed', String(b === button)));
      onSelect(button);
    });
    button.addEventListener('keydown', event => {
      const step = {ArrowRight:1, ArrowLeft:-1, ArrowUp:-1, ArrowDown:1}[event.key];
      if (!step) return;
      event.preventDefault();
      const next = buttons[(index + step + buttons.length) % buttons.length];
      next.focus();
      next.click();
    });
  }
}
const walls = ['orchid','blue','ember','jade'];
const titles = all('[data-wall]').map(button => button.getAttribute('aria-label'));
const colors = ['#dbbaff','#a9d2ff','#ffb996','#98e5cb'];
let sceneRequest = 0;
choice('[data-wall]', async button => {
  const request = ++sceneRequest;
  const name = button.dataset.wall;
  const index = walls.indexOf(name);
  const wallpaper = 'assets/' + name + '.webp';
  const app = 'assets/ui-' + name + '.webp';
  await Promise.all([ready(wallpaper), ready(app)]);
  if (request !== sceneRequest) return;
  swap($('.scene img'), wallpaper, '');
  swap($('.stage img'), app, 'WallSwitch library with ' + titles[index] + ' and a five-minute shuffle');
  hero.style.setProperty('--scene-accent', colors[index]);
  $('.wall-name').textContent = titles[index];
});

const pair = $('.pair');
const monitors = all('.monitor');
const individual = [1, 2];
let shared = 1;
let displayRequest = 0;
async function display() {
  const request = ++displayRequest;
  const button = $('[data-mode][aria-pressed=true]');
  const mode = button.dataset.mode;
  const separate = mode === 'independent';
  const scenes = separate ? individual.slice() : [shared, shared];
  const files = scenes.map(i => 'assets/' + walls[i] + '.webp');
  await Promise.all(files.map(ready));
  if (request !== displayRequest) return;
  pair.dataset.layout = mode;
  monitors.forEach((monitor, i) => {
    const screen = $('span', monitor);
    screen.style.backgroundImage = 'url(' + files[i] + ')';
    monitor.setAttribute('aria-label', 'Change ' + (separate ? (i ? 'right' : 'left') : 'shared') + ' wallpaper, currently ' + titles[scenes[i]]);
    if (!reduced.matches && screen.animate) screen.animate([{opacity:.5},{opacity:1}], {duration:340});
  });
  const glow = ['#7d509e','#38508d','#924340','#236960'];
  $('.monitor-demo').style.setProperty('--left-color', glow[scenes[0]]);
  $('.monitor-demo').style.setProperty('--right-color', glow[scenes[1]]);
  $('#mode-status').textContent = button.textContent + ' · ' + (separate ? scenes.map(i => titles[i]).join(' and ') : titles[shared]);
}
choice('[data-mode]', display);
monitors.forEach((monitor, i) => monitor.addEventListener('click', () => {
  if ($('[data-mode=independent]').getAttribute('aria-pressed') === 'true') {
    do { individual[i] = (individual[i] + 1) % walls.length; } while (individual[i] === individual[1-i]);
  } else shared = (shared + 1) % walls.length;
  display();
}));

const looks = {
  classic: 'Solid charcoal panels keep the controls easy to pick out.',
  glass: 'A soft blur of your primary wallpaper shows through translucent panels.',
  oled: 'A black backdrop puts your wallpaper front and center.',
  light: 'A bright library sits between darker playback and navigation controls.',
  adaptive: 'The interface picks up its accent color from the wallpaper on your main display.'
};
let themeRequest = 0;
choice('[data-theme]', async button => {
  const request = ++themeRequest;
  const name = button.dataset.theme;
  const source = 'assets/ui-' + name + '.webp';
  await ready(source);
  if (request !== themeRequest) return;
  swap($('.theme-shot img'), source, button.textContent + ' theme with Ember Ridge');
  $('#theme-description').textContent = looks[name];
});
const sliders = all('.sliders input');
function edit() {
  const [zoom, brightness, saturation] = sliders.map(input => input.valueAsNumber);
  $('.canvas img').style.transform = 'scale(' + zoom / 100 + ')';
  $('.canvas img').style.filter = 'brightness(' + brightness + '%) saturate(' + saturation + '%)';
  sliders.forEach(input => {
    const value = input.id === 'zoom' ? (input.value / 100).toFixed(2) + '×' : input.value + '%';
    input.setAttribute('aria-valuetext', value);
    $('output[for=' + input.id + ']').value = value;
    input.style.setProperty('--value', ((input.value - input.min) / (input.max - input.min)) * 100 + '%');
  });
}
sliders.forEach(input => input.addEventListener('input', edit));
$('#reset').addEventListener('click', () => {
  sliders.forEach(input => input.value = input.defaultValue);
  edit();
});
edit();

const dialog = $('dialog');
const video = $('video');
const large = $('#large');
for (const button of all('[data-view],[data-image],[data-film]')) {
  button.addEventListener('click', () => {
    const film = button.hasAttribute('data-film');
    large.hidden = film;
    $('#film').hidden = !film;
    if (film) {
      $('#dialog-title').textContent = 'Live wallpaper preview';
      video.src = video.canPlayType('video/mp4; codecs="avc1.640028"') ?
        'assets/northern-drift.mp4' : 'assets/northern-drift.webm';
    } else {
      const image = $('img', button);
      large.src = image ? image.src : 'assets/ui-' + button.dataset.image + '.webp';
      large.alt = image ? image.alt : button.dataset.label;
      $('#dialog-title').textContent = large.alt;
    }
    dialog.showModal();
    if (film) video.play().catch(() => {});
  });
}
$('#dismiss').addEventListener('click', () => dialog.close());
dialog.addEventListener('click', e => {
  const r = dialog.getBoundingClientRect();
  if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) dialog.close();
});
dialog.addEventListener('close', () => {
  if (video.hasAttribute('src')) {
    video.pause();
    video.removeAttribute('src');
    video.load();
  }
});

// Release data is optional. The HTML also works offline from the API, or without JS.
if ($('#updates')) {
  const repo = 'Prism99-collab/WallSwitch';
  const releases = 'https://github.com/' + repo + '/releases/';
  const downloads = all('a[href*="/latest/download/"]').map(link => ({
    link, href: link.href, name: link.href.split('/').pop()
  }));
  const interval = 10 * 60 * 1000;
  let nextCheck = 0;
  let checking = false;
  let timer;

  function highlights(body) {
    // Show the introduction and first few changes. Never inject GitHub HTML or links.
    const fragment = document.createDocumentFragment();
    const list = document.createElement('ul');
    const content = body.split(/^#{1,6}\s+(?:install|download|upgrad|checksum|requirements|full changelog)/im)[0];
    for (const line of content.split(/\r?\n/)) {
      const text = line.trim().replace(/!?\[([^\]]+)\]\([^)]+\)/g, '$1').replace(/\*\*|__|`/g, '');
      if (!text || /^(?:#|<|---|https?:)/.test(text)) continue;
      const bullet = /^[-*+]\s+/.test(text);
      if (!bullet && (fragment.childNodes.length || list.childNodes.length)) continue;
      const item = document.createElement(bullet ? 'li' : 'p');
      const copy = text.replace(/^[-*+]\s+/, '');
      item.textContent = copy.length > 360 ? copy.slice(0, 357) + '…' : copy;
      (bullet ? list : fragment).append(item);
      if (list.childNodes.length === 4) break;
    }
    if (list.childNodes.length) fragment.append(list);
    return fragment;
  }

  function displayRelease(release) {
    const tag = release?.tag_name;
    const date = new Date(release?.published_at);
    const valid = release?.draft === false && release.prerelease === false &&
      typeof tag === 'string' && /^v?\d+(\.\d+){1,3}$/.test(tag) &&
      release.html_url === releases + 'tag/' + tag && release.published_at &&
      Number.isFinite(date.getTime()) && Array.isArray(release.assets);
    const version = valid ? tag.replace(/^v/, '') : '';
    $('#release-name').textContent = valid ? 'WallSwitch ' + version : 'Latest release';
    $('#release-version').textContent = valid ? 'v' + version : 'Latest release';
    $('#update-label').textContent = valid ? 'What’s new in ' + version : 'What’s new';
    const time = $('#updates time');
    time.hidden = !valid;
    time.dateTime = valid ? date.toISOString() : '';
    time.textContent = valid ? date.toLocaleDateString('en-US', {dateStyle:'medium', timeZone:'UTC'}) : '';
    $('#highlights').replaceChildren(highlights(valid && typeof release.body === 'string' ? release.body : ''));

    // Only ever use the trusted paths in the page. Hide unavailable packages.
    const assets = new Set(valid ? release.assets.filter(a => a?.state === 'uploaded').map(a => a.name) : []);
    for (const { link, href, name } of downloads) {
      const missing = valid && !assets.has(name);
      if (link.closest('.cta')) link.href = missing ? releases + 'latest' : href;
      else link.hidden = missing;
    }
  }

  async function refreshRelease() {
    clearTimeout(timer);
    if (document.hidden || checking) return;
    if (Date.now() < nextCheck) {
      timer = setTimeout(refreshRelease, nextCheck - Date.now());
      return;
    }
    checking = true;
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 7000);
    nextCheck = Date.now() + interval;
    try {
      const response = await fetch('https://api.github.com/repos/' + repo + '/releases/latest', {
        credentials: 'omit', referrerPolicy: 'no-referrer', cache: 'no-cache', signal: controller.signal
      });
      if (!response.ok) {
        if (response.status === 403 || response.status === 429) {
          const reset = Number(response.headers.get('x-ratelimit-reset')) * 1000;
          const retry = Number(response.headers.get('retry-after')) * 1000;
          nextCheck = Math.max(nextCheck, reset || 0, Date.now() + (retry || 0));
        }
        displayRelease(null);
      } else {
        displayRelease(await response.json());
      }
    } catch {
      displayRelease(null);
      nextCheck = Date.now() + 60000;
    } finally {
      clearTimeout(timeout);
      checking = false;
      if (!document.hidden) timer = setTimeout(refreshRelease, Math.max(0, nextCheck - Date.now()));
    }
  }
  document.addEventListener('visibilitychange', refreshRelease);
  window.addEventListener('pageshow', refreshRelease);
  window.addEventListener('online', refreshRelease);
  refreshRelease();
}
