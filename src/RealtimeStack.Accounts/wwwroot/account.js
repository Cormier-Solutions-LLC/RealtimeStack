// RealtimeStack Accounts console: the account and registration page for every
// signed-in user, plus the owner's operator pages (gateway status, connections,
// Config and Logs). Built on the Common.UI 0.5.0 shell markup in assets/cui.js.
import {
  alert, badge, button, CONFIG_SECTION, connectionSettings, createAppShell, dataGrid, formatTime, groupNavigation, h,
  logViewer, openDialog, pageHeader, serverInfrastructure, settingRow, settingsSection,
} from '/assets/cui.js';

const NAV = [
  { id: 'account', label: 'Account', href: '/account', icon: 'user' },
  { id: 'status', label: 'Status', href: '/account/status', icon: 'activity', section: 'Gateway', audience: 'admin' },
  { id: 'connections', label: 'Connections', href: '/account/connections', icon: 'plug', section: 'Gateway', audience: 'admin' },
  { id: 'gateway-link', label: 'Gateway', href: '/account/config/gateway', icon: 'link', section: CONFIG_SECTION, audience: 'admin' },
  { id: 'services', label: 'Services', href: '/account/config/services', icon: 'server', section: CONFIG_SECTION, audience: 'admin' },
  { id: 'logs', label: 'Logs', href: '/account/logs', icon: 'scroll', audience: 'admin' },
];

let session;
let release = { name: 'RealtimeStack' };
let shell;

async function request(path, { method = 'GET', body, signal } = {}) {
  const headers = method === 'GET' ? {} : { 'X-RealtimeStack-CSRF': session?.csrfToken || '' };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  const response = await fetch(path, { method, credentials: 'same-origin', cache: 'no-store', headers, signal, body: body === undefined ? undefined : JSON.stringify(body) });
  const data = response.status === 204 ? {} : await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(data.error || 'The service is temporarily unavailable. Please retry.');
  return data;
}

const isAdmin = () => Boolean(session?.authenticated && session.user?.god);
const gridQuery = query => new URLSearchParams({ page: String(query.page), pageSize: String(query.pageSize), filter: query.filter, groupBy: query.groupBy, sort: query.sort });
const server = () => ({
  infrastructure: release.infrastructure === 'internal' ? 'local' : release.infrastructure === 'public' ? 'public' : serverInfrastructure(location.hostname),
  host: location.host,
  status: 'online',
});
const readOnly = value => props => h('input', { ...props, className: 'cui-input', readOnly: true, value: value ?? 'Not set' });
const withProps = (node, props) => { for (const [key, value] of Object.entries(props)) if (value !== undefined) node.setAttribute(key, value); return node; };
const secretState = set => () => badge(set ? 'Set' : 'Not set', set ? 'success' : undefined, true);

/* ── Signed-out screen ───────────────────────────────────── */

function renderSignedOut(message) {
  document.documentElement.classList.add('cui-viewport');
  let login = session?.configured ? new URL(session.loginUrl, location.href) : null;
  if (login && login.origin !== location.origin) { login = null; message = 'The sign-in address could not be verified.'; }
  document.body.replaceChildren(h('main', { className: 'cui-auth', id: 'main' }, h('div', { className: 'cui-auth__card' },
    h('span', { className: 'cui-auth__brand' }, h('span', { className: 'cui-sidebar__mark', 'aria-hidden': 'true' }, 'RTS'), 'RealtimeStack'),
    h('h1', { className: 'cui-auth__title' }, 'Your account and registration'),
    h('p', { className: 'cui-muted' }, 'Free and open source. Register this installation with your Universal Access Management account. Registration has no charges or resource limits.'),
    message && alert(message, 'warning'),
    login ? h('a', { className: 'cui-btn cui-btn--primary cui-btn--block', href: login.href }, 'Sign in with Universal Access Management')
      : alert('Account registration has not been configured for this installation.', 'info'),
    release.aboutUrl && h('p', null, h('a', { href: release.aboutUrl }, 'About and pricing')),
    h('p', { className: 'cui-auth__footer' }, release.version ? `${server().infrastructure === 'local' ? 'Internal' : 'Public'} / v${release.version}` : server().infrastructure === 'local' ? 'Internal' : 'Public'))));
}

