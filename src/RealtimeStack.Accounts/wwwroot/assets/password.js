// Common.UI enhancement for HTML forms, including fields added by dialogs.
(() => {
  const selector = 'input[type="password"]';
  const ns = 'http://www.w3.org/2000/svg';
  function attach(input) {
    if (input.closest('.cui-password, [data-password-toggle]')) return;
    const wrapper = document.createElement('span');
    wrapper.className = 'cui-password';
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'cui-password__toggle';
    if (input.id) button.setAttribute('aria-controls', input.id);
    const eye = document.createElementNS(ns, 'svg');
    eye.setAttribute('viewBox', '0 0 24 24');
    eye.setAttribute('aria-hidden', 'true');
    for (const d of ['M2 12Q12 -3 22 12Q12 27 2 12Z M15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0', 'M3 3L21 21']) {
      const path = document.createElementNS(ns, 'path');
      path.setAttribute('d', d);
      eye.append(path);
    }
    button.append(eye);
    const sync = () => {
      const visible = input.type === 'text';
      button.title = visible ? 'Hide password' : 'Show password';
      button.setAttribute('aria-label', button.title);
      button.setAttribute('aria-pressed', String(visible));
      button.disabled = input.disabled;
    };
    function mask() {
      if (input.type === 'text') input.type = 'password';
      sync();
    }
    sync();
    button.addEventListener('pointerdown', event => {
      if (wrapper.contains(document.activeElement)) event.preventDefault();
    });
    button.addEventListener('click', () => {
      if (input.matches(':disabled')) return;
      input.type = input.type === 'password' ? 'text' : 'password';
      sync();
    });
    wrapper.addEventListener('focusout', event => {
      if (!wrapper.contains(event.relatedTarget)) mask();
    });
    const focused = document.activeElement === input;
    input.before(wrapper);
    wrapper.append(input, button);
    if (focused) input.focus({ preventScroll: true });
    new MutationObserver(sync).observe(input, { attributes: true, attributeFilter: ['disabled', 'type'] });
  }
  function scan(node) {
    if (node.matches?.(selector)) attach(node);
    node.querySelectorAll?.(selector).forEach(attach);
  }
  function maskForm(event) {
    for (const input of event.target.querySelectorAll('.cui-password > input[type="text"]')) {
      input.type = 'password';
    }
  }
  document.addEventListener('reset', maskForm, true);
  document.addEventListener('submit', maskForm, true);
  new MutationObserver(records => {
    for (const record of records) {
      for (const node of record.addedNodes) if (node.isConnected) scan(node);
    }
  }).observe(document, { childList: true, subtree: true });
  scan(document);
})();
