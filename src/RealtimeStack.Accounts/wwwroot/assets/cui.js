// Plain-JS port of the Common.UI 0.5.0 React layer (AppShell, groupNavigation,
// DataGrid, LogViewer, ConnectionSettings). It renders the same .cui-* markup so
// the published @cormier-solutions-llc/ui-css stylesheet styles it unchanged.

export const GRID_PAGE_SIZE = 25;
export const GRID_SEARCH_DELAY_MS = 300;
export const CONFIG_SECTION = 'Config';
export const ADMIN_SECTION = 'Administration';
export const PLATFORM_SECTION = 'Platform';
const AUDIENCE_RANK = { member: 0, admin: 1, superadmin: 2 };
const NAV_COLLAPSED_KEY = 'cui-nav-collapsed';
const LOCKS_KEY = 'cui-grid-locks:';
const RAIL_QUERY = '(min-width: 861px) and (max-width: 1199px)';

/* ── DOM helpers ─────────────────────────────────────────── */

/** h('div', { className, onClick, 'aria-label': … }, children…) */
export function h(tag, attrs, ...children) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(attrs ?? {})) {
    if (value === undefined || value === null || value === false) continue;
    if (key === 'className') node.className = value;
    else if (key === 'style' && typeof value === 'object') for (const [p, v] of Object.entries(value)) node.style.setProperty(p, v);
    else if (key.startsWith('on') && typeof value === 'function') node.addEventListener(key.slice(2).toLowerCase(), value);
    else if (key === 'checked' || key === 'value' || key === 'disabled' || key === 'hidden' || key === 'indeterminate' || key === 'readOnly') node[key] = value;
    else node.setAttribute(key, value === true ? '' : String(value));
  }
  append(node, children);
  return node;
}
function append(node, children) {
  for (const child of children.flat(Infinity)) {
    if (child === undefined || child === null || child === false || child === '') continue;
    node.append(child instanceof Node ? child : document.createTextNode(String(child)));
  }
}
export const cx = (...parts) => parts.filter(Boolean).join(' ');
let idCounter = 0;
export const uid = prefix => `${prefix}-${++idCounter}`;