/* ── Pages ───────────────────────────────────────────────── */

function accountPage() {
  const user = session.user ?? {};
  const statusHost = h('div', { className: 'cui-stack-sm' }, h('p', { className: 'cui-muted' }, 'Checking registration…'));
  const register = button('Register this installation', { variant: 'primary', disabled: session.registrationAllowed === false });
  const showReceipt = receipt => {
    const registered = receipt.status === 'registered';
    register.textContent = registered ? 'Verify registration' : 'Register this installation';
    statusHost.replaceChildren(h('div', { className: 'cui-row' }, badge(registered ? 'Registered' : 'Not registered', registered ? 'success' : 'warning', true)),
      h('p', null, registered ? `Registered installation ${receipt.installationId}. Free, with no expiration.` : 'This installation has not been registered to your account.'));
  };
  const showError = error => statusHost.replaceChildren(alert(error.message, 'danger'));
  register.addEventListener('click', async () => {
    register.disabled = true;
    try { await loadSession(); showReceipt(await request('/api/product/registration', { method: 'POST' })); } catch (error) { showError(error); } finally { register.disabled = session.registrationAllowed === false; }
  });
  request('/api/product/registration').then(showReceipt, showError);
  const mode = h('div', { className: 'cui-segmented', role: 'group', 'aria-label': 'Display mode' },
    ['system', 'light', 'dark'].map(value => h('button', { type: 'button', 'data-cui-mode': value, 'aria-pressed': String(window.CommonUI?.getMode?.() === value) }, value[0].toUpperCase() + value.slice(1))));
  return h('div', { className: 'cui-settings__body' },
    pageHeader('Your account and registration', `Signed in as ${user.email || user.name || 'your central account'}.`),
    settingsSection({ title: 'Registration', description: 'Register this installation with your Universal Access Management account. Registration has no charges or resource limits.',
      children: [settingRow('Status', null, () => statusHost), session.registrationAllowed === false && alert('Only the installation owner can register or replace this managed installation receipt.', 'info')],
      footer: register }),
    settingsSection({ title: 'Account', description: 'Your name, email, password and passkeys live in Universal Access Management.',
      children: [settingRow('Name', null, readOnly(user.name)), settingRow('Email', null, readOnly(user.email)), settingRow('Role', null, readOnly(user.god ? 'Owner' : 'Member'))],
      footer: session.accountUrl && h('a', { className: 'cui-btn', href: session.accountUrl }, 'Edit account ↗') }),
    settingsSection({ title: 'Appearance', description: 'System follows this device. Your choice is remembered in this browser.', children: [settingRow('Display mode', null, () => mode)] }));
}

function statusPage() {
  const host = h('div', { className: 'cui-stack' }, h('p', { className: 'cui-muted' }, 'Loading gateway status…'));
  const load = async () => {
    try {
      const snapshot = await request('/api/admin/status');
      const metrics = snapshot.metrics ?? {};
      const stat = (label, value, note) => h('div', { className: 'cui-panel cui-stat' }, h('span', { className: 'cui-stat__label' }, label), h('span', { className: 'cui-stat__value' }, value), note && h('span', { className: 'cui-stat__delta' }, note));
      const uptime = seconds => (seconds >= 86400 ? `${Math.floor(seconds / 86400)} d` : seconds >= 3600 ? `${Math.floor(seconds / 3600)} h` : `${Math.floor(seconds / 60)} min`);
      host.replaceChildren(
        h('div', { className: 'cui-row' }, badge(snapshot.readiness === 'ready' ? 'Ready' : snapshot.readiness === 'draining' ? 'Draining' : 'Unavailable', snapshot.readiness === 'ready' ? 'success' : 'warning', true),
          h('span', { className: 'cui-muted' }, `${snapshot.serviceName} v${snapshot.serviceVersion} · instance ${snapshot.instanceId} · ${snapshot.endpoints?.topology ?? ''}`)),
        h('div', { className: 'cui-grid' },
          stat('Connections', snapshot.connections, `Peak ${metrics.peakConnections ?? 0}`),
          stat('Sessions', snapshot.authenticatedSessions),
          stat('Subscriptions', snapshot.subscriptions),
          stat('Queued messages', snapshot.queuedMessages, `${metrics.queueDrops ?? 0} dropped`),
          stat('Messages per second', Number(metrics.messagesPerSecond ?? 0).toFixed(1)),
          stat('Redis', metrics.redisHealthy ? 'Healthy' : 'Unhealthy', `${Number(metrics.redisLatencyMilliseconds ?? 0).toFixed(1)} ms`),
          stat('Uptime', uptime(snapshot.uptimeSeconds ?? 0)),
          stat('Auth failures', metrics.authenticationFailures ?? 0, `${metrics.authorizationFailures ?? 0} authorization`)),
        h('p', { className: 'cui-muted' }, `Updated ${formatTime(snapshot.timestamp)}.`));
    } catch (error) { host.replaceChildren(alert(error.message, 'warning')); }
  };
  load();
  return h('div', { className: 'cui-stack' }, pageHeader('Gateway status', 'Aggregate state of the gateway instance this console is linked to.', [button('Refresh', { iconName: 'refresh', onClick: load })]), host);
}

