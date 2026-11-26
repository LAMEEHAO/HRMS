const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const root = path.resolve(__dirname, '../..');
const read = rel => fs.readFileSync(path.join(root, rel), 'utf8');

function loadModuleBlocksScript() {
  const code = read('wwwroot/js/learning-module-blocks.js');
  const windowObj = {
    lmsModuleBuilderConfig: { isReadOnly: false, l10n: {} }
  };
  const sandbox = {
    window: windowObj,
    document: {
      readyState: 'complete',
      addEventListener() {},
      querySelectorAll() { return []; },
      querySelector() { return null; }
    },
    setTimeout,
    clearTimeout
  };
  vm.runInNewContext(code, sandbox);
  return windowObj;
}

test('text block partial renders formatting toolbar matching email template without inline styles', () => {
  const partial = read('Pages/Learning/_CourseModuleBlocksPartial.cshtml');
  for (const marker of [
    'data-lms-rte',
    'data-lms-rte-history="undo"',
    'data-lms-rte-history="redo"',
    'data-lms-rte-format="bold"',
    'data-lms-rte-format="italic"',
    'data-lms-rte-format="underline"',
    'data-lms-rte-format="strike"',
    'data-lms-rte-size',
    '<option value="12">',
    '<option value="14">',
    '<option value="18">',
    '<option value="22">',
    '<option value="28">',
    'data-lms-rte-format="bullet"',
    'data-lms-rte-editor'
  ]) {
    assert.ok(partial.includes(marker), `Missing marker in partial: ${marker}`);
  }
  assert.doesNotMatch(partial, /\bstyle\s*=/i, 'Partial must not contain inline style attributes');
});

test('Player and course editors wire rich-text rendering and pre-submit/duplicate sync', () => {
  const player = read('Pages/Learning/Player.cshtml');
  assert.match(player, /LearningMarkdownRenderer\.RenderRichTextToHtml\(block\.Content\)/);

  for (const editorFile of ['Pages/Learning/CourseEdit.cshtml', 'Pages/Learning/SharedCourseEdit.cshtml']) {
    const view = read(editorFile);
    assert.ok(view.includes('window.syncAllRichTextBlocks'), `${editorFile} should sync rich text blocks`);
    assert.ok(view.includes('["Bold selected text"]'), `${editorFile} should include formatting l10n`);
    assert.ok(view.includes('["Text size"]'), `${editorFile} should include size l10n`);
    assert.ok(view.includes('["Text formatting"]'), `${editorFile} should include toolbar aria-label l10n`);
  }
});

test('rich-text renderer safely formats bold, italic, underline, strike, valid sizes, bullets, and escapes XSS', () => {
  const win = loadModuleBlocksScript();
  const rte = win.lmsRichText;
  assert.ok(rte, 'window.lmsRichText should be exposed');

  const input = [
    '**Bold** *Italic* ***Both*** __Underline__ ~~Strike~~',
    '[size:22]**__Title__**[/size]',
    '[size:99]OutOfRange[/size] [size:5]TooSmall[/size]',
    '- Bullet **one**',
    '- Bullet [size:12]two[/size] and **bold *nested***',
    '<script>alert(1)</script>'
  ].join('\n');

  const visualHtml = rte.renderToVisualHtml(input);
  assert.ok(visualHtml.includes('<strong>Bold</strong>'));
  assert.ok(visualHtml.includes('<em>Italic</em>'));
  assert.ok(visualHtml.includes('<strong><em>Both</em></strong>'));
  assert.ok(visualHtml.includes('<u>Underline</u>'));
  assert.ok(visualHtml.includes('<s>Strike</s>'));
  assert.ok(visualHtml.includes('data-lms-font-size="22"'));
  assert.ok(visualHtml.includes('font-size:22px'));
  assert.ok(visualHtml.includes('<strong><u>Title</u></strong>'));
  assert.ok(visualHtml.includes('OutOfRange'));
  assert.ok(visualHtml.includes('TooSmall'));
  assert.ok(!visualHtml.includes('font-size:99px'));
  assert.ok(!visualHtml.includes('font-size:5px'));
  assert.ok(visualHtml.includes('<ul><li>Bullet <strong>one</strong></li><li>Bullet <span class="lms-text-size" data-lms-font-size="12" style="font-size:12px">two</span> and <strong>bold <em>nested</em></strong></li></ul>'));
  assert.ok(!visualHtml.includes('<script>'));
  assert.ok(visualHtml.includes('&lt;script&gt;alert(1)&lt;/script&gt;'));

  const previewHtml = rte.renderToPreviewHtml('- Item 1\nPlain line');
  assert.ok(previewHtml.includes('<ul class="lms-rt-list"><li>Item 1</li></ul>'));
  assert.ok(previewHtml.includes('<div class="lms-rt-line">Plain line</div>'));
});

test('visual DOM serializer round-trips formatting, nested lists, and nested size spans cleanly', () => {
  const win = loadModuleBlocksScript();
  const rte = win.lmsRichText;

  const textNode = value => ({ nodeType: 3, nodeValue: value });
  const elem = (tagName, children = [], opts = {}) => ({
    nodeType: 1,
    tagName: tagName.toUpperCase(),
    nodeName: tagName.toUpperCase(),
    childNodes: children,
    children: children.filter(c => c.nodeType === 1),
    firstChild: children[0] || null,
    style: opts.style || {},
    dataset: opts.dataset || {},
    getAttribute(name) {
      if (name === 'data-lms-font-size') return opts.dataset?.lmsFontSize || '';
      return '';
    }
  });

  // Empty editor with single <br>
  assert.equal(rte.serializeVisualElement(elem('div', [elem('br')])), '');
  assert.equal(rte.serializeVisualElement(elem('div', [elem('div', [elem('br')])])), '');

  // Formatted text + nested size + list inside div wrapper
  const dom = elem('div', [
    elem('div', [
      elem('strong', [textNode('Bold')]),
      textNode(' '),
      elem('em', [textNode('Italic')]),
      textNode(' '),
      elem('u', [textNode('Under')]),
      textNode(' '),
      elem('s', [textNode('Strike')])
    ]),
    elem('div', [
      elem('span', [
        textNode('Hello '),
        elem('span', [textNode('small')], { dataset: { lmsFontSize: '12' } }),
        textNode(' world')
      ], { dataset: { lmsFontSize: '22' } })
    ]),
    elem('div', [
      elem('ul', [
        elem('li', [elem('strong', [textNode('First')])]),
        elem('li', [textNode('Second')])
      ])
    ])
  ]);

  const serialized = rte.serializeVisualElement(dom);
  assert.equal(
    serialized,
    [
      '**Bold** *Italic* __Under__ ~~Strike~~',
      '[size:22]Hello[/size] [size:12]small[/size] [size:22]world[/size]',
      '- **First**',
      '- Second'
    ].join('\n')
  );
});

test('learning i18n files are valid JSON and include Text formatting label', () => {
  for (const rel of ['Resources/i18n/zh-CN/learning.json', 'Resources/i18n/ms/learning.json']) {
    const parsed = JSON.parse(read(rel));
    assert.ok(typeof parsed['Text formatting'] === 'string' && parsed['Text formatting'].length > 0, `${rel} missing Text formatting`);
  }
});
