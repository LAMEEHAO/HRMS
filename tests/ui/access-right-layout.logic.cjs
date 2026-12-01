const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('./helpers/localized-vm.cjs');
const read = file => fs.readFileSync(path.resolve(__dirname, '../..', file), 'utf8');

test('access-right action rows load their own versioned styles, without recruitment dependencies', () => {
  const view = read('Pages/Dashboard/AccessRightSetup.cshtml');
  assert.match(view, /href="~\/css\/access-right-setup\.css" asp-append-version="true"/);
  assert.match(view, /it-setup-page access-right-page/);
  assert.doesNotMatch(read('wwwroot/css/recruitment-shared.css'), /\.ar-actions-row|\.ar-action-item/);
  assert.doesNotMatch(view, /recruitment-shared\.css/);
});

test('named actions have a grouped label, aligned text and existing form bindings', () => {
  const view = read('Pages/Dashboard/AccessRightSetup.cshtml');
  assert.match(view, /role="group" aria-label="@L\["\{0\} specific actions", row.ModuleName\]"/);
  assert.match(view, /class="ar-action-copy"[\s\S]*class="ar-action-label"[\s\S]*class="ar-action-code"/);
  const checkbox = view.match(/<input type="checkbox" name="actionIds"[^>]+>/)?.[0];
  assert.ok(checkbox);
  for (const attribute of ['value="@act.ActionId"', 'checked="@act.IsAllowed"', 'data-ar-action',
    'data-ar-module-id="@row.ModuleId"', 'data-ar-row="@row.ModuleId"']) assert.ok(checkbox.includes(attribute));
  assert.match(view, /if \(canEdit\)[\s\S]*name="actionIds"[\s\S]*else[\s\S]*act.IsAllowed \? "✓" : "—"/);
  assert.match(view, /!canEdit \? "is-readonly"/);
});

test('action cards wrap long codes, respect themes and preserve visible keyboard focus', () => {
  const css = read('wwwroot/css/access-right-setup.css');
  assert.match(css, /grid-template-columns:\s*repeat\(auto-fit, minmax\(min\(100%, 210px\), 1fr\)\)/);
  assert.match(css, /\.access-right-page \.ar-actions-row > td\s*\{[^}]*text-align: left/);
  assert.match(css, /\.ar-action-item\s*\{[^}]*display: flex;[^}]*align-items: flex-start/);
  assert.match(css, /\.ar-action-code\s*\{[^}]*font-size: 11px;[^}]*overflow-wrap: anywhere/);
  assert.match(css, /:has\(input:focus-visible\)/);
  assert.match(css, /:has\(input:checked\)/);
  assert.match(css, /@media \(max-width: 760px\)/);
  for (const token of ['--dash-ink', '--dash-muted', '--dash-border', '--dash-blue', '--dash-blue-soft'])
    assert.ok(css.includes(token));
});

function matrixFixture() {
  function element(attrs = {}) {
    return {
      attrs, checked: false, disabled: false, listeners: {}, textContent: '',
      getAttribute(name) { return attrs[name] ?? null; },
      hasAttribute(name) { return name in attrs; },
      addEventListener(name, listener) { this.listeners[name] = listener; },
      fire(name, event = {}) { this.listeners[name]?.(event); },
      get type() { return attrs.type; }
    };
  }
  const parentView = element({type: 'checkbox', 'data-ar-col': 'view', 'data-ar-row': '10'});
  const view = element({type: 'checkbox', 'data-ar-col': 'view', 'data-ar-row': '20'});
  const named = element({type: 'checkbox', name: 'actionIds', 'data-ar-row': '20', 'data-ar-action': '', 'data-ar-module-id': '20'});
  const undo = element({'data-ar-undo': ''});
  const redo = element({'data-ar-redo': ''});
  const clear = element({'data-ar-clear-all': ''});
  const elements = [
    element({'data-ar-module-id': '10', 'data-ar-parent-id': '', 'data-ar-is-group': 'true'}),
    element({'data-ar-module-id': '20', 'data-ar-parent-id': '10', 'data-ar-is-group': 'false'}),
    parentView, view, named, undo, redo, clear,
    element({'data-ar-view-count': ''}), element({'data-ar-empty-warning': ''}), element({'data-ar-history-status': ''})];
  const form = element();
  form.querySelectorAll = selector => elements.filter(item => {
    for (const [, name, value] of selector.matchAll(/\[([\w-]+)(?:=['"]([^'"]*)['"])?\]/g)) {
      if (!item.hasAttribute(name) || value !== undefined && item.getAttribute(name) !== value) return false;
    }
    return !selector.includes(':checked') || item.checked;
  });
  form.querySelector = selector => form.querySelectorAll(selector)[0] ?? null;
  const root = element();
  root.querySelector = selector => selector === '[data-ar-form]' ? form : null;
  root.querySelectorAll = () => [];
  vm.runInNewContext(read('wwwroot/js/module-setup.js'), {
    document: {querySelector: () => root, documentElement: {hasAttribute: () => true}}
  });
  const change = (box, checked) => { box.checked = checked; form.fire('change', {target: box}); };
  return {parentView, view, named, undo, redo, clear, change};
}

