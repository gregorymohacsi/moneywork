'use strict';

const menuButton = document.querySelector('.menu-toggle');
const menu = document.querySelector('#menu');
function setMenu(open) {
  menuButton.setAttribute('aria-expanded', String(open));
  menu.classList.toggle('open', open);
}
menuButton.addEventListener('click', () => setMenu(!menu.classList.contains('open')));
document.addEventListener('click', event => {
  if (!menuButton.contains(event.target)) setMenu(false);
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && menu.classList.contains('open')) {
    setMenu(false);
    menuButton.focus();
  }
});

const shots = Array.from(document.querySelectorAll('[data-shot]'));
const preview = document.querySelector('#preview');
const screenLink = document.querySelector('.screen');
const viewer = document.querySelector('#viewer');
const large = document.querySelector('#large');
function selectShot(item) {
  for (const shot of shots) shot.removeAttribute('aria-current');
  item.setAttribute('aria-current', 'true');
  screenLink.href = preview.src = item.href;
  preview.alt = item.dataset.alt;
  document.querySelector('#view-title').textContent = item.textContent;
}
function showLarge() {
  if (!viewer.showModal) {
    window.location.href = screenLink.href;
    return;
  }
  document.querySelector('#full').href = large.src = preview.src;
  large.alt = preview.alt;
  viewer.showModal();
}
for (const item of shots) {
  item.addEventListener('click', event => {
    event.preventDefault();
    selectShot(item);
  });
}
for (const link of document.querySelectorAll('[data-view]')) {
  link.addEventListener('click', event => {
    event.preventDefault();
    selectShot(shots.find(item => item.dataset.shot === link.dataset.view));
    showLarge();
  });
}
screenLink.addEventListener('click', event => {
  event.preventDefault();
  showLarge();
});
document.querySelector('#enlarge').addEventListener('click', showLarge);
viewer.querySelector('button').addEventListener('click', () => viewer.close());
viewer.addEventListener('click', event => {
  if (event.target === viewer) viewer.close();
});

const repair = document.querySelector('#repair');
const dollars = cents => '$' + (cents / 100).toLocaleString('en-NZ', {
  minimumFractionDigits: 2, maximumFractionDigits: 2
});
function forecast() {
  // The desktop sample has the same opening balance, bills and buffer.
  const low = 288448 - 18700 - (repair.checked ? 48000 : 0);
  const gap = low - 230000;
  document.querySelector('.forecast').classList.toggle('below', gap < 0);
  document.querySelector('#balance').textContent = dollars(low);
  document.querySelector('.fill').style.width = (100 * low / 288448) + '%';
  document.querySelector('#status').textContent =
    dollars(Math.abs(gap)) + (gap < 0 ? ' below' : ' above') + ' the buffer';
}
repair.addEventListener('change', forecast);
forecast();

// Values from the desktop calculator's worked example.
const extras = document.querySelector('#extras');
extras.hidden = false;
for (const choice of extras.querySelectorAll('button')) {
  choice.addEventListener('click', () => {
    extras.querySelector('[aria-pressed="true"]').setAttribute('aria-pressed', 'false');
    choice.setAttribute('aria-pressed', 'true');
    document.querySelector('#saved').textContent = dollars(Number(choice.dataset.saved));
    document.querySelector('#end').textContent = choice.dataset.end;
  });
}