function downloadCsv(name, header, rows) {
  const escape = value => `"${String(value ?? '').replace(/"/g, '""')}"`;
  const blob = new Blob([[header, ...rows].map(row => row.map(escape).join(',')).join('\r\n')], { type: 'text/csv' });
  const link = h('a', { href: URL.createObjectURL(blob), download: name });
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}

function connectionsPage() {
  const warning = h('div', { style: { display: 'contents' } });
  const fields = [['Reference', 'reference'], ['Connected', 'createdAt'], ['Last activity', 'lastActivity'], ['Subscriptions', 'subscriptions'], ['Queued messages', 'queuedMessages']];
  const details = row => openDialog(`Connection ${row.reference}`, h('dl', { className: 'cui-log-details' },
    fields.map(([label, key]) => h('div', null, h('dt', null, label), h('dd', null, key.endsWith('At') || key === 'lastActivity' ? formatTime(row[key]) : String(row[key]))))));
  const grid = dataGrid({
    caption: 'Connections',
    searchLabel: 'Search connections',
    empty: 'No open connections.',
    loadPage: async (query, signal) => {
      try { const data = await request(`/api/admin/connections?${gridQuery(query)}`, { signal }); warning.replaceChildren(); return data; }
      catch (error) { if (!signal.aborted) warning.replaceChildren(alert(error.message, 'warning')); throw error; }
    },
    columns: [
      { key: 'reference', label: 'Reference', pin: 'start', render: row => h('span', { className: 'cui-mono' }, row.reference) },
      { key: 'createdAt', label: 'Connected', sortable: true, render: row => formatTime(row.createdAt) },
      { key: 'lastActivity', label: 'Last activity', sortable: true, render: row => formatTime(row.lastActivity) },
      { key: 'subscriptions', label: 'Subscriptions', sortable: true, numeric: true },
      { key: 'queuedMessages', label: 'Queued', sortable: true, numeric: true },
    ],
    rowActions: row => [
      { id: 'details', label: `Details for connection ${row.reference}`, icon: 'more', onSelect: details },
      { id: 'copy', label: `Copy reference ${row.reference}`, icon: 'copy', onSelect: () => navigator.clipboard?.writeText(row.reference) },
    ],
    bulkActions: [
      { id: 'export', label: 'Export CSV', icon: 'download', onRun: rows => downloadCsv('realtimestack-connections.csv', fields.map(([label]) => label), rows.map(row => fields.map(([, key]) => row[key]))) },
      { id: 'copy', label: 'Copy references', icon: 'copy', onRun: rows => navigator.clipboard?.writeText(rows.map(row => row.reference).join('\n')) },
    ],
    toolbar: button('Refresh', { size: 'sm', iconName: 'refresh', onClick: () => grid.reload() }),
  });
  return h('div', { className: 'cui-fill' }, pageHeader('Connections', 'Open WebSocket connections on the linked gateway instance. References are one-way hashes; identities, topics and payloads are never shown.'), warning, grid);
}

