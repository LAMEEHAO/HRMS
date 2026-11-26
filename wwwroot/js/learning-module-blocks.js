(function () {
    'use strict';

    function cfg() {
        return window.lmsModuleBuilderConfig || {};
    }

    function tr(key, ...args) {
        const l10n = cfg().l10n || {};
        let str = l10n[key] || (typeof window.t === 'function' ? window.t(key) : key);
        args.forEach((arg, idx) => {
            str = str.replaceAll('{' + idx + '}', String(arg));
        });
        return str;
    }

    function markDirty() {
        if (typeof window.setDirty === 'function') {
            window.setDirty(true);
        }
    }

    function getDisplayFileName(url) {
        if (!url) return '';
        let clean = String(url).trim().split('?')[0].split('#')[0];
        const parts = clean.split('/');
        let seg = parts[parts.length - 1] || clean;
        try { seg = decodeURIComponent(seg); } catch (_) {}
        if (/^[0-9a-fA-F]{32}_/.test(seg)) {
            return seg.slice(33);
        }
        return seg;
    }

    function blockIconSvg(uiKind) {
        if (uiKind === 'video') {
            return '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" aria-hidden="true"><polygon points="5 3 19 12 5 21 5 3"/></svg>';
        }
        if (uiKind === 'pdf') {
            return '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" aria-hidden="true"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/></svg>';
        }
        if (uiKind === 'ppt') {
            return '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" aria-hidden="true"><rect x="2" y="3" width="20" height="14" rx="2"/><line x1="8" y1="21" x2="16" y2="21"/><line x1="12" y1="17" x2="12" y2="21"/></svg>';
        }
        if (uiKind === 'image') {
            return '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" aria-hidden="true"><rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="8.5" cy="8.5" r="1.5"/><polyline points="21 15 16 10 5 21"/></svg>';
        }
        return '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" aria-hidden="true"><line x1="17" y1="10" x2="3" y2="10"/><line x1="21" y1="6" x2="3" y2="6"/><line x1="21" y1="14" x2="3" y2="14"/><line x1="17" y1="18" x2="3" y2="18"/></svg>';
    }

    function escapeHtml(text) {
        return String(text || '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function escapeAttr(text) {
        return escapeHtml(text);
    }

    const RTE_MIN_FONT_SIZE = 10;
    const RTE_MAX_FONT_SIZE = 36;
    const RTE_MAX_HISTORY = 100;
    const RTE_FORMAT_COMMANDS = {
        bold: 'bold',
        italic: 'italic',
        underline: 'underline',
        strike: 'strikeThrough',
        bullet: 'insertUnorderedList'
    };
    const rteStates = new WeakMap();

    function renderRichTextLineToHtml(rawLine) {
        let html = escapeHtml(rawLine);
        html = html.replace(/(^|[^*])\*\*\*([^*\n]+?)\*\*\*(?!\*)/g, '$1<strong><em>$2</em></strong>');
        html = html.replace(/(^|[^*])\*([^*\n]+?)\*(?!\*(?!\*))/g, '$1<em>$2</em>');
        html = html.replace(/\*\*((?:(?!\*\*).)+?)\*\*/g, '<strong>$1</strong>');
        html = html.replace(/(^|[^*])\*([^*\n]+?)\*(?!\*)/g, '$1<em>$2</em>');
        html = html.replace(/__([^_\n]+?)__/g, '<u>$1</u>');
        html = html.replace(/~~([^~\n]+?)~~/g, '<s>$1</s>');
        html = html.replace(/\[size:([0-9]+)\]([^\n]*?)\[\/size\]/gi, (_, sz, txt) => {
            const clean = Number.parseInt(sz, 10);
            if (!Number.isInteger(clean) || clean < RTE_MIN_FONT_SIZE || clean > RTE_MAX_FONT_SIZE) return txt;
            return '<span class="lms-text-size" data-lms-font-size="' + clean + '" style="font-size:' + clean + 'px">' + txt + '</span>';
        });
        return html || '<br>';
    }

    function renderRichTextToHtml(text, forPreview) {
        const normalized = String(text || '').replace(/\r\n/g, '\n').replace(/\r/g, '\n');
        if (!normalized) {
            return forPreview ? '' : '<div><br></div>';
        }
        const lines = normalized.split('\n');
        const out = [];
        let inList = false;
        const listOpen = forPreview ? '<ul class="lms-rt-list">' : '<ul>';
        const lineOpen = forPreview ? '<div class="lms-rt-line">' : '<div>';

        lines.forEach(raw => {
            const isBullet = raw.startsWith('- ');
            if (isBullet && !inList) {
                out.push(listOpen);
                inList = true;
            } else if (!isBullet && inList) {
                out.push('</ul>');
                inList = false;
            }
            if (isBullet) {
                out.push('<li>' + renderRichTextLineToHtml(raw.slice(2)) + '</li>');
            } else {
                out.push(lineOpen + renderRichTextLineToHtml(raw) + '</div>');
            }
        });
        if (inList) out.push('</ul>');
        return out.join('') || (forPreview ? '' : '<div><br></div>');
    }

    function wrapWithTokenPreservingEdges(content, prefix, suffix) {
        if (!content || !content.trim()) return content;
        const lines = content.split('\n');
        return lines.map(line => {
            if (!line || !line.trim()) return line;
            const match = /^(\s*)([\s\S]*?)(\s*)$/.exec(line);
            if (!match) return line;
            return match[1] + prefix + match[2] + suffix + match[3];
        }).join('\n');
    }

    function wrapWithSizePreservingInnerSizes(content, px) {
        if (!content || !content.trim()) return content;
        const sizePattern = /(\[size:\d+\][\s\S]*?\[\/size\])/gi;
        if (!sizePattern.test(content)) {
            return wrapWithTokenPreservingEdges(content, '[size:' + px + ']', '[/size]');
        }
        return content
            .split(sizePattern)
            .map(part => {
                if (!part) return '';
                if (/^\[size:\d+\][\s\S]*?\[\/size\]$/i.test(part)) return part;
                return wrapWithTokenPreservingEdges(part, '[size:' + px + ']', '[/size]');
            })
            .join('');
    }

    function serializeInlineNode(node) {
        if (!node) return '';
        if (node.nodeType === 3) {
            return (node.nodeValue || '').replace(/\u200B/g, '').replace(/\u00A0/g, ' ');
        }
        if (node.nodeType !== 1) return '';

        const tag = String(node.tagName || '').toLowerCase();
        if (tag === 'br') return '\n';

        let inner = '';
        const children = node.childNodes ? Array.from(node.childNodes) : [];
        children.forEach(child => {
            const isBlockChild = child.nodeType === 1 && /^(div|p|li|ul|ol)$/i.test(child.tagName || '');
            const serialized = serializeInlineNode(child);
            if (isBlockChild) {
                if (inner && !inner.endsWith('\n')) inner += '\n';
                inner += serialized.replace(/\n+$/, '');
            } else {
                inner += serialized;
            }
        });

        let result = inner;
        const style = node.style || {};
        const fontWeight = String(style.fontWeight || '').toLowerCase();
        const textDeco = String(style.textDecorationLine || style.textDecoration || '').toLowerCase();
        const isBold = tag === 'b' || tag === 'strong' || fontWeight === 'bold' || Number.parseInt(fontWeight, 10) >= 600;
        const isItalic = tag === 'i' || tag === 'em' || String(style.fontStyle || '').toLowerCase() === 'italic';
        const isUnderline = tag === 'u' || textDeco.includes('underline');
        const isStrike = tag === 's' || tag === 'strike' || tag === 'del' || textDeco.includes('line-through');

        const rawSize = (node.dataset && node.dataset.lmsFontSize) || (typeof node.getAttribute === 'function' ? node.getAttribute('data-lms-font-size') : '') || '';
        const parsedSize = Number.parseInt(rawSize, 10);

        if (isItalic) result = wrapWithTokenPreservingEdges(result, '*', '*');
        if (isBold) result = wrapWithTokenPreservingEdges(result, '**', '**');
        if (isUnderline) result = wrapWithTokenPreservingEdges(result, '__', '__');
        if (isStrike) result = wrapWithTokenPreservingEdges(result, '~~', '~~');
        if (Number.isInteger(parsedSize) && parsedSize >= RTE_MIN_FONT_SIZE && parsedSize <= RTE_MAX_FONT_SIZE) {
            result = wrapWithSizePreservingInnerSizes(result, parsedSize);
        }
        return result;
    }

    function collectBlockLines(parentNode, lines) {
        let inlineRun = '';
        const flushInlineRun = () => {
            if (!inlineRun) return;
            lines.push(...inlineRun.split('\n'));
            inlineRun = '';
        };

        const children = parentNode.childNodes ? Array.from(parentNode.childNodes) : [];
        children.forEach(node => {
            if (node.nodeType === 1) {
                const tag = String(node.tagName || '').toLowerCase();
                if (tag === 'ul' || tag === 'ol') {
                    flushInlineRun();
                    const items = node.children ? Array.from(node.children) : Array.from(node.childNodes || []);
                    items.forEach(li => {
                        if (li.nodeType === 1 && String(li.tagName || '').toLowerCase() === 'li') {
                            const txt = serializeInlineNode(li).replace(/\n+$/, '');
                            lines.push('- ' + txt);
                        }
                    });
                    return;
                }
                if (tag === 'div' || tag === 'p') {
                    flushInlineRun();
                    const childElems = node.children ? Array.from(node.children) : [];
                    const hasListChild = childElems.some(c => /^(ul|ol)$/i.test(c.tagName || ''));
                    if (hasListChild) {
                        collectBlockLines(node, lines);
                    } else if (node.childNodes && node.childNodes.length === 1 && String(node.firstChild.nodeName || '').toUpperCase() === 'BR') {
                        lines.push('');
                    } else {
                        const txt = serializeInlineNode(node).replace(/\n+$/, '');
                        lines.push(...txt.split('\n'));
                    }
                    return;
                }
            }
            inlineRun += serializeInlineNode(node);
        });
        flushInlineRun();
    }

    function serializeVisualElement(visual) {
        if (!visual) return '';
        const childNodes = visual.childNodes ? Array.from(visual.childNodes) : [];
        if (childNodes.length === 0) return '';
        if (childNodes.length === 1 && childNodes[0].nodeType === 1 && String(childNodes[0].tagName || '').toLowerCase() === 'br') {
            return '';
        }

        const lines = [];
        collectBlockLines(visual, lines);
        return lines.join('\n').replace(/\u200B/g, '').replace(/\u00A0/g, ' ');
    }

    function buildRichTextBlockHtml(mi, bi, isReadOnly) {
        const toolbarHtml = isReadOnly ? '' : `
            <div class="lms-rte-toolbar" role="toolbar" aria-label="${escapeAttr(tr('Text formatting'))}">
                <button type="button" class="lms-rte-btn" data-lms-rte-history="undo" title="${escapeAttr(tr('Undo (Ctrl+Z)'))}" aria-label="${escapeAttr(tr('Undo'))}" disabled>
                    <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M9 14 4 9l5-5"/><path d="M4 9h10.5a5.5 5.5 0 0 1 0 11H11"/></svg>
                </button>
                <button type="button" class="lms-rte-btn" data-lms-rte-history="redo" title="${escapeAttr(tr('Redo (Ctrl+Y)'))}" aria-label="${escapeAttr(tr('Redo'))}" disabled>
                    <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m15 14 5-5-5-5"/><path d="M20 9H9.5a5.5 5.5 0 0 0 0 11H13"/></svg>
                </button>
                <span class="lms-rte-divider" aria-hidden="true"></span>
                <button type="button" class="lms-rte-btn" data-lms-rte-format="bold" title="${escapeAttr(tr('Bold selected text'))}" aria-label="${escapeAttr(tr('Bold selected text'))}" aria-pressed="false"><strong>B</strong></button>
                <button type="button" class="lms-rte-btn" data-lms-rte-format="italic" title="${escapeAttr(tr('Italic selected text'))}" aria-label="${escapeAttr(tr('Italic selected text'))}" aria-pressed="false"><em>I</em></button>
                <button type="button" class="lms-rte-btn" data-lms-rte-format="underline" title="${escapeAttr(tr('Underline selected text'))}" aria-label="${escapeAttr(tr('Underline selected text'))}" aria-pressed="false"><u>U</u></button>
                <button type="button" class="lms-rte-btn" data-lms-rte-format="strike" title="${escapeAttr(tr('Strikethrough selected text'))}" aria-label="${escapeAttr(tr('Strikethrough selected text'))}" aria-pressed="false"><s>S</s></button>
                <select class="lms-rte-size" data-lms-rte-size title="${escapeAttr(tr('Text size'))}" aria-label="${escapeAttr(tr('Text size'))}">
                    <option value="">${escapeHtml(tr('Text size'))}</option>
                    <option value="12">${escapeHtml(tr('Small (12 px)'))}</option>
                    <option value="14">${escapeHtml(tr('Normal (14 px)'))}</option>
                    <option value="18">${escapeHtml(tr('Large (18 px)'))}</option>
                    <option value="22">${escapeHtml(tr('Extra large (22 px)'))}</option>
                    <option value="28">${escapeHtml(tr('Heading (28 px)'))}</option>
                </select>
                <button type="button" class="lms-rte-btn lms-rte-btn-list" data-lms-rte-format="bullet" title="${escapeAttr(tr('Add bullet list'))}" aria-label="${escapeAttr(tr('Add bullet list'))}" aria-pressed="false">
                    <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><line x1="8" y1="6" x2="21" y2="6"/><line x1="8" y1="12" x2="21" y2="12"/><line x1="8" y1="18" x2="21" y2="18"/><line x1="3" y1="6" x2="3.01" y2="6"/><line x1="3" y1="12" x2="3.01" y2="12"/><line x1="3" y1="18" x2="3.01" y2="18"/></svg>
                    <span>${escapeHtml(tr('List'))}</span>
                </button>
            </div>
        `;
        return `
            <div class="lms-rte-wrap${isReadOnly ? ' is-readonly' : ''}" data-lms-rte>
                ${toolbarHtml}
                <textarea name="Input.Modules[${mi}].Blocks[${bi}].Content" rows="4" class="lms-textarea block-content-input lms-rte-source" placeholder="${escapeAttr(tr('Write lesson text here...'))}" oninput="onBlockContentChanged(this)"${isReadOnly ? ' disabled' : ''}></textarea>
                <div class="lms-rte-editor${isReadOnly ? ' is-readonly' : ''}" data-lms-rte-editor data-placeholder="${escapeAttr(tr('Write lesson text here...'))}" contenteditable="${isReadOnly ? 'false' : 'true'}" role="textbox" aria-multiline="true" aria-label="${escapeAttr(tr('Text Block'))}" hidden></div>
            </div>
        `;
    }

    function updateRteEmptyState(state) {
        if (!state || !state.editor) return;
        const hasList = Boolean(state.editor.querySelector && state.editor.querySelector('ul, ol'));
        const isEmpty = !hasList && !(state.textarea && state.textarea.value.trim());
        state.editor.classList.toggle('is-empty', isEmpty);
    }

    function saveRteSelection(state) {
        if (!state || !state.editor || typeof window.getSelection !== 'function') return;
        const sel = window.getSelection();
        if (!sel || sel.rangeCount === 0) return;
        const range = sel.getRangeAt(0);
        if (state.editor.contains(range.commonAncestorContainer)) {
            state.savedRange = range.cloneRange();
        }
    }

    function getActiveRteRange(state) {
        if (!state || !state.editor || typeof window.getSelection !== 'function') return null;
        const sel = window.getSelection();
        if (sel && sel.rangeCount > 0) {
            const current = sel.getRangeAt(0);
            if (state.editor.contains(current.commonAncestorContainer)) return current;
        }
        if (state.savedRange && state.editor.contains(state.savedRange.commonAncestorContainer)) {
            if (sel) {
                sel.removeAllRanges();
                sel.addRange(state.savedRange);
            }
            return state.savedRange;
        }
        if (typeof document.createRange !== 'function') return null;
        const fallback = document.createRange();
        fallback.selectNodeContents(state.editor);
        fallback.collapse(false);
        if (sel) {
            sel.removeAllRanges();
            sel.addRange(fallback);
        }
        state.savedRange = fallback;
        return fallback;
    }

    function updateRteToolbarStates(state) {
        if (!state || !state.editor || state.isReadOnly) return;
        const sel = typeof window.getSelection === 'function' ? window.getSelection() : null;
        const inEditor = Boolean(sel && sel.rangeCount > 0 && state.editor.contains(sel.getRangeAt(0).commonAncestorContainer));
        state.formatButtons.forEach(btn => {
            const cmd = RTE_FORMAT_COMMANDS[btn.dataset.lmsRteFormat];
            let active = false;
            if (inEditor && cmd && typeof document.queryCommandState === 'function') {
                try { active = Boolean(document.queryCommandState(cmd)); } catch (_) { active = false; }
            }
            btn.classList.toggle('is-active', active);
            btn.setAttribute('aria-pressed', active ? 'true' : 'false');
        });
    }

    function getRteCaretOffset(state) {
        if (!state || !state.editor || typeof document.createRange !== 'function') return null;
        const sel = typeof window.getSelection === 'function' ? window.getSelection() : null;
        let range = null;
        if (sel && sel.rangeCount > 0 && state.editor.contains(sel.getRangeAt(0).commonAncestorContainer)) {
            range = sel.getRangeAt(0);
        } else if (state.savedRange && state.editor.contains(state.savedRange.commonAncestorContainer)) {
            range = state.savedRange;
        }
        if (!range) return null;
        try {
            const pre = document.createRange();
            pre.selectNodeContents(state.editor);
            pre.setEnd(range.endContainer, range.endOffset);
            return pre.toString().length;
        } catch (_) {
            return null;
        }
    }

    function restoreRteCaretOffset(state, targetOffset) {
        if (!state || !state.editor || typeof document.createRange !== 'function') return;
        const sel = typeof window.getSelection === 'function' ? window.getSelection() : null;
        if (!sel) return;
        const range = document.createRange();
        if (typeof targetOffset === 'number' && typeof document.createTreeWalker === 'function' && typeof NodeFilter !== 'undefined') {
            const walker = document.createTreeWalker(state.editor, NodeFilter.SHOW_TEXT);
            let remaining = Math.max(0, targetOffset);
            let node = walker.nextNode();
            while (node) {
                const len = node.nodeValue ? node.nodeValue.length : 0;
                if (remaining <= len) {
                    range.setStart(node, remaining);
                    range.collapse(true);
                    sel.removeAllRanges();
                    sel.addRange(range);
                    state.savedRange = range.cloneRange();
                    return;
                }
                remaining -= len;
                node = walker.nextNode();
            }
        }
        range.selectNodeContents(state.editor);
        range.collapse(false);
        sel.removeAllRanges();
        sel.addRange(range);
        state.savedRange = range.cloneRange();
    }

    function clearRteTypingTimer(state) {
        if (state && state.typingTimer != null && typeof clearTimeout === 'function') {
            clearTimeout(state.typingTimer);
            state.typingTimer = null;
        }
    }

    function updateRteHistoryButtons(state) {
        if (!state) return;
        const editable = !state.isReadOnly && state.textarea && !state.textarea.disabled;
        const hasPending = Boolean(state.textarea && state.historyIndex >= 0 && state.history[state.historyIndex] && state.textarea.value !== state.history[state.historyIndex].value);
        if (state.undoButton) state.undoButton.disabled = !editable || (state.historyIndex <= 0 && !hasPending);
        if (state.redoButton) state.redoButton.disabled = !editable || hasPending || state.historyIndex >= state.history.length - 1;
    }

    function pushRteHistorySnapshot(state, force) {
        if (!state || !state.textarea || state.isApplyingHistory) return;
        if (force) clearRteTypingTimer(state);
        const snap = {
            value: state.textarea.value,
            caret: getRteCaretOffset(state)
        };
        if (state.historyIndex >= 0 && state.history[state.historyIndex].value === snap.value) {
            state.history[state.historyIndex] = snap;
            updateRteHistoryButtons(state);
            return;
        }
        if (state.historyIndex < state.history.length - 1) {
            state.history.length = state.historyIndex + 1;
        }
        state.history.push(snap);
        if (state.history.length > RTE_MAX_HISTORY) state.history.shift();
        state.historyIndex = state.history.length - 1;
        updateRteHistoryButtons(state);
    }

    function scheduleRteTypingSnapshot(state) {
        if (!state || !state.textarea || state.isApplyingHistory) return;
        updateRteHistoryButtons(state);
        clearRteTypingTimer(state);
        if (typeof setTimeout === 'function') {
            state.typingTimer = setTimeout(() => {
                state.typingTimer = null;
                pushRteHistorySnapshot(state, false);
            }, 450);
        } else {
            pushRteHistorySnapshot(state, false);
        }
    }

    function flushRteHistoryBeforeAction(state) {
        if (!state || !state.textarea || state.isApplyingHistory) return;
        clearRteTypingTimer(state);
        if (state.historyIndex < 0 || state.history[state.historyIndex].value !== state.textarea.value) {
            pushRteHistorySnapshot(state, true);
        }
    }

    function syncRteStateToTextarea(state, notifyChange) {
        if (!state || !state.textarea || !state.editor) return;
        const nextVal = serializeVisualElement(state.editor);
        const changed = state.textarea.value !== nextVal;
        state.textarea.value = nextVal;
        updateRteEmptyState(state);
        if (notifyChange && changed) {
            window.onBlockContentChanged(state.textarea);
        }
    }

    function applyRteHistorySnapshot(state, snap) {
        if (!state || !state.textarea || !state.editor || !snap) return;
        clearRteTypingTimer(state);
        state.isApplyingHistory = true;
        try {
            state.textarea.value = snap.value;
            state.editor.innerHTML = renderRichTextToHtml(snap.value, false);
            updateRteEmptyState(state);
            if (typeof state.editor.focus === 'function') {
                state.editor.focus({ preventScroll: true });
            }
            restoreRteCaretOffset(state, snap.caret);
            saveRteSelection(state);
            updateRteToolbarStates(state);
            window.onBlockContentChanged(state.textarea);
        } finally {
            state.isApplyingHistory = false;
            updateRteHistoryButtons(state);
        }
    }

    function performRteUndo(state) {
        if (!state || state.isReadOnly || !state.textarea || state.textarea.disabled) return;
        syncRteStateToTextarea(state, false);
        if (state.historyIndex < 0) return;
        if (state.textarea.value !== state.history[state.historyIndex].value) {
            pushRteHistorySnapshot(state, true);
        } else {
            clearRteTypingTimer(state);
        }
        if (state.historyIndex <= 0) {
            updateRteHistoryButtons(state);
            return;
        }
        state.historyIndex -= 1;
        applyRteHistorySnapshot(state, state.history[state.historyIndex]);
    }

    function performRteRedo(state) {
        if (!state || state.isReadOnly || !state.textarea || state.textarea.disabled) return;
        syncRteStateToTextarea(state, false);
        clearRteTypingTimer(state);
        if (state.historyIndex < 0 || state.textarea.value !== state.history[state.historyIndex].value || state.historyIndex >= state.history.length - 1) {
            updateRteHistoryButtons(state);
            return;
        }
        state.historyIndex += 1;
        applyRteHistorySnapshot(state, state.history[state.historyIndex]);
    }

    function insertRtePlainText(state, text) {
        if (!state || !state.editor || state.isReadOnly) return;
        flushRteHistoryBeforeAction(state);
        state.editor.focus({ preventScroll: true });
        const range = getActiveRteRange(state);
        if (!range) return;
        range.deleteContents();
        const lines = String(text).replace(/\r\n/g, '\n').replace(/\r/g, '\n').split('\n');
        const frag = document.createDocumentFragment();
        let lastNode = null;
        lines.forEach((line, index) => {
            if (index > 0) {
                lastNode = document.createElement('br');
                frag.appendChild(lastNode);
            }
            if (line.length > 0) {
                lastNode = document.createTextNode(line);
                frag.appendChild(lastNode);
            }
        });
        range.insertNode(frag);
        if (lastNode) {
            const afterRange = document.createRange();
            afterRange.setStartAfter(lastNode);
            afterRange.collapse(true);
            const sel = window.getSelection();
            if (sel) {
                sel.removeAllRanges();
                sel.addRange(afterRange);
            }
            state.savedRange = afterRange.cloneRange();
        }
        syncRteStateToTextarea(state, true);
        pushRteHistorySnapshot(state, true);
        updateRteToolbarStates(state);
    }

    function applyRteFormat(state, type) {
        if (!state || !state.editor || state.isReadOnly) return;
        const cmd = RTE_FORMAT_COMMANDS[type];
        if (!cmd) return;
        flushRteHistoryBeforeAction(state);
        state.editor.focus({ preventScroll: true });
        getActiveRteRange(state);
        if (typeof document.execCommand === 'function') {
            document.execCommand(cmd, false, null);
        }
        saveRteSelection(state);
        syncRteStateToTextarea(state, true);
        pushRteHistorySnapshot(state, true);
        updateRteToolbarStates(state);
    }

    function applyRteFontSize(state, size) {
        if (!state || !state.editor || state.isReadOnly || !size) return;
        const clean = Number.parseInt(size, 10);
        if (!Number.isInteger(clean) || clean < RTE_MIN_FONT_SIZE || clean > RTE_MAX_FONT_SIZE) return;
        flushRteHistoryBeforeAction(state);
        state.editor.focus({ preventScroll: true });
        const range = getActiveRteRange(state);
        if (!range) return;

        const unwrapNestedSizes = root => {
            root.querySelectorAll('[data-lms-font-size]').forEach(span => {
                while (span.firstChild) span.parentNode.insertBefore(span.firstChild, span);
                span.remove();
            });
        };

        const createSizeSpan = () => {
            const span = document.createElement('span');
            span.className = 'lms-text-size';
            span.dataset.lmsFontSize = String(clean);
            span.style.fontSize = clean + 'px';
            return span;
        };

        if (range.collapsed) {
            const span = createSizeSpan();
            const zwsp = document.createTextNode('\u200B');
            span.appendChild(zwsp);
            range.insertNode(span);
            const next = document.createRange();
            next.setStart(zwsp, 1);
            next.collapse(true);
            const sel = window.getSelection();
            if (sel) {
                sel.removeAllRanges();
                sel.addRange(next);
            }
            state.savedRange = next.cloneRange();
            syncRteStateToTextarea(state, true);
            pushRteHistorySnapshot(state, true);
            return;
        }

        const fragment = range.extractContents();
        unwrapNestedSizes(fragment);

        const wrapBlock = container => {
            const hasBlock = Array.from(container.childNodes).some(
                n => n.nodeType === 1 && /^(div|p|li|ul|ol)$/i.test(n.tagName || '')
            );
            if (!hasBlock) {
                const span = createSizeSpan();
                span.appendChild(container);
                return span;
            }
            Array.from(container.childNodes).forEach(child => {
                if (child.nodeType === 1 && /^(div|p|li)$/i.test(child.tagName || '')) {
                    const span = createSizeSpan();
                    while (child.firstChild) span.appendChild(child.firstChild);
                    if (!span.childNodes.length) return;
                    child.appendChild(span);
                } else if (child.nodeType === 3 && child.nodeValue && child.nodeValue.trim()) {
                    const span = createSizeSpan();
                    span.textContent = child.nodeValue;
                    child.replaceWith(span);
                }
            });
            return container;
        };

        const wrapped = wrapBlock(fragment);
        const firstInserted = wrapped.firstChild;
        const lastInserted = wrapped.lastChild;
        range.insertNode(wrapped);
        if (firstInserted && lastInserted) {
            const next = document.createRange();
            next.setStartBefore(firstInserted);
            next.setEndAfter(lastInserted);
            const sel = window.getSelection();
            if (sel) {
                sel.removeAllRanges();
                sel.addRange(next);
            }
            state.savedRange = next.cloneRange();
        }
        syncRteStateToTextarea(state, true);
        pushRteHistorySnapshot(state, true);
    }

    function initRichTextBlock(wrap) {
        if (!wrap || rteStates.has(wrap)) return;
        const textarea = wrap.querySelector('textarea.block-content-input');
        const editor = wrap.querySelector('[data-lms-rte-editor]');
        if (!textarea || !editor) return;

        const isReadOnly = Boolean(cfg().isReadOnly) || textarea.disabled || wrap.classList.contains('is-readonly');
        const state = {
            wrap,
            textarea,
            editor,
            toolbar: wrap.querySelector('.lms-rte-toolbar'),
            formatButtons: Array.from(wrap.querySelectorAll('[data-lms-rte-format]')),
            sizeSelect: wrap.querySelector('[data-lms-rte-size]'),
            undoButton: wrap.querySelector('[data-lms-rte-history="undo"]'),
            redoButton: wrap.querySelector('[data-lms-rte-history="redo"]'),
            savedRange: null,
            history: [],
            historyIndex: -1,
            typingTimer: null,
            isApplyingHistory: false,
            isReadOnly
        };

        rteStates.set(wrap, state);

        textarea.classList.add('is-visual-hidden');
        editor.hidden = false;
        editor.setAttribute('contenteditable', isReadOnly ? 'false' : 'true');
        editor.classList.toggle('is-readonly', isReadOnly);

        if (wrap.hasAttribute('data-rte-initialized')) {
            // Cloned via duplicateModule(): preserve edited visual content into cloned textarea
            textarea.value = serializeVisualElement(editor);
        } else {
            editor.innerHTML = renderRichTextToHtml(textarea.value, false);
            wrap.setAttribute('data-rte-initialized', '1');
        }
        updateRteEmptyState(state);

        state.history = [{ value: textarea.value, caret: null }];
        state.historyIndex = 0;
        updateRteHistoryButtons(state);

        if (isReadOnly) return;

        editor.addEventListener('input', () => {
            saveRteSelection(state);
            syncRteStateToTextarea(state, true);
            scheduleRteTypingSnapshot(state);
            updateRteToolbarStates(state);
        });

        editor.addEventListener('keydown', event => {
            if (state.isReadOnly) return;
            if ((event.ctrlKey || event.metaKey) && !event.altKey) {
                const key = String(event.key || '').toLowerCase();
                if (key === 'z' && !event.shiftKey) {
                    event.preventDefault();
                    performRteUndo(state);
                    return;
                }
                if ((key === 'y' && !event.shiftKey) || (key === 'z' && event.shiftKey)) {
                    event.preventDefault();
                    performRteRedo(state);
                    return;
                }
                if (key === 'b' && !event.shiftKey) {
                    event.preventDefault();
                    applyRteFormat(state, 'bold');
                    return;
                }
                if (key === 'i' && !event.shiftKey) {
                    event.preventDefault();
                    applyRteFormat(state, 'italic');
                    return;
                }
                if (key === 'u' && !event.shiftKey) {
                    event.preventDefault();
                    applyRteFormat(state, 'underline');
                    return;
                }
            }
            if (event.key === 'Enter' && !event.ctrlKey && !event.metaKey && !event.altKey) {
                syncRteStateToTextarea(state, false);
                flushRteHistoryBeforeAction(state);
            }
        });

        editor.addEventListener('blur', () => {
            syncRteStateToTextarea(state, true);
            pushRteHistorySnapshot(state, true);
        });

        editor.addEventListener('keyup', () => {
            saveRteSelection(state);
            updateRteToolbarStates(state);
        });

        editor.addEventListener('mouseup', () => {
            saveRteSelection(state);
            updateRteToolbarStates(state);
        });

        editor.addEventListener('paste', event => {
            event.preventDefault();
            const text = (event.clipboardData || window.clipboardData)?.getData('text/plain') || '';
            if (text) insertRtePlainText(state, text);
        });

        state.formatButtons.forEach(btn => {
            btn.addEventListener('mousedown', event => {
                event.preventDefault();
                saveRteSelection(state);
            });
            btn.addEventListener('click', () => {
                applyRteFormat(state, btn.dataset.lmsRteFormat);
            });
        });

        if (state.undoButton) {
            state.undoButton.addEventListener('mousedown', event => {
                event.preventDefault();
            });
            state.undoButton.addEventListener('click', () => performRteUndo(state));
        }

        if (state.redoButton) {
            state.redoButton.addEventListener('mousedown', event => {
                event.preventDefault();
            });
            state.redoButton.addEventListener('click', () => performRteRedo(state));
        }

        if (state.sizeSelect) {
            state.sizeSelect.addEventListener('mousedown', () => {
                saveRteSelection(state);
            });
            state.sizeSelect.addEventListener('focus', () => {
                saveRteSelection(state);
            });
            state.sizeSelect.addEventListener('change', () => {
                const size = state.sizeSelect.value;
                state.sizeSelect.value = '';
                if (size) {
                    applyRteFontSize(state, size);
                }
            });
        }
    }

    function initRichTextBlocks(root) {
        const scope = root && typeof root.querySelectorAll === 'function' ? root : document;
        if (!scope || typeof scope.querySelectorAll !== 'function') return;
        scope.querySelectorAll('[data-lms-rte]').forEach(initRichTextBlock);
    }

    function syncAllRichTextBlocks(root) {
        const scope = root && typeof root.querySelectorAll === 'function' ? root : document;
        if (!scope || typeof scope.querySelectorAll !== 'function') return;
        scope.querySelectorAll('[data-lms-rte]').forEach(wrap => {
            const state = rteStates.get(wrap);
            if (state) {
                syncRteStateToTextarea(state, false);
            }
        });
    }

    if (typeof document !== 'undefined' && typeof document.addEventListener === 'function' && !window.__lmsRteGlobalListenersBound) {
        window.__lmsRteGlobalListenersBound = true;
        document.addEventListener('selectionchange', () => {
            if (typeof window.getSelection !== 'function') return;
            const sel = window.getSelection();
            const anchor = sel && sel.rangeCount > 0 ? sel.getRangeAt(0).commonAncestorContainer : null;
            const activeWrap = anchor && anchor.nodeType === 1
                ? anchor.closest('[data-lms-rte]')
                : (anchor && anchor.parentElement ? anchor.parentElement.closest('[data-lms-rte]') : null);

            document.querySelectorAll('[data-lms-rte]').forEach(wrap => {
                const state = rteStates.get(wrap);
                if (!state) return;
                if (wrap === activeWrap) {
                    saveRteSelection(state);
                }
                updateRteToolbarStates(state);
            });
        });

        document.addEventListener('submit', event => {
            const form = event.target;
            if (form && form.matches && form.matches('form.course-edit-form')) {
                syncAllRichTextBlocks(form);
            }
        }, true);
    }

    window.initRichTextBlocks = initRichTextBlocks;
    window.syncAllRichTextBlocks = syncAllRichTextBlocks;
    window.lmsRichText = {
        renderToVisualHtml: text => renderRichTextToHtml(text, false),
        renderToPreviewHtml: text => renderRichTextToHtml(text, true),
        serializeVisualElement,
        initRichTextBlocks,
        syncAllRichTextBlocks
    };

    function createBlockElement(mi, bi, blockType) {
        const normalized = String(blockType || 'Text').trim();
        const lower = normalized.toLowerCase();
        const uiKind = (lower === 'video' || lower === 'pdf' || lower === 'ppt' || lower === 'image') ? lower : 'text';

        const pillLabelMap = {
            text: tr('Text Block'),
            video: tr('Video Block'),
            pdf: tr('PDF Block'),
            ppt: tr('Slide Block'),
            image: tr('Image Block')
        };

        const div = document.createElement('div');
        div.className = 'lms-block-item';
        div.setAttribute('data-block', '');
        div.setAttribute('data-block-type', uiKind);
        div.setAttribute('data-index', String(bi));

        let bodyHtml = '';
        if (uiKind === 'text') {
            bodyHtml = buildRichTextBlockHtml(mi, bi, Boolean(cfg().isReadOnly));
        } else if (uiKind === 'video') {
            bodyHtml = `
                <input type="url" name="Input.Modules[${mi}].Blocks[${bi}].Content" value="" class="lms-input block-content-input" placeholder="${tr('https://www.youtube.com/watch?v=... or Vimeo / MP4 URL')}" oninput="onBlockContentChanged(this)" />
                <small class="lms-help-text lms-d-block">${tr('Supports YouTube, Vimeo, or direct https .mp4 / .webm / .mov URLs.')}</small>
            `;
        } else {
            const acceptMap = {
                pdf: '.pdf,application/pdf',
                ppt: '.pdf,.ppt,.pptx,application/pdf,application/vnd.ms-powerpoint,application/vnd.openxmlformats-officedocument.presentationml.presentation',
                image: '.png,.jpg,.jpeg,.webp,.gif,image/*'
            };
            const typeTitleMap = {
                pdf: tr('PDF Document'),
                ppt: tr('Slide Deck'),
                image: tr('Image File')
            };
            const openLabelMap = {
                pdf: tr('Open PDF'),
                ppt: tr('Open Slides'),
                image: tr('View Image')
            };
            const dropTitleMap = {
                pdf: tr('Click or drag & drop PDF file'),
                ppt: tr('Click or drag & drop slide file'),
                image: tr('Click or drag & drop image file')
            };
            const dropHintMap = {
                pdf: tr('PDF only · Max 20 MB'),
                ppt: tr('PDF, PPT, or PPTX · Max 25 MB'),
                image: tr('PNG, JPG, WEBP, or GIF · Max 10 MB')
            };

            const cardVisual = uiKind === 'image'
                ? '<img class="lms-block-img-thumb lms-hidden" src="" alt="" />'
                : '<span class="lms-file-card-icon" aria-hidden="true"><svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/></svg></span>';

            bodyHtml = `
                <input type="hidden" name="Input.Modules[${mi}].Blocks[${bi}].Content" value="" class="block-content-input" />
                <input type="file" accept="${acceptMap[uiKind]}" class="lms-sr-only block-file-input" onchange="handleBlockFileInput(this)" />
                <div class="lms-file-card lms-hidden">
                    <div class="lms-file-card-info">
                        ${cardVisual}
                        <div>
                            <div class="lms-file-card-name"></div>
                            <div class="lms-file-card-meta">${typeTitleMap[uiKind]}</div>
                        </div>
                    </div>
                    <div class="lms-file-card-actions">
                        <a href="#" target="_blank" rel="noopener noreferrer" class="dashboard-button secondary sm block-file-link lms-hidden">${openLabelMap[uiKind]}</a>
                        <button type="button" class="dashboard-button secondary sm" onclick="triggerBlockFilePicker(this)">${tr('Replace')}</button>
                        <button type="button" class="lms-icon-btn danger" onclick="clearBlockFile(this)" title="${tr('Remove file')}" aria-label="${tr('Remove file')}">
                            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/></svg>
                        </button>
                    </div>
                </div>
                <div class="lms-file-dropzone"
                     role="button"
                     tabindex="0"
                     onclick="triggerBlockFilePicker(this)"
                     onkeydown="if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); triggerBlockFilePicker(this); }"
                     ondragover="handleDropzoneDragOver(event, this)"
                     ondragleave="handleDropzoneDragLeave(event, this)"
                     ondrop="handleDropzoneDrop(event, this)">
                    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="17 8 12 3 7 8"/><line x1="12" y1="3" x2="12" y2="15"/></svg>
                    <strong>${dropTitleMap[uiKind]}</strong>
                    <span>${dropHintMap[uiKind]}</span>
                </div>
                <div class="lms-file-status lms-hidden" role="status"></div>
            `;
        }

        div.innerHTML = `
            <div class="lms-block-head">
                <span class="lms-block-type-pill is-${uiKind}">
                    ${blockIconSvg(uiKind)}
                    <span>${pillLabelMap[uiKind]}</span>
                </span>
                <div class="lms-block-head-actions">
                    <button type="button" class="lms-icon-btn block-move-up-btn" onclick="moveBlockUp(this)" title="${tr('Move block up')}" aria-label="${tr('Move block up')}">
                        <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><polyline points="18 15 12 9 6 15"/></svg>
                    </button>
                    <button type="button" class="lms-icon-btn block-move-down-btn" onclick="moveBlockDown(this)" title="${tr('Move block down')}" aria-label="${tr('Move block down')}">
                        <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><polyline points="6 9 12 15 18 9"/></svg>
                    </button>
                    <button type="button" class="lms-icon-btn danger block-remove-btn" onclick="removeBlock(this)" title="${tr('Remove block')}" aria-label="${tr('Remove block')}">
                        <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/></svg>
                    </button>
                </div>
            </div>
            <input type="hidden" name="Input.Modules[${mi}].Blocks[${bi}].Id" value="" class="block-id-input" />
            <input type="hidden" name="Input.Modules[${mi}].Blocks[${bi}].BlockType" value="${normalized}" class="block-type-input" />
            ${bodyHtml}
        `;
        return div;
    }

    window.buildModuleBlocksSectionHtml = function (mi) {
        return `
            <div class="lms-blocks-section">
                <div class="lms-blocks-section-label">
                    <span>${tr('Content Blocks')}</span>
                    <span class="lms-help-text">${tr('Combine text, video, PDF, slides, and images inside this module.')}</span>
                </div>
                <div class="lms-block-list" data-block-list></div>
                <div class="lms-block-empty" data-block-empty>
                    <strong>${tr('No content blocks added yet')}</strong>
                    <span>${tr('Add one or more blocks below to combine text, videos, PDFs, slides, and images in this module.')}</span>
                </div>
                <div class="lms-add-block-row">
                    <span class="lms-add-block-label">${tr('Add block:')}</span>
                    <button type="button" class="lms-block-chip-btn" onclick="addBlock(this, 'Text')">${blockIconSvg('text')}<span>+ ${tr('Text')}</span></button>
                    <button type="button" class="lms-block-chip-btn" onclick="addBlock(this, 'Video')">${blockIconSvg('video')}<span>+ ${tr('Video')}</span></button>
                    <button type="button" class="lms-block-chip-btn" onclick="addBlock(this, 'Pdf')">${blockIconSvg('pdf')}<span>+ ${tr('PDF')}</span></button>
                    <button type="button" class="lms-block-chip-btn" onclick="addBlock(this, 'Ppt')">${blockIconSvg('ppt')}<span>+ ${tr('Slide')}</span></button>
                    <button type="button" class="lms-block-chip-btn" onclick="addBlock(this, 'Image')">${blockIconSvg('image')}<span>+ ${tr('Image')}</span></button>
                </div>
            </div>
        `;
    };

    window.reindexModuleBlocks = function (moduleCard, moduleIdx, isReadOnly) {
        const blocks = moduleCard.querySelectorAll('[data-block-list] > [data-block]');
        const emptyState = moduleCard.querySelector('[data-block-empty]');
        if (emptyState) {
            emptyState.classList.toggle('lms-hidden', blocks.length > 0);
        }

        const countBadge = moduleCard.querySelector('.lms-module-blocks-badge');
        if (countBadge) {
            countBadge.textContent = tr('{0} blocks', blocks.length);
        }

        blocks.forEach((blockEl, bi) => {
            blockEl.setAttribute('data-index', String(bi));
            const idInput = blockEl.querySelector('.block-id-input');
            if (idInput) idInput.name = `Input.Modules[${moduleIdx}].Blocks[${bi}].Id`;

            const typeInput = blockEl.querySelector('.block-type-input');
            if (typeInput) typeInput.name = `Input.Modules[${moduleIdx}].Blocks[${bi}].BlockType`;

            const contentInput = blockEl.querySelector('.block-content-input');
            if (contentInput) contentInput.name = `Input.Modules[${moduleIdx}].Blocks[${bi}].Content`;

            const upBtn = blockEl.querySelector('.block-move-up-btn');
            if (upBtn) upBtn.disabled = Boolean(isReadOnly) || (bi === 0);

            const downBtn = blockEl.querySelector('.block-move-down-btn');
            if (downBtn) downBtn.disabled = Boolean(isReadOnly) || (bi === blocks.length - 1);
        });

        initRichTextBlocks(moduleCard);
    };

    window.addBlock = function (btn, blockType) {
        if (cfg().isReadOnly) return;
        const card = btn.closest('.lms-module-card');
        if (!card) return;
        const list = card.querySelector('[data-block-list]');
        if (!list) return;

        const mi = Number(card.getAttribute('data-index') || '0');
        const bi = list.querySelectorAll(':scope > [data-block]').length;
        const blockEl = createBlockElement(mi, bi, blockType);
        list.appendChild(blockEl);
        initRichTextBlocks(blockEl);

        if (typeof window.reindexModules === 'function') {
            window.reindexModules();
        }
        window.refreshModulePreviewIfOpen(card);
        markDirty();

        const focusTarget = blockEl.querySelector('[data-lms-rte-editor][contenteditable="true"], textarea.block-content-input, input[type="url"].block-content-input, .lms-file-dropzone');
        if (focusTarget && typeof focusTarget.focus === 'function') {
            focusTarget.focus();
        }
    };

    window.removeBlock = function (btn) {
        if (cfg().isReadOnly) return;
        const blockEl = btn.closest('[data-block]');
        const card = btn.closest('.lms-module-card');
        if (!blockEl || !card) return;

        syncAllRichTextBlocks(blockEl);
        const val = (blockEl.querySelector('.block-content-input')?.value || '').trim();
        if (val) {
            if (!window.confirm(tr('Remove this content block?'))) return;
        }
        blockEl.remove();
        if (typeof window.reindexModules === 'function') {
            window.reindexModules();
        }
        window.refreshModulePreviewIfOpen(card);
        markDirty();
    };

    window.moveBlockUp = function (btn) {
        if (cfg().isReadOnly) return;
        const blockEl = btn.closest('[data-block]');
        const card = btn.closest('.lms-module-card');
        const prev = blockEl ? blockEl.previousElementSibling : null;
        if (prev && prev.hasAttribute('data-block')) {
            blockEl.parentNode.insertBefore(blockEl, prev);
            if (typeof window.reindexModules === 'function') {
                window.reindexModules();
            }
            window.refreshModulePreviewIfOpen(card);
            markDirty();
        }
    };

    window.moveBlockDown = function (btn) {
        if (cfg().isReadOnly) return;
        const blockEl = btn.closest('[data-block]');
        const card = btn.closest('.lms-module-card');
        const next = blockEl ? blockEl.nextElementSibling : null;
        if (next && next.hasAttribute('data-block')) {
            blockEl.parentNode.insertBefore(next, blockEl);
            if (typeof window.reindexModules === 'function') {
                window.reindexModules();
            }
            window.refreshModulePreviewIfOpen(card);
            markDirty();
        }
    };

    window.triggerBlockFilePicker = function (triggerEl) {
        if (cfg().isReadOnly) return;
        const blockEl = triggerEl.closest('[data-block]');
        const input = blockEl ? blockEl.querySelector('.block-file-input') : null;
        if (input && !input.disabled) {
            input.click();
        }
    };

    window.clearBlockFile = function (btn) {
        if (cfg().isReadOnly) return;
        const blockEl = btn.closest('[data-block]');
        if (!blockEl) return;

        const contentInput = blockEl.querySelector('.block-content-input');
        const card = blockEl.querySelector('.lms-file-card');
        const dropzone = blockEl.querySelector('.lms-file-dropzone');
        const fileInput = blockEl.querySelector('.block-file-input');
        const statusEl = blockEl.querySelector('.lms-file-status');
        const thumb = blockEl.querySelector('.lms-block-img-thumb');
        const link = blockEl.querySelector('.block-file-link');

        if (contentInput) contentInput.value = '';
        if (fileInput) fileInput.value = '';
        if (thumb) { thumb.src = ''; thumb.classList.add('lms-hidden'); }
        if (link) { link.href = '#'; link.classList.add('lms-hidden'); }
        if (card) card.classList.add('lms-hidden');
        if (dropzone) dropzone.classList.remove('lms-hidden');
        if (statusEl) { statusEl.textContent = ''; statusEl.classList.add('lms-hidden'); statusEl.classList.remove('is-error'); }

        window.onBlockContentChanged(contentInput || blockEl);
    };

    window.handleBlockFileInput = function (input) {
        const file = input.files && input.files[0];
        if (!file) return;
        const blockEl = input.closest('[data-block]');
        if (!blockEl) return;
        const blockType = blockEl.querySelector('.block-type-input')?.value || 'Pdf';
        uploadBlockFile(file, blockEl, blockType, input);
    };

    window.handleDropzoneDragOver = function (e, zone) {
        if (cfg().isReadOnly) return;
        e.preventDefault();
        zone.classList.add('is-dragover');
    };

    window.handleDropzoneDragLeave = function (_e, zone) {
        zone.classList.remove('is-dragover');
    };

    window.handleDropzoneDrop = function (e, zone) {
        if (cfg().isReadOnly) return;
        e.preventDefault();
        zone.classList.remove('is-dragover');
        const file = e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files[0];
        if (!file) return;
        const blockEl = zone.closest('[data-block]');
        if (!blockEl) return;
        const blockType = blockEl.querySelector('.block-type-input')?.value || 'Pdf';
        uploadBlockFile(file, blockEl, blockType, blockEl.querySelector('.block-file-input'));
    };

    function validateClientFile(file, blockType) {
        const name = (file.name || '').toLowerCase();
        const lowerType = String(blockType || '').toLowerCase();
        if (lowerType === 'pdf') {
            if (!name.endsWith('.pdf')) return tr('Only PDF files (.pdf) are accepted for PDF blocks.');
            if (file.size > 20 * 1024 * 1024) return tr('PDF file exceeds the 20 MB size limit.');
        } else if (lowerType === 'ppt') {
            if (!(/\.(pdf|ppt|pptx)$/i.test(name))) return tr('Only PDF, PPT, or PPTX files are accepted for Slide blocks.');
            if (file.size > 25 * 1024 * 1024) return tr('Slide file exceeds the 25 MB size limit.');
        } else if (lowerType === 'image') {
            if (!(/\.(png|jpg|jpeg|webp|gif)$/i.test(name))) return tr('Only PNG, JPG, JPEG, WEBP, or GIF images are accepted.');
            if (file.size > 10 * 1024 * 1024) return tr('Image file exceeds the 10 MB size limit.');
        }
        return null;
    }

    async function uploadBlockFile(file, blockEl, blockType, fileInput) {
        const statusEl = blockEl.querySelector('.lms-file-status');
        const clientErr = validateClientFile(file, blockType);
        if (clientErr) {
            if (statusEl) {
                statusEl.textContent = clientErr;
                statusEl.classList.remove('lms-hidden');
                statusEl.classList.add('is-error');
            }
            if (fileInput) fileInput.value = '';
            return;
        }

        const uploadUrl = cfg().uploadUrl;
        if (!uploadUrl) return;

        const token = document.querySelector('form.course-edit-form input[name="__RequestVerificationToken"]')?.value || '';
        const fd = new FormData();
        fd.append('file', file);
        fd.append('blockType', blockType);
        if (token) fd.append('__RequestVerificationToken', token);

        blockEl.dataset.uploading = 'true';
        if (statusEl) {
            statusEl.textContent = tr('Uploading {0}...', file.name);
            statusEl.classList.remove('lms-hidden', 'is-error');
        }

        try {
            const response = await fetch(uploadUrl, {
                method: 'POST',
                body: fd,
                headers: { 'X-Requested-With': 'XMLHttpRequest' }
            });
            const payload = await response.json().catch(() => ({}));
            if (!response.ok || !payload.url) {
                throw new Error(payload.error || tr('File upload failed. Please check file type and size.'));
            }

            const contentInput = blockEl.querySelector('.block-content-input');
            const card = blockEl.querySelector('.lms-file-card');
            const dropzone = blockEl.querySelector('.lms-file-dropzone');
            const nameEl = blockEl.querySelector('.lms-file-card-name');
            const linkEl = blockEl.querySelector('.block-file-link');
            const thumbEl = blockEl.querySelector('.lms-block-img-thumb');

            if (contentInput) contentInput.value = payload.url;
            if (nameEl) nameEl.textContent = payload.fileName || getDisplayFileName(payload.url);
            if (linkEl) {
                linkEl.href = payload.url;
                linkEl.classList.remove('lms-hidden');
            }
            if (thumbEl) {
                thumbEl.src = payload.url;
                thumbEl.alt = payload.fileName || getDisplayFileName(payload.url);
                thumbEl.classList.remove('lms-hidden');
            }
            if (card) card.classList.remove('lms-hidden');
            if (dropzone) dropzone.classList.add('lms-hidden');
            if (statusEl) {
                statusEl.textContent = '';
                statusEl.classList.add('lms-hidden');
            }

            window.onBlockContentChanged(contentInput || blockEl);
        } catch (err) {
            if (statusEl) {
                statusEl.textContent = (err && err.message) ? err.message : tr('File upload failed. Please check file type and size.');
                statusEl.classList.remove('lms-hidden');
                statusEl.classList.add('is-error');
            }
        } finally {
            delete blockEl.dataset.uploading;
            if (fileInput) fileInput.value = '';
        }
    }

    window.onBlockContentChanged = function (elem) {
        const card = elem && elem.closest ? elem.closest('.lms-module-card') : null;
        if (card) {
            window.refreshModulePreviewIfOpen(card);
        }
        markDirty();
    };

    window.refreshModulePreviewIfOpen = function (card) {
        if (!card) return;
        const preview = card.querySelector('.lms-module-preview');
        if (!preview || preview.classList.contains('lms-hidden')) return;
        const contentBox = card.querySelector('.lms-preview-content');
        if (!contentBox) return;

        contentBox.replaceChildren();
        const blockEls = card.querySelectorAll('[data-block-list] > [data-block]');
        if (blockEls.length === 0) {
            const emptySpan = document.createElement('span');
            emptySpan.className = 'lms-help-text';
            emptySpan.textContent = tr('No content entered yet.');
            contentBox.appendChild(emptySpan);
            return;
        }

        const safeUrlRegex = /^(https:\/\/|\/uploads\/)/i;
        let hasAny = false;

        blockEls.forEach(blockEl => {
            syncAllRichTextBlocks(blockEl);
            const type = (blockEl.querySelector('.block-type-input')?.value || 'Text').trim();
            const val = (blockEl.querySelector('.block-content-input')?.value || '').trim();
            if (!val) return;
            hasAny = true;

            const itemDiv = document.createElement('div');
            itemDiv.className = 'lms-preview-block-item';
            const lower = type.toLowerCase();

            if (lower === 'video' || lower === 'pdf' || lower === 'ppt' || lower === 'image') {
                const strong = document.createElement('strong');
                strong.textContent = (lower === 'video' ? tr('Video Link:') : lower === 'pdf' ? tr('PDF Document:') : lower === 'ppt' ? tr('Slide Deck:') : tr('Image File:')) + ' ';
                itemDiv.appendChild(strong);

                if (safeUrlRegex.test(val)) {
                    if (lower === 'image') {
                        const img = document.createElement('img');
                        img.src = val;
                        img.alt = getDisplayFileName(val);
                        img.className = 'lms-block-img-thumb lms-d-block lms-mt-sm';
                        itemDiv.appendChild(img);
                    } else {
                        const a = document.createElement('a');
                        a.href = val;
                        a.target = '_blank';
                        a.rel = 'noopener noreferrer';
                        a.textContent = lower === 'video' ? val : (getDisplayFileName(val) || val);
                        itemDiv.appendChild(a);
                    }
                } else {
                    const span = document.createElement('span');
                    span.textContent = val + ' ' + tr('(not a valid link)');
                    itemDiv.appendChild(span);
                }
            } else {
                const textDiv = document.createElement('div');
                textDiv.className = 'lms-reading-text lms-reading-richtext';
                textDiv.innerHTML = renderRichTextToHtml(val, true);
                itemDiv.appendChild(textDiv);
            }

            contentBox.appendChild(itemDiv);
        });

        if (!hasAny) {
            const emptySpan = document.createElement('span');
            emptySpan.className = 'lms-help-text';
            emptySpan.textContent = tr('No content entered yet.');
            contentBox.appendChild(emptySpan);
        }
    };

    window.hasActiveBlockUploads = function () {
        return document.querySelectorAll('#modulesContainer [data-block][data-uploading="true"]').length > 0;
    };

    window.triggerThumbnailFilePicker = function () {
        if (cfg().isThumbnailReadOnly) return;
        const input = document.getElementById('thumbnailFileInput');
        if (input && !input.disabled) {
            input.click();
        }
    };

    window.clearThumbnailFile = function () {
        if (cfg().isThumbnailReadOnly) return;
        const hiddenInput = document.getElementById('inputThumbnailUrl');
        const fileInput = document.getElementById('thumbnailFileInput');
        const previewImg = document.getElementById('thumbnailPreviewImg');
        const fileNameEl = document.getElementById('thumbnailFileName');
        const viewLink = document.getElementById('thumbnailViewLink');
        const card = document.getElementById('thumbnailFileCard');
        const dropzone = document.getElementById('thumbnailDropzone');
        const statusEl = document.getElementById('thumbnailUploadStatus');

        if (hiddenInput) hiddenInput.value = '';
        if (fileInput) fileInput.value = '';
        if (previewImg) {
            previewImg.src = '';
            previewImg.classList.add('lms-hidden');
        }
        if (fileNameEl) fileNameEl.textContent = '';
        if (viewLink) {
            viewLink.href = '#';
            viewLink.classList.add('lms-hidden');
        }
        if (card) card.classList.add('lms-hidden');
        if (dropzone) dropzone.classList.remove('lms-hidden');
        if (statusEl) {
            statusEl.textContent = '';
            statusEl.classList.add('lms-hidden');
            statusEl.classList.remove('is-error');
        }

        markDirty();
    };

    window.handleThumbnailFileInput = function (input) {
        const file = input && input.files && input.files[0];
        if (!file) return;
        uploadThumbnailFile(file, input);
    };

    window.handleThumbnailDragOver = function (e, zone) {
        if (cfg().isThumbnailReadOnly) return;
        e.preventDefault();
        zone.classList.add('is-dragover');
    };

    window.handleThumbnailDragLeave = function (_e, zone) {
        zone.classList.remove('is-dragover');
    };

    window.handleThumbnailDrop = function (e, zone) {
        if (cfg().isThumbnailReadOnly) return;
        e.preventDefault();
        zone.classList.remove('is-dragover');
        const file = e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files[0];
        if (!file) return;
        uploadThumbnailFile(file, document.getElementById('thumbnailFileInput'));
    };

    async function uploadThumbnailFile(file, fileInput) {
        const statusEl = document.getElementById('thumbnailUploadStatus');
        const clientErr = validateClientFile(file, 'image');
        if (clientErr) {
            if (statusEl) {
                statusEl.textContent = clientErr;
                statusEl.classList.remove('lms-hidden');
                statusEl.classList.add('is-error');
            }
            if (fileInput) fileInput.value = '';
            return;
        }

        const uploadUrl = cfg().uploadUrl;
        if (!uploadUrl) return;

        const container = document.querySelector('[data-thumbnail-upload]');
        const token = document.querySelector('form.course-edit-form input[name="__RequestVerificationToken"]')?.value || '';
        const fd = new FormData();
        fd.append('file', file);
        fd.append('blockType', 'Thumbnail');
        if (token) fd.append('__RequestVerificationToken', token);

        if (container) container.dataset.uploading = 'true';
        if (statusEl) {
            statusEl.textContent = tr('Uploading {0}...', file.name);
            statusEl.classList.remove('lms-hidden', 'is-error');
        }

        try {
            const response = await fetch(uploadUrl, {
                method: 'POST',
                body: fd,
                headers: { 'X-Requested-With': 'XMLHttpRequest' }
            });
            const payload = await response.json().catch(() => ({}));
            if (!response.ok || !payload.url) {
                throw new Error(payload.error || tr('File upload failed. Please check file type and size.'));
            }

            const hiddenInput = document.getElementById('inputThumbnailUrl');
            const previewImg = document.getElementById('thumbnailPreviewImg');
            const fileNameEl = document.getElementById('thumbnailFileName');
            const viewLink = document.getElementById('thumbnailViewLink');
            const card = document.getElementById('thumbnailFileCard');
            const dropzone = document.getElementById('thumbnailDropzone');

            if (hiddenInput) hiddenInput.value = payload.url;
            if (previewImg) {
                previewImg.src = payload.url;
                previewImg.alt = payload.fileName || getDisplayFileName(payload.url);
                previewImg.classList.remove('lms-hidden');
            }
            if (fileNameEl) {
                fileNameEl.textContent = payload.fileName || getDisplayFileName(payload.url);
            }
            if (viewLink) {
                viewLink.href = payload.url;
                viewLink.classList.remove('lms-hidden');
            }
            if (card) card.classList.remove('lms-hidden');
            if (dropzone) dropzone.classList.add('lms-hidden');
            if (statusEl) {
                statusEl.textContent = '';
                statusEl.classList.add('lms-hidden');
            }

            markDirty();
        } catch (err) {
            if (statusEl) {
                statusEl.textContent = (err && err.message) ? err.message : tr('File upload failed. Please check file type and size.');
                statusEl.classList.remove('lms-hidden');
                statusEl.classList.add('is-error');
            }
        } finally {
            if (container) delete container.dataset.uploading;
            if (fileInput) fileInput.value = '';
        }
    }

    window.hasActiveThumbnailUpload = function () {
        return document.querySelectorAll('[data-thumbnail-upload][data-uploading="true"]').length > 0;
    };

    if (typeof document !== 'undefined') {
        if (document.readyState === 'loading' && typeof document.addEventListener === 'function') {
            document.addEventListener('DOMContentLoaded', () => initRichTextBlocks(document));
        } else {
            initRichTextBlocks(document);
        }
    }
})();