const SVG_NS = 'http://www.w3.org/2000/svg';
const ICON_PATHS = {
  user: ['M20 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2', 'M12 3a4 4 0 1 0 0 8a4 4 0 1 0 0-8'],
  activity: ['M22 12h-4l-3 9L9 3l-3 9H2'],
  plug: ['M12 22v-5', 'M9 8V2', 'M15 8V2', 'M18 8v5a4 4 0 0 1-4 4h-4a4 4 0 0 1-4-4V8z'],
  link: ['M10 13a5 5 0 0 0 7.5.5l3-3a5 5 0 0 0-7-7l-1.7 1.7', 'M14 11a5 5 0 0 0-7.5-.5l-3 3a5 5 0 0 0 7 7l1.7-1.7'],
  server: ['M4 3h16v7H4z', 'M4 14h16v7H4z', 'M8 6.5h.01', 'M8 17.5h.01'],
  scroll: ['M8 21h12a2 2 0 0 0 2-2v-2H10v2a2 2 0 1 1-4 0V5a2 2 0 1 0-4 0v3h4', 'M19 17V5a2 2 0 0 0-2-2H4', 'M15 8h-5', 'M15 12h-5'],
  more: ['M5 12h.01', 'M12 12h.01', 'M19 12h.01'],
  download: ['M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4', 'M7 10l5 5 5-5', 'M12 15V3'],
  copy: ['M9 9h11v11H9z', 'M5 15H4V4h11v1'],
  refresh: ['M21 12a9 9 0 1 1-3-6.7L21 8', 'M21 3v5h-5'],
};
/** Decorative stroke icon; the control that holds it carries the label. */
export function icon(name) {
  const svg = document.createElementNS(SVG_NS, 'svg');
  for (const [k, v] of Object.entries({ viewBox: '0 0 24 24', width: '16', height: '16', fill: 'none', stroke: 'currentColor', 'stroke-width': '2', 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true', focusable: 'false' })) svg.setAttribute(k, v);
  for (const d of ICON_PATHS[name] ?? []) {
    const path = document.createElementNS(SVG_NS, 'path');
    path.setAttribute('d', d);
    svg.append(path);
  }
  return svg;
}

export function button(label, { variant, size, iconName, busy, disabled, type = 'button', onClick, title, ariaLabel } = {}) {
  return h('button', {
    type,
    className: cx('cui-btn', variant && `cui-btn--${variant}`, size && `cui-btn--${size}`, iconName && !label && 'cui-btn--icon'),
    'aria-busy': busy ? 'true' : undefined,
    disabled: disabled || busy,
    title,
    'aria-label': ariaLabel,
    onClick,
  }, iconName && icon(iconName), label);
}
export const badge = (text, tone, dot) => h('span', { className: cx('cui-badge', tone && `cui-badge--${tone}`, dot && 'cui-badge--dot') }, text);
export const alert = (text, tone) => h('div', { role: tone === 'danger' || tone === 'warning' ? 'alert' : 'status', className: cx('cui-alert', tone && `cui-alert--${tone}`) }, h('div', null, text));

export function avatar(name = '') {
  const initials = name.split(/\s+/).filter(Boolean).slice(0, 2).map(part => part[0].toUpperCase()).join('');
  return h('span', { className: 'cui-avatar cui-avatar--sm', role: 'img', 'aria-label': name }, initials);
}

export function pageHeader(title, description, actions) {
  return h('div', { className: 'cui-page-header' },
    h('div', null, h('h1', { className: 'cui-page-header__title' }, title), description && h('p', { className: 'cui-page-header__desc' }, description)),
    actions && h('div', { className: 'cui-row' }, actions));
}

/* ── Navigation grouping (same rules as groupNavigation in ui-react) ── */

export function groupNavigation(items, { role = 'member', current, sectionOrder = [] } = {}) {
  const rank = AUDIENCE_RANK[role] ?? 0;
  const visible = items.filter(item => (AUDIENCE_RANK[item.audience ?? 'member'] ?? 0) <= rank);
  const sectionOf = item => item.section || (item.audience === 'superadmin' ? PLATFORM_SECTION : item.audience === 'admin' ? ADMIN_SECTION : '');
  const buckets = new Map();
  for (const item of visible) {
    const key = sectionOf(item);
    if (!buckets.has(key)) buckets.set(key, []);
    buckets.get(key).push(item);
  }
  const reservedOrder = [CONFIG_SECTION, ADMIN_SECTION, PLATFORM_SECTION];
  const reserved = new Set(['', ...reservedOrder]);
  const rankOf = key => (sectionOrder.indexOf(key) === -1 ? sectionOrder.length : sectionOrder.indexOf(key));
  const appSections = [...buckets.keys()].filter(key => !reserved.has(key)).sort((a, b) => rankOf(a) - rankOf(b));
  const primary = [...(buckets.get('') ?? [])];
  const sections = [];
  const slug = label => label.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
  const make = (label, sectionItems) => ({ id: slug(label), label, items: sectionItems, collapsible: true, open: sectionItems.some(item => item.id === current) });
  for (const key of appSections) {
    const sectionItems = buckets.get(key);
    if (sectionItems.length === 1) primary.push(...sectionItems);
    else sections.push(make(key, sectionItems));
  }
  for (const key of reservedOrder) if (buckets.get(key)?.length) sections.push(make(key, buckets.get(key)));
  return primary.length ? [{ id: 'primary', label: '', items: primary, collapsible: false, open: true }, ...sections] : sections;
}

/* ── Release label ───────────────────────────────────────── */

const PRIVATE_HOST = /^(localhost|127(?:\.\d{1,3}){3}|\[?::1\]?|0\.0\.0\.0|10(?:\.\d{1,3}){3}|192\.168(?:\.\d{1,3}){2}|172\.(?:1[6-9]|2\d|3[01])(?:\.\d{1,3}){2}|169\.254(?:\.\d{1,3}){2}|\[?f[cd][0-9a-f]{2}:[^\]]*\]?)$/i;
const PRIVATE_SUFFIX = /\.(localhost|local|lan|home\.arpa|internal|intranet|corp|test)$/i;
export function serverInfrastructure(hostname) {
  const host = hostname.trim().toLowerCase();
  return !host || PRIVATE_HOST.test(host) || PRIVATE_SUFFIX.test(host) || !host.includes('.') ? 'local' : 'public';
}
export const serverLabel = server => server?.label ?? (server?.infrastructure === 'local' ? 'Internal' : 'Public');
export const releaseLabel = (server, version) => `${serverLabel(server)} / v${String(version).replace(/^v/, '')}`;

function sidebarMeta(server, version, railButton) {
  const status = server?.status ?? 'online';
  const statusText = status === 'online' ? 'All connections good' : status === 'degraded' ? 'Connection issue' : 'Offline';
  const tooltip = [version && `${version.name} v${String(version.version).replace(/^v/, '')}`, server && `${serverLabel(server)} server${server.host ? ` · ${server.host}` : ''} · ${statusText}`].filter(Boolean).join('\n');
  return h('div', { className: 'cui-sidebar__meta', 'data-infrastructure': server?.infrastructure, 'data-status': server ? status : undefined, title: tooltip },
    server && h('span', { className: 'cui-server-status__dot', title: statusText, 'aria-hidden': 'true' }),
    h('span', { className: 'cui-sidebar__meta-text', role: 'status' }, version ? releaseLabel(server, version.version) : serverLabel(server), server && h('span', { className: 'cui-sr-only' }, `, ${statusText}`)),
    railButton);
}

/* ── Account menu ────────────────────────────────────────── */

function accountMenu({ name, detail, editHref, source, onSignOut, menu = [] }) {
  const external = source === 'access';
  const menuId = uid('cui-account-menu');
  const root = h('div', { className: 'cui-account-menu', 'data-open': 'false' });
  const trigger = h('button', { type: 'button', className: 'cui-account-menu__trigger', 'aria-haspopup': 'menu', 'aria-expanded': 'false', title: detail ? `${name} · ${detail}` : name },
    avatar(name),
    h('span', { className: 'cui-account__text' }, h('span', { className: 'cui-account__name' }, name), detail && h('span', { className: 'cui-account__detail' }, detail)),
    h('span', { className: 'cui-account-menu__chevron', 'aria-hidden': 'true' }));
  let list = null;
  const onPointer = event => { if (!root.contains(event.target)) close(); };
  const onKey = event => { if (event.key === 'Escape') { close(); trigger.focus(); } };
  const item = (label, attrs, extra) => h(attrs.href ? 'a' : 'button', { role: 'menuitem', className: 'cui-account-menu__item', type: attrs.href ? undefined : 'button', ...attrs }, h('span', null, label, extra));
  function close() {
    if (!list) return;
    list.remove(); list = null;
    root.dataset.open = 'false'; trigger.setAttribute('aria-expanded', 'false'); trigger.removeAttribute('aria-controls');
    document.removeEventListener('pointerdown', onPointer); document.removeEventListener('keydown', onKey);
  }
  function open() {
    const entries = menu.map(entry => item(entry.label, { href: entry.href, target: entry.external ? '_blank' : undefined, rel: entry.external ? 'noopener' : undefined, onClick: () => { close(); entry.onSelect?.(); } },
      entry.external && [h('span', { 'aria-hidden': 'true' }, ' ↗'), h('span', { className: 'cui-sr-only' }, ' (opens in a new tab)')]));
    list = h('div', { className: 'cui-account-menu__list', id: menuId, role: 'menu', 'aria-label': `${name} account` },
      entries,
      entries.length > 0 && (editHref || onSignOut) && h('hr', { className: 'cui-account-menu__divider' }),
      editHref && item('Edit account', { href: editHref, title: external ? 'Opens your Universal Access Management account' : undefined, onClick: close },
        external && [h('span', { 'aria-hidden': 'true' }, ' ↗'), h('span', { className: 'cui-sr-only' }, ' (Universal Access Management)')]),
      onSignOut && item('Sign out', { onClick: () => { close(); onSignOut(); } }));
    root.prepend(list);
    root.dataset.open = 'true'; trigger.setAttribute('aria-expanded', 'true'); trigger.setAttribute('aria-controls', menuId);
    document.addEventListener('pointerdown', onPointer); document.addEventListener('keydown', onKey);
    list.querySelector('[role="menuitem"]')?.focus();
  }
  trigger.addEventListener('click', () => (list ? close() : open()));
  root.append(trigger);
  return root;
}

/* ── Application shell ───────────────────────────────────── */

/**
 * Sidebar shell that owns the viewport: navigation scrolls on its own above the
 * locked dock (account menu, release panel with the collapse arrow); content scrolls in its pane.
 */
export function createAppShell({ brand, mark, homeHref = '/', onNavigate }) {
  document.documentElement.classList.add('cui-viewport');
  const sidebarId = uid('cui-sidebar');
  let choice = null;
  try { const saved = localStorage.getItem(NAV_COLLAPSED_KEY); choice = saved === 'true' || saved === 'false' ? saved === 'true' : null; } catch { /* storage unavailable */ }
  const railQuery = matchMedia(RAIL_QUERY);
  let openGroup = null;
  let lastCurrentGroup = null;
  let state = { sections: [], current: '' };

  const navHost = h('div', { className: 'cui-sidebar__nav' });
  const railButton = h('button', { type: 'button', className: 'cui-btn cui-btn--ghost cui-btn--sm cui-btn--icon cui-rail-toggle' });
  const accountHost = h('div', { style: { display: 'contents' } });
  const metaHost = h('div', { style: { display: 'contents' } }, h('div', { className: 'cui-sidebar__meta' }, railButton));
  const sidebar = h('aside', { className: 'cui-sidebar', id: sidebarId, 'aria-label': 'Application' },
    h('a', { className: 'cui-sidebar__brand', href: homeHref, title: brand, onClick: event => navigate(event, homeHref) },
      h('span', { className: 'cui-sidebar__mark', 'aria-hidden': 'true' }, mark), h('span', { className: 'cui-sidebar__brand-text' }, brand)),
    navHost,
    h('div', { className: 'cui-sidebar__dock' }, accountHost, metaHost));
  const menuButton = h('button', { type: 'button', className: 'cui-btn cui-btn--ghost cui-btn--icon cui-menu-toggle', 'aria-controls': sidebarId, 'aria-expanded': 'false', 'aria-label': 'Open navigation' },
    h('span', { className: 'cui-menu-toggle__bars', 'aria-hidden': 'true' }));
  const titleNode = h('span', { className: 'cui-topbar__title' });
  const actionsNode = h('div', { className: 'cui-topbar__actions' });
  const content = h('div', { className: 'cui-content' });
  const root = h('div', { className: 'cui-app', 'data-nav-open': 'false', 'data-nav-collapsed': 'false' },
    sidebar,
    h('button', { type: 'button', className: 'cui-scrim', tabindex: '-1', 'aria-label': 'Close navigation', onClick: () => setOpen(false) }),
    h('header', { className: 'cui-topbar' }, menuButton, titleNode, actionsNode),
    h('main', { className: 'cui-main', id: 'main' }, content));

  function setOpen(open) {
    root.dataset.navOpen = String(open);
    menuButton.setAttribute('aria-expanded', String(open));
    menuButton.setAttribute('aria-label', open ? 'Close navigation' : 'Open navigation');
  }
  function syncRail() {
    const collapsed = choice ?? railQuery.matches;
    root.dataset.navCollapsed = String(collapsed);
    const label = collapsed ? 'Keep sidebar expanded' : 'Collapse sidebar';
    railButton.setAttribute('aria-pressed', String(collapsed));
    railButton.setAttribute('aria-label', label);
    railButton.title = label;
    railButton.replaceChildren(h('span', { 'aria-hidden': 'true' }, collapsed ? '»' : '«'));
  }
  function navigate(event, href) {
    setOpen(false);
    if (!onNavigate || event.defaultPrevented || event.button > 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    onNavigate(href);
  }
  function renderNav() {
    const { sections, current } = state;
    const currentGroup = sections.find(section => section.collapsible && section.items.some(item => item.id === current))?.id;
    // Navigating into another group opens it; otherwise the user's choice stands.
    if (currentGroup && currentGroup !== lastCurrentGroup) openGroup = currentGroup;
    lastCurrentGroup = currentGroup;
    const renderItem = item => h('a', { className: 'cui-nav__item', href: item.href, title: item.label, 'aria-current': item.id === current ? 'page' : undefined, onClick: event => navigate(event, item.href) },
      item.icon && icon(item.icon), h('span', { className: 'cui-nav__text' }, item.label), item.count !== undefined && h('span', { className: 'cui-nav__count' }, item.count));
    navHost.replaceChildren(h('div', { className: 'cui-nav-sections' }, sections.map(section => {
      if (!section.label) return h('nav', { className: 'cui-nav', 'aria-label': 'Main' }, section.items.map(renderItem));
      const open = openGroup === section.id;
      const groupId = `cui-nav-${section.id}`;
      return h('nav', { className: 'cui-nav', 'aria-label': section.label },
        h('button', { type: 'button', className: 'cui-nav__label cui-nav__toggle', 'aria-expanded': String(open), 'aria-controls': groupId, 'data-current': section.items.some(item => item.id === current) ? 'true' : undefined,
          onClick: () => {
            openGroup = open ? null : section.id;
            renderNav();
            if (!open) navHost.querySelector('.cui-nav__group:not([hidden]) .cui-nav__item')?.click();
          } }, h('span', { className: 'cui-nav__text' }, section.label)),
        h('div', { className: 'cui-nav__group', id: groupId, hidden: !open }, section.items.map(renderItem)));
    })));
  }

  railButton.addEventListener('click', () => {
    choice = !(choice ?? railQuery.matches);
    try { localStorage.setItem(NAV_COLLAPSED_KEY, String(choice)); } catch { /* storage unavailable */ }
    syncRail();
  });
  menuButton.addEventListener('click', () => setOpen(root.dataset.navOpen !== 'true'));
  document.addEventListener('keydown', event => { if (event.key === 'Escape' && root.dataset.navOpen === 'true') setOpen(false); });
  railQuery.addEventListener('change', syncRail);
  syncRail();

  return {
    root,
    /** width: 'default' | 'wide' | 'fill' */
    render({ sections, current, title, actions, width = 'default', body }) {
      state = { sections, current };
      renderNav();
      titleNode.textContent = title;
      actionsNode.replaceChildren(...(actions ?? []));
      actionsNode.hidden = !actions?.length;
      content.className = cx('cui-content', (width === 'wide' || width === 'fill') && 'cui-content--wide', width === 'fill' && 'cui-content--fill');
      content.replaceChildren(body);
      content.parentElement.scrollTop = 0;
    },
    setAccount(account) { accountHost.replaceChildren(account ? accountMenu(account) : ''); },
    setRelease(server, version) { metaHost.replaceChildren(sidebarMeta(server, version, railButton)); },
  };
}

/* ── Dialog ──────────────────────────────────────────────── */

export function openDialog(title, body, footerLabel = 'Close') {
  const titleId = uid('cui-dialog-title');
  const dialog = h('dialog', { className: 'cui-dialog', 'aria-labelledby': titleId },
    h('header', { className: 'cui-dialog__header' }, h('h2', { className: 'cui-dialog__title', id: titleId }, title)),
    h('div', { className: 'cui-dialog__body' }, body),
    h('footer', { className: 'cui-dialog__footer' }, button(footerLabel, { onClick: () => dialog.close() })));
  dialog.addEventListener('close', () => dialog.remove());
  document.body.append(dialog);
  dialog.showModal();
  return dialog;
}

/* ── Settings ────────────────────────────────────────────── */

export function settingsSection({ title, description, scope, footer, children }) {
  const titleId = uid('cui-settings-title');
  return h('section', { className: 'cui-settings-section', 'aria-labelledby': titleId },
    h('header', { className: 'cui-settings-section__header' },
      h('div', { className: 'cui-row' }, h('h2', { className: 'cui-settings-section__title', id: titleId }, title),
        scope === 'site' && badge('This site', 'info'), scope === 'global' && badge('All sites', 'violet')),
      description && h('p', { className: 'cui-settings-section__desc' }, description)),
    h('div', { className: 'cui-settings-section__body' }, children),
    footer && h('footer', { className: 'cui-settings-section__footer' }, footer));
}

/** control: (props: { id, 'aria-describedby' }) => Node */
export function settingRow(label, description, control) {
  const id = uid('cui-setting');
  const descId = description ? `${id}-desc` : undefined;
  return h('div', { className: 'cui-setting' },
    h('div', { className: 'cui-setting__text' }, h('label', { className: 'cui-setting__label', for: id }, label), description && h('span', { className: 'cui-setting__desc', id: descId }, description)),
    h('div', { className: 'cui-setting__control' }, control({ id, 'aria-describedby': descId })));
}

/**
 * One remote connection on the Config page: its settings, Save, and Test
 * connection with the result beside it. onTest checks the saved values.
 */
export function connectionSettings({ title, description, scope, rows, onSave, onTest, dirty = () => true, lastResult }) {
  const status = h('div', { style: { display: 'contents' } });
  const errorHost = h('div');
  const showResult = result => status.replaceChildren(...(result ? [badge(result.ok ? 'Connected' : 'Failed', result.ok ? 'success' : 'danger'), h('span', { className: 'cui-connection__message', role: 'status' }, result.message)] : []));
  const testButton = button('Test connection');
  const saveButton = onSave ? button('Save', { variant: 'primary', type: 'submit' }) : null;
  const sync = (busy = null) => {
    testButton.disabled = Boolean(busy); testButton.setAttribute('aria-busy', String(busy === 'test'));
    if (saveButton) { saveButton.disabled = Boolean(busy) || !dirty(); saveButton.setAttribute('aria-busy', String(busy === 'save')); }
  };
  testButton.addEventListener('click', async () => {
    sync('test');
    try { showResult(await onTest()); } catch (error) { showResult({ ok: false, message: error?.message || 'The test could not run.' }); } finally { sync(); }
  });
  const form = h('form', { className: 'cui-connection', onSubmit: async event => {
    event.preventDefault();
    if (!onSave) return;
    sync('save'); errorHost.replaceChildren();
    try { await onSave(); showResult(null); } catch (error) { errorHost.replaceChildren(alert(error?.message || 'Could not save.', 'danger')); } finally { sync(); }
  } }, settingsSection({ title, description, scope, children: [errorHost, ...rows],
    footer: h('div', { className: 'cui-connection__footer' }, status, h('div', { className: 'cui-connection__buttons' }, testButton, saveButton)) }));
  form.addEventListener('input', () => sync());
  showResult(lastResult);
  sync();
  return form;
}

/* ── DataGrid ────────────────────────────────────────────── */

export function pageWindow(page, pages, radius = 1) {
  const out = [];
  for (let n = 1; n <= pages; n++) {
    if (n === 1 || n === pages || Math.abs(n - page) <= radius) out.push(n);
    else if (out[out.length - 1] !== null) out.push(null);
  }
  return out;
}
const nextSort = (sort, key) => (sort === key ? `-${key}` : sort === `-${key}` ? '' : key);
function savedLocks(caption) {
  try { const value = JSON.parse(localStorage.getItem(LOCKS_KEY + caption) ?? '[]'); return Array.isArray(value) ? value.filter(key => typeof key === 'string') : []; } catch { return []; }
}

/**
 * Server-paged record list: 25 rows at most, searches the whole result set,
 * lockable columns, row actions locked at the right, bulk actions in the header.
 * The checkbox and first column stay fixed at the left (pinFirst, default true;
 * `pin: 'start'` picks a different column), the actions at the right.
 * loadPage({ page, pageSize, filter, groupBy, sort }, signal) → { rows, hasNext, total? }
 */
export function dataGrid({ caption, columns, loadPage, groups = [], bulkActions = [], toolbar, searchLabel = 'Search', rowKey = row => row.id, rowActions, empty = 'Nothing here yet.', lockableColumns = true, pinFirst = true }) {
  const first = pinFirst && !columns.some(c => c.pin === 'start') ? columns[0] : undefined;
  const isStart = column => column.pin === 'start' || column === first;
  const query = { page: 1, pageSize: GRID_PAGE_SIZE, filter: '', groupBy: '', sort: '' };
  let result = null; // { query, data } or { query, failed: true }
  let loading = false;
  let controller = null;
  let knownTotal;
  let busyAction = null;
  const selected = new Map();
  let locked = lockableColumns ? savedLocks(caption) : [];
  let searchTimer;

  const search = h('input', { className: 'cui-input', type: 'search', maxlength: '200', placeholder: searchLabel, 'aria-label': `${searchLabel} ${caption}` });
  const groupSelect = groups.length ? h('select', { className: 'cui-select cui-data-grid__group', 'aria-label': 'Group by' },
    h('option', { value: '' }, 'No grouping'), groups.map(group => h('option', { value: group.key }, `Group: ${group.label}`))) : null;
  const actionsHost = h('div', { style: { display: 'contents' } });
  const body = h('div', { className: 'cui-data-grid__body' });
  const footer = h('div', { className: 'cui-data-grid__footer' });
  const root = h('section', { className: 'cui-data-grid', 'aria-label': caption },
    h('div', { className: 'cui-data-grid__header' }, h('div', { className: 'cui-data-grid__search', role: 'search' }, search), groupSelect, actionsHost),
    body, footer);
  let observer;

  function update(changes) {
    const next = { ...query, page: 1, ...changes };
    if (next.page === query.page && next.filter === query.filter && next.groupBy === query.groupBy && next.sort === query.sort) return;
    if (next.filter !== query.filter || next.groupBy !== query.groupBy || next.sort !== query.sort) selected.clear();
    if (next.filter !== query.filter) knownTotal = undefined;
    Object.assign(query, next);
    load();
  }
  async function load() {
    controller?.abort();
    controller = new AbortController();
    const signal = controller.signal;
    const requested = { ...query };
    loading = true;
    render();
    try {
      const data = await loadPage(requested, signal);
      if (signal.aborted) return;
      if (requested.page > 1 && !data.rows.length) { query.page = 1; load(); return; }
      result = { query: requested, data: { ...data, rows: data.rows.slice(0, GRID_PAGE_SIZE) } };
      if (data.total !== undefined) knownTotal = data.total;
    } catch {
      if (signal.aborted) return;
      result = { query: requested, failed: true };
    }
    loading = false;
    render();
  }

  function renderActions(rows) {
    if (selected.size > 0) {
      actionsHost.replaceChildren(h('div', { className: 'cui-data-grid__bulk', role: 'toolbar', 'aria-label': 'Selected rows' },
        h('span', { className: 'cui-data-grid__count', role: 'status' }, `${selected.size} selected`),
        bulkActions.map(action => button(action.label, { size: 'sm', variant: action.tone === 'danger' ? 'danger' : undefined, iconName: action.icon, busy: busyAction === action.id, disabled: Boolean(busyAction),
          onClick: async () => {
            busyAction = action.id; render();
            try { await action.onRun([...selected.values()]); selected.clear(); } finally { busyAction = null; render(); }
          } })),
        button('Clear', { size: 'sm', variant: 'ghost', onClick: () => { selected.clear(); render(); } })));
    } else {
      actionsHost.replaceChildren(toolbar ? h('div', { className: 'cui-data-grid__toolbar' }, toolbar) : '');
    }
    void rows;
  }

  function renderTable(rows) {
    const selection = bulkActions.length > 0;
    const pinnedKeys = [...columns.filter(isStart).map(c => c.key), ...locked.filter(key => columns.some(c => c.key === key && !isStart(c)))];
    const ordered = [...pinnedKeys.map(key => columns.find(c => c.key === key)), ...columns.filter(c => !pinnedKeys.includes(c.key))];
    const offset = selection ? 1 : 0;
    const pinIndex = key => (pinnedKeys.indexOf(key) === -1 ? undefined : pinnedKeys.indexOf(key) + offset);
    const lastPin = pinnedKeys.length + offset - 1;
    const span = ordered.length + offset + (rowActions ? 1 : 0);
    const pinAttrs = (index, width) => ({
      'data-pin': index === undefined ? undefined : String(index),
      'data-pin-last': index !== undefined && index === lastPin ? '' : undefined,
      style: index === undefined ? (width ? { width } : undefined) : { left: `var(--cui-pin-${index}, 0px)`, ...(width ? { width } : {}) },
    });
    const keyOf = row => String(rowKey(row));
    const onPage = rows.filter(row => selected.has(keyOf(row))).length;
    const header = column => {
      const direction = query.sort === column.key ? 'ascending' : query.sort === `-${column.key}` ? 'descending' : undefined;
      const lockable = lockableColumns && !isStart(column) && column.lockable !== false;
      const isLocked = locked.includes(column.key);
      return h('th', { scope: 'col', className: column.numeric ? 'num' : undefined, 'aria-sort': column.sortable ? (direction ?? 'none') : undefined, ...pinAttrs(pinIndex(column.key), column.width) },
        h('div', { className: 'cui-table__head' },
          column.sortable
            ? h('button', { type: 'button', className: 'cui-table__sort', 'data-direction': direction, onClick: () => update({ sort: nextSort(query.sort, column.key) }) }, column.label, h('span', { className: 'cui-table__sort-icon', 'aria-hidden': 'true' }))
            : h('span', { className: 'cui-table__label' }, column.label),
          lockable && h('button', { type: 'button', className: 'cui-table__lock', 'data-locked': String(isLocked), 'aria-pressed': String(isLocked), 'aria-label': `${isLocked ? 'Unlock' : 'Lock'} ${column.label} column`, title: isLocked ? 'Unlock column' : 'Lock column so it stays visible',
            onClick: () => {
              locked = isLocked ? locked.filter(key => key !== column.key) : [...locked, column.key];
              try { localStorage.setItem(LOCKS_KEY + caption, JSON.stringify(locked)); } catch { /* storage unavailable */ }
              render();
            } })));
    };
    const renderRow = row => {
      const isSelected = selected.has(keyOf(row));
      return h('tr', { 'aria-selected': selection ? String(isSelected) : undefined },
        selection && h('td', { className: 'cui-table__select', ...pinAttrs(0) }, h('input', { type: 'checkbox', checked: isSelected, 'aria-label': 'Select row',
          onChange: event => { if (event.target.checked) selected.set(keyOf(row), row); else selected.delete(keyOf(row)); render(); } })),
        ordered.map(column => {
          const value = column.render ? column.render(row) : row[column.key];
          return h('td', { className: column.numeric ? 'num' : undefined, 'data-label': column.label, ...pinAttrs(pinIndex(column.key)) }, value);
        }),
        rowActions && h('td', { className: 'cui-table__actions', 'data-label': 'Actions' }, h('div', { className: 'cui-table__action-list' },
          rowActions(row).map(action => h('button', { type: 'button', className: cx('cui-btn cui-btn--ghost cui-btn--sm cui-btn--icon', action.tone === 'danger' && 'cui-table__action--danger'), 'aria-label': action.label, title: action.label, disabled: action.disabled,
            onClick: () => action.onSelect?.(row) }, icon(action.icon))))));
    };
    const headerCheckbox = selection && h('input', { type: 'checkbox', checked: rows.length > 0 && onPage === rows.length, indeterminate: onPage > 0 && onPage < rows.length, disabled: !rows.length, 'aria-label': 'Select all rows on this page',
      onChange: event => { for (const row of rows) { if (event.target.checked) selected.set(keyOf(row), row); else selected.delete(keyOf(row)); } render(); } });
    const groupValue = groups.find(group => group.key === query.groupBy)?.value;
    let bodies;
    if (rows.length && groupValue) {
      const byGroup = new Map();
      for (const row of rows) { const name = groupValue(row); if (!byGroup.has(name)) byGroup.set(name, []); byGroup.get(name).push(row); }
      bodies = [...byGroup].map(([name, groupRows]) => h('tbody', null, h('tr', { className: 'cui-table__group-row' }, h('th', { className: 'cui-table__group', scope: 'rowgroup', colspan: String(span) }, name)), groupRows.map(renderRow)));
    } else {
      const failed = result?.failed && !loading;
      const message = loading ? 'Loading rows…' : failed ? h('span', { role: 'alert' }, 'Could not load rows.') : query.filter ? 'No rows match this search.' : empty;
      bodies = [h('tbody', null, rows.length ? rows.map(renderRow) : h('tr', { className: 'cui-table__empty-row' }, h('td', { colspan: String(span) }, h('div', { className: 'cui-empty' }, message))))];
    }
    const table = h('table', { className: cx('cui-table', 'cui-table--stack', (pinnedKeys.length || selection) && 'cui-table--pinned') },
      h('caption', { className: 'cui-sr-only' }, caption),
      h('thead', null, h('tr', null,
        selection && h('th', { scope: 'col', className: 'cui-table__select', ...pinAttrs(0) }, headerCheckbox),
        ordered.map(header),
        rowActions && h('th', { scope: 'col', className: 'cui-table__actions' }, h('span', { className: 'cui-sr-only' }, 'Actions')))),
      bodies);
    body.replaceChildren(h('div', { className: 'cui-table-wrap' }, table));
    observer?.disconnect();
    const measure = () => {
      let left = 0;
      table.querySelectorAll('thead th[data-pin]').forEach((cell, index) => { table.style.setProperty(`--cui-pin-${index}`, `${left}px`); left += cell.getBoundingClientRect().width; });
    };
    measure();
    observer = new ResizeObserver(measure);
    observer.observe(table);
  }

  function renderFooter(rows) {
    const failed = result?.failed && !loading;
    const offset = (query.page - 1) * GRID_PAGE_SIZE;
    const data = !loading && result?.data;
    const pages = knownTotal === undefined ? undefined : Math.max(1, Math.ceil(knownTotal / GRID_PAGE_SIZE));
    const statusNode = failed
      ? button('Retry', { size: 'sm', onClick: load })
      : h('span', { className: 'cui-muted', role: 'status' }, loading ? `Loading page ${query.page}…` : rows.length ? `Rows ${offset + 1}–${offset + rows.length}${data?.total === undefined ? '' : ` of ${data.total.toLocaleString()}`}` : '0 rows');
    const label = `${caption} pagination`;
    const arrow = (text, aria, page, disabled) => h('button', { type: 'button', 'aria-label': aria, disabled, onClick: () => update({ page }) }, text);
    const pager = pages !== undefined
      ? h('nav', { className: 'cui-pagination', 'aria-label': label },
        arrow('‹', 'Previous page', query.page - 1, query.page <= 1),
        pageWindow(query.page, pages).map(n => (n === null ? h('span', { className: 'cui-pagination__gap', 'aria-hidden': 'true' }, '…')
          : h('button', { type: 'button', className: 'cui-pagination__num', 'aria-current': n === query.page ? 'page' : undefined, 'aria-label': `Page ${n} of ${pages}`, onClick: () => update({ page: n }) }, String(n)))),
        h('span', { className: 'cui-pagination__compact', 'aria-hidden': 'true' }, `${query.page} / ${pages}`),
        arrow('›', 'Next page', query.page + 1, query.page >= pages))
      : h('nav', { className: 'cui-pagination', 'aria-label': label },
        arrow('‹', 'Previous page', query.page - 1, query.page === 1),
        h('span', { className: 'cui-data-grid__page', 'aria-current': 'page' }, `Page ${query.page}`),
        arrow('›', 'Next page', query.page + 1, !data?.hasNext));
    footer.replaceChildren(statusNode, pager);
  }

  function render() {
    const rows = !loading && result?.data ? result.data.rows : [];
    body.setAttribute('aria-busy', String(loading));
    renderActions(rows);
    renderTable(rows);
    renderFooter(rows);
  }

  search.addEventListener('input', () => {
    clearTimeout(searchTimer);
    searchTimer = setTimeout(() => update({ filter: search.value.trim() }), GRID_SEARCH_DELAY_MS);
  });
  search.addEventListener('keydown', event => { if (event.key === 'Enter') { clearTimeout(searchTimer); update({ filter: search.value.trim() }); } });
  groupSelect?.addEventListener('change', () => update({ groupBy: groupSelect.value }));
  load();
  return Object.assign(root, { reload: load });
}

/* ── LogViewer ───────────────────────────────────────────── */

const LEVEL_TONE = { debug: undefined, info: 'info', warn: 'warning', error: 'danger', audit: 'violet' };
const LEVEL_LABEL = { debug: 'Debug', info: 'Info', warn: 'Warning', error: 'Error', audit: 'Audit' };
export const LOG_GROUPS = [
  { key: 'level', label: 'Level', value: entry => LEVEL_LABEL[entry.level] ?? entry.level },
  { key: 'source', label: 'Source', value: entry => entry.source },
  { key: 'actor', label: 'Actor', value: entry => entry.actor ?? 'System' },
];
export const formatTime = at => {
  const date = new Date(at);
  return Number.isNaN(date.getTime()) ? at : date.toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'medium' });
};

/** Searchable, server-paged admin Logs page with a details view. */
export function logViewer({ loadPage, caption = 'Logs', toolbar }) {
  const details = entry => openDialog(`${LEVEL_LABEL[entry.level] ?? entry.level} · ${entry.source}`,
    h('dl', { className: 'cui-log-details' },
      [['Time', formatTime(entry.at)], ['Actor', entry.actor ?? 'System'], ['Message', entry.message], ...Object.entries(entry.details ?? {}).map(([key, value]) => [key, value ?? ''])]
        .map(([term, value]) => h('div', null, h('dt', null, term), h('dd', null, String(value))))));
  return h('div', { className: 'cui-fill' }, dataGrid({
    caption, loadPage, toolbar, groups: LOG_GROUPS, searchLabel: 'Search logs', rowKey: entry => entry.id,
    columns: [
      { key: 'at', label: 'Time', sortable: true, pin: 'start', render: entry => formatTime(entry.at) },
      { key: 'level', label: 'Level', render: entry => badge(LEVEL_LABEL[entry.level] ?? entry.level, LEVEL_TONE[entry.level], true) },
      { key: 'source', label: 'Source' },
      { key: 'actor', label: 'Actor', render: entry => entry.actor ?? 'System' },
      { key: 'message', label: 'Message' },
    ],
    rowActions: entry => [{ id: 'details', label: `Details for ${LEVEL_LABEL[entry.level] ?? entry.level} at ${formatTime(entry.at)}`, icon: 'more', onSelect: details }],
  }));
}