function gatewayConfigPage() {
  const host = h('div', { className: 'cui-settings__body' }, pageHeader('Gateway', 'The operator diagnostics API that powers Status, Connections and gateway Logs.'), h('p', { className: 'cui-muted' }, 'Loading…'));
  request('/api/admin/config').then(config => {
    let saved = config.gateway;
    const url = h('input', { className: 'cui-input', type: 'url', value: saved.url ?? '', placeholder: 'https://gateway.example/diagnostics/v1', autocomplete: 'off', required: true });
    const token = h('input', { className: 'cui-input', type: 'password', autocomplete: 'new-password', placeholder: saved.tokenSet ? 'Set. Leave blank to keep it.' : 'Not set' });
    const tokenState = h('span', null);
    const describe = () => {
      tokenState.replaceChildren(badge(saved.tokenSet ? 'Set' : 'Not set', saved.tokenSet ? 'success' : undefined, true));
      return saved.source === 'deployment' ? 'Currently from deployment configuration. Saving here overrides it.' : saved.updatedAt ? `Saved ${formatTime(saved.updatedAt)}${saved.updatedBy ? ` by ${saved.updatedBy}` : ''}.` : 'Not configured yet.';
    };
    const note = h('p', { className: 'cui-muted' }, describe());
    const form = connectionSettings({
      title: 'Gateway diagnostics',
      description: `Address of the gateway's /diagnostics/v1 API and its operator token. The token is stored encrypted on the server and never shown again.${config.gateway.allowHttp ? '' : ' Use https; deployment configuration can allow http on a private network.'}`,
      rows: [
        settingRow('Address', 'Base URL including the diagnostics path.', props => withProps(url, props)),
        settingRow('Operator token', 'The Diagnostics:OperatorToken of the gateway. A blank field keeps the current token.', props => h('div', { className: 'cui-stack-sm' }, withProps(token, props), tokenState)),
        note,
      ],
      dirty: () => url.value.trim().replace(/\/+$/, '') !== (saved.url ?? '') || token.value.length > 0,
      onSave: async () => {
        saved = { ...saved, ...(await request('/api/admin/config/gateway', { method: 'PUT', body: { url: url.value.trim(), token: token.value } })) };
        token.value = '';
        token.placeholder = saved.tokenSet ? 'Set. Leave blank to keep it.' : 'Not set';
        note.textContent = describe();
      },
      onTest: () => request('/api/admin/config/gateway/test', { method: 'POST' }),
    });
    describe();
    host.replaceChildren(host.firstChild, form);
  }, error => host.replaceChildren(host.firstChild, alert(error.message, 'danger')));
  return host;
}

function servicesConfigPage() {
  const host = h('div', { className: 'cui-settings__body' },
    pageHeader('Services', 'Remote services this console depends on. Deployment configuration sets these values; test them here with the running configuration.'),
    h('p', { className: 'cui-muted' }, 'Loading…'));
  request('/api/admin/config').then(config => {
    const deployment = h('p', { className: 'cui-muted' }, 'Set by deployment configuration (Helm values and mounted Secrets). Change them there and roll out.');
    const test = section => () => request(`/api/admin/config/${section}/test`, { method: 'POST' });
    const { access, redis, registration } = config;
    host.replaceChildren(host.firstChild,
      connectionSettings({ title: 'Universal Access Management', description: 'Sign-in for this console. The test reads the issuer’s OpenID configuration.', onTest: test('access'),
        rows: [settingRow('Issuer', null, readOnly(access.authority)), settingRow('Client ID', null, readOnly(access.clientId)), settingRow('Public URL', null, readOnly(access.publicUrl)),
          settingRow('Client secret', null, secretState(access.clientSecretSet)), deployment.cloneNode(true)] }),
      connectionSettings({ title: 'Redis', description: 'Stores sign-in tickets, registration receipts, Config values and the admin audit. The test pings Redis with the running connection.', onTest: test('redis'),
        rows: [settingRow('Endpoints', redis.endpointFromSecret ? 'Read from a Secret.' : null, readOnly(redis.endpoints ?? (redis.endpointFromSecret ? 'Set in a Secret' : null))),
          settingRow('ACL user', null, readOnly(redis.user)), settingRow('Key prefix', null, readOnly(redis.prefix)), redis.sentinelService && settingRow('Sentinel service', null, readOnly(redis.sentinelService)),
          settingRow('Password', null, secretState(redis.passwordSet)), deployment.cloneNode(true)] }),
      connectionSettings({ title: 'Registration', description: 'Free installation registration with the licensing service. The test fetches and validates the product configuration.', onTest: test('registration'),
        rows: [settingRow('Licensing origin', null, readOnly(registration.licensingOrigin)), settingRow('Installation ID', null, readOnly(registration.installationId)),
          settingRow('Deployment type', null, readOnly(registration.deploymentType)), settingRow('Owner only', 'Only the installation owner can register.', readOnly(registration.requireOwner ? 'Yes' : 'No')),
          settingRow('Status token', 'Used by the gateway to read the registration.', secretState(registration.serviceTokenSet)), deployment.cloneNode(true)] }));
  }, error => host.replaceChildren(host.firstChild, alert(error.message, 'danger')));
  return host;
}