test('a named checkbox implies module/ancestor View and participates in Undo/Redo', () => {
  const m = matrixFixture();
  m.change(m.named, true);
  assert.ok(m.named.checked && m.view.checked && m.parentView.checked);
  assert.equal(m.undo.disabled, false);
  m.undo.fire('click');
  assert.ok(!m.named.checked && !m.view.checked && !m.parentView.checked);
  m.redo.fire('click');
  assert.ok(m.named.checked && m.view.checked && m.parentView.checked);
});

test('clearing parent View or all rights also clears named actions, and Undo restores them', () => {
  const m = matrixFixture();
  m.change(m.named, true);
  m.change(m.parentView, false);
  assert.ok(!m.parentView.checked && !m.view.checked && !m.named.checked);
  m.undo.fire('click');
  assert.ok(m.named.checked && m.view.checked && m.parentView.checked);
  m.clear.fire('click');
  assert.ok(!m.parentView.checked && !m.view.checked && !m.named.checked);
  m.undo.fire('click');
  assert.ok(m.named.checked && m.view.checked && m.parentView.checked);
});

test('cross-scope structural containers render read-only without checkboxes and preserve parent/child traversal', () => {
  const view = read('Pages/Dashboard/AccessRightSetup.cshtml');
  assert.match(view, /@if \(!row\.IsStructuralContainer\)[\s\S]*name="presentIds"/);
  assert.match(view, /data-ar-container="@\(row\.IsStructuralContainer \? "true" : null\)"/);
  assert.match(view, /matrix\.ManageableCount/);

  // Simulate editable root group (10) -> structural container without view checkbox (15) -> editable child page (20)
  function element(attrs = {}) {
    return {
      attrs, checked: false, disabled: false, listeners: {}, textContent: '',
      getAttribute(name) { return attrs[name] ?? null; },
      hasAttribute(name) { return name in attrs; },
      addEventListener(name, listener) { this.listeners[name] = listener; },
      fire(name, event = {}) { this.listeners[name]?.(event); },
      get type() { return attrs.type; }
    };
  }
  const rootView = element({type: 'checkbox', 'data-ar-col': 'view', 'data-ar-row': '10'});
  const childView = element({type: 'checkbox', 'data-ar-col': 'view', 'data-ar-row': '20'});
  const elements = [
    element({'data-ar-module-id': '10', 'data-ar-parent-id': '', 'data-ar-is-group': 'true'}),
    element({'data-ar-module-id': '15', 'data-ar-parent-id': '10', 'data-ar-is-group': 'true', 'data-ar-container': 'true'}),
    element({'data-ar-module-id': '20', 'data-ar-parent-id': '15', 'data-ar-is-group': 'false'}),
    rootView, childView,
    element({'data-ar-view-count': ''}), element({'data-ar-empty-warning': ''})
  ];
  const form = element();
  form.querySelectorAll = selector => elements.filter(item => {
    for (const [, name, value] of selector.matchAll(/\[([\w-]+)(?:=['"]([^'"]*)['"])?\]/g)) {
      if (!item.hasAttribute(name) || value !== undefined && item.getAttribute(name) !== value) return false;
    }
    return !selector.includes(':checked') || item.checked;
  });
  form.querySelector = selector => form.querySelectorAll(selector)[0] ?? null;
  const root = element();
  root.querySelector = selector => selector === '[data-ar-form]' ? form : null;
  root.querySelectorAll = () => [];
  vm.runInNewContext(read('wwwroot/js/module-setup.js'), {
    document: {querySelector: () => root, documentElement: {hasAttribute: () => true}}
  });

  // Checking child under structural container ticks editable grandparent (10)
  childView.checked = true;
  form.fire('change', {target: childView});
  assert.ok(rootView.checked && childView.checked);

  // Clearing editable grandparent (10) cascades through structural container (15) to clear child (20)
  rootView.checked = false;
  form.fire('change', {target: rootView});
  assert.ok(!rootView.checked && !childView.checked);
});