function logsPage() {
  const warning = h('div', { style: { display: 'contents' } });
  let viewer;
  viewer = logViewer({
    caption: 'Logs',
    toolbar: button('Refresh', { size: 'sm', iconName: 'refresh', onClick: () => viewer.querySelector('.cui-data-grid').reload() }),
    loadPage: async (query, signal) => {
      const data = await request(`/api/admin/logs?${gridQuery(query)}`, { signal });
      warning.replaceChildren(...(data.warning ? [alert(data.warning, 'warning')] : []));
      return data;
    },
  });
  return h('div', { className: 'cui-fill' }, pageHeader('Logs', 'Recent gateway log records, log-level audit and every Config change and test made here. Secrets, tokens and request bodies are never recorded.'), warning, viewer);
}

const PAGES = {
  '/account': { id: 'account', title: 'Account', render: accountPage },
  '/account/status': { id: 'status', title: 'Gateway status', render: statusPage, admin: true, width: 'wide' },
  '/account/connections': { id: 'connections', title: 'Connections', render: connectionsPage, admin: true, width: 'fill' },
  '/account/config/gateway': { id: 'gateway-link', title: 'Gateway', render: gatewayConfigPage, admin: true },
  '/account/config/services': { id: 'services', title: 'Services', render: servicesConfigPage, admin: true },
  '/account/logs': { id: 'logs', title: 'Logs', render: logsPage, admin: true, width: 'fill' },
};

/* ── Routing and session ─────────────────────────────────── */

async function loadSession() {
  session = await request('/api/auth/sso/session');
  return session;
}

function route() {
  let page = PAGES[location.pathname.replace(/\/+$/, '')];
  if (!page || (page.admin && !isAdmin())) {
    history.replaceState(null, '', '/account');
    page = PAGES['/account'];
  }
  document.title = `${page.title} · RealtimeStack`;
  shell.render({
    sections: groupNavigation(NAV, { role: isAdmin() ? 'admin' : 'member', current: page.id, sectionOrder: ['Gateway'] }),
    current: page.id,
    title: page.title,
    width: page.width,
    body: page.render(),
  });
}

function signOut() {
  request('/api/auth/sso/logout', { method: 'POST' }).then(start, error => renderSignedOut(error.message));
}

async function start() {
  await loadSession();
  release = await request('/api/product/release').catch(() => release);
  if (!session.authenticated) { renderSignedOut(); return; }
  shell = createAppShell({
    brand: 'RealtimeStack',
    mark: 'RTS',
    homeHref: '/account',
    onNavigate: href => { if (href !== location.pathname) history.pushState(null, '', href); route(); },
  });
  const user = session.user ?? {};
  shell.setAccount({
    name: user.name || user.email || 'Your account',
    detail: user.god ? 'Owner' : 'Member',
    source: 'access',
    editHref: session.accountUrl || undefined,
    onSignOut: signOut,
    menu: [
      session.adminAccountsUrl && { id: 'accounts', label: 'Manage accounts', href: session.adminAccountsUrl, external: true },
      session.integrationsUrl && { id: 'integrations', label: 'Shared integrations', href: session.integrationsUrl, external: true },
      release.aboutUrl && { id: 'about', label: 'About and pricing', href: release.aboutUrl },
    ].filter(Boolean),
  });
  shell.setRelease(server(), release.version ? { name: release.name, version: release.version } : undefined);
  document.body.replaceChildren(shell.root);
  route();
}

// Back and Forward restore the view after re-checking the session and role.
window.addEventListener('popstate', () => {
  loadSession().then(() => (session.authenticated && shell ? route() : renderSignedOut()), error => renderSignedOut(error.message));
});

start().catch(error => renderSignedOut(error.message));
