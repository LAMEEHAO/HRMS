(() => {
    const body = document.getElementById('email-template-body');
    const visual = document.getElementById('email-template-visual-editor');
    const form = document.getElementById('email-template-editor');
    const gallery = document.getElementById('email-image-gallery');
    const galleryList = document.getElementById('email-image-gallery-list');
    const imageInput = document.getElementById('email-image-input');
    const imageStatus = document.getElementById('email-image-status');
    const fontSizeSelect = document.getElementById('email-font-size');
    const formatButtons = Array.from(document.querySelectorAll('[data-email-format]'));
    const undoButton = document.querySelector('[data-email-history="undo"]');
    const redoButton = document.querySelector('[data-email-history="redo"]');
    const testTools = document.getElementById('email-test-tools');
    const testStatus = document.getElementById('email-test-status');
    const testButton = form?.querySelector?.('button[name="operation"][value="test"]') || null;
    const csrfToken = () => document.querySelector('#email-template-editor input[name="__RequestVerificationToken"]')?.value || '';
    const isVisualActive = Boolean(body && visual);
    const canEdit = Boolean(visual && !body?.readOnly);
    const canModifyBody = () => Boolean(body && !body.readOnly);
    const MAX_HISTORY = 100;
    let savedRange = null;
    let history = [];
    let historyIndex = -1;
    let typingTimer = null;
    let isApplyingHistory = false;

    function imageSrcUrl(id) {
        const base = visual?.dataset.imageBaseUrl || '';
        if (!base || !id) return '';
        return base + (base.includes('?') ? '&' : '?') + 'id=' + encodeURIComponent(id);
    }

    function buildImageToken(id, width) {
        const cleanId = id?.startsWith('[[img:') ? id.slice(6, 38) : id;
        if (!cleanId) return '';
        const parsed = Number.parseInt(width, 10);
        return Number.isInteger(parsed) && parsed >= 40 && parsed <= 600
            ? '[[img:' + cleanId + ':' + parsed + ']]'
            : '[[img:' + cleanId + ']]';
    }

    function normalizeWidth(raw) {
        if (raw === '' || raw == null) return '';
        const parsed = Number.parseInt(String(raw).trim(), 10);
        return Number.isInteger(parsed) && parsed >= 40 && parsed <= 600 ? String(parsed) : '';
    }

    function cardWidth(card) {
        const input = card?.querySelector('.email-image-width-input');
        return input ? normalizeWidth(input.value) : '';
    }

    function escapeHtml(text) {
        return text
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;');
    }

    function renderLineToVisualHtml(rawLine) {
        let html = escapeHtml(rawLine);
        html = html.replace(/\*\*\*([^*\n]+)\*\*\*/g, '<strong><em>$1</em></strong>');
        html = html.replace(/\*\*([^*\n]+)\*\*/g, '<strong>$1</strong>');
        html = html.replace(/(^|[^*])\*([^*\n]+)\*(?!\*)/g, '$1<em>$2</em>');
        html = html.replace(/__([^_\n]+)__/g, '<u>$1</u>');
        html = html.replace(/~~([^~\n]+)~~/g, '<s>$1</s>');
        html = html.replace(/\[size:([0-9]+)\]([^\n]*?)\[\/size\]/gi, (_, sz, txt) => {
            const clean = Number.parseInt(sz, 10);
            if (!Number.isInteger(clean) || clean < 10 || clean > 36) return txt;
            return '<span data-email-font-size="' + clean + '" style="font-size:' + clean + 'px">' + txt + '</span>';
        });
        html = html.replace(/\[\[img:([a-f0-9]{32})(?::([0-9]+))?\]\]/g, (_, id, w) => {
            const cleanW = normalizeWidth(w);
            const widthStyle = cleanW ? 'width:' + cleanW + 'px;' : '';
            const widthAttr = cleanW ? ' width="' + cleanW + '"' : '';
            const src = imageSrcUrl(id);
            return '<img class="email-visual-inline-image" data-email-inline-id="' + id + '"' + (cleanW ? ' data-email-inline-width="' + cleanW + '"' : '') + widthAttr + ' src="' + src + '" alt="" style="' + widthStyle + 'max-width:100%;height:auto">';
        });
        return html || '<br>';
    }

    function renderTemplateToVisual(text) {
        if (!visual) return;
        const lines = (text || '').replace(/\r/g, '').split('\n');
        const out = [];
        let inList = false;
        lines.forEach(raw => {
            const isBullet = raw.startsWith('- ');
            if (isBullet && !inList) {
                out.push('<ul>');
                inList = true;
            } else if (!isBullet && inList) {
                out.push('</ul>');
                inList = false;
            }
            if (isBullet) {
                out.push('<li>' + renderLineToVisualHtml(raw.slice(2)) + '</li>');
            } else {
                out.push('<div>' + renderLineToVisualHtml(raw) + '</div>');
            }
        });
        if (inList) out.push('</ul>');
        visual.innerHTML = out.join('') || '<div><br></div>';
    }

    function wrapWithTokenPreservingEdges(content, prefix, suffix) {
        if (!content || !content.trim()) return content;
        const lines = content.split('\n');
        return lines.map(line => {
            if (!line || !line.trim()) return line;
            const plain = line.replace(/\[\/?size(?::\d+)?\]/gi, '').replace(/^[*_~\s]+|[*_~\s]+$/g, '');
            if (plain === '{{ActionLink}}' || plain === '{{MeetingLink}}' || plain === 'Meeting: {{MeetingLink}}' || /^\[\[img:[a-f0-9]{32}(?::\d+)?\]\]$/.test(plain)) {
                return plain;
            }
            const match = /^(\s*)([\s\S]*?)(\s*)$/.exec(line);
            if (!match) return line;
            return match[1] + prefix + match[2] + suffix + match[3];
        }).join('\n');
    }

    function serializeInlineNode(node) {
        if (node.nodeType === Node.TEXT_NODE) {
            return node.nodeValue.replace(/\u200B/g, '').replace(/\u00A0/g, ' ');
        }
        if (node.nodeType !== Node.ELEMENT_NODE) return '';

        const tag = node.tagName.toLowerCase();
        if (tag === 'br') return '\n';
        if (tag === 'img') {
            const id = node.dataset.emailInlineId;
            if (!id) return '';
            return buildImageToken(id, node.dataset.emailInlineWidth || '');
        }

        let inner = '';
        node.childNodes.forEach(child => {
            const isBlockChild = child.nodeType === Node.ELEMENT_NODE && /^(div|p|li|ul|ol)$/i.test(child.tagName);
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
        const fontWeight = style.fontWeight || '';
        const textDeco = (style.textDecorationLine || style.textDecoration || '').toLowerCase();
        const isBold = tag === 'b' || tag === 'strong' || fontWeight === 'bold' || Number.parseInt(fontWeight, 10) >= 600;
        const isItalic = tag === 'i' || tag === 'em' || (style.fontStyle || '').toLowerCase() === 'italic';
        const isUnderline = tag === 'u' || textDeco.includes('underline');
        const isStrike = tag === 's' || tag === 'strike' || tag === 'del' || textDeco.includes('line-through');

        const sizePx = node.dataset.emailFontSize || '';

        if (isItalic) result = wrapWithTokenPreservingEdges(result, '*', '*');
        if (isBold) result = wrapWithTokenPreservingEdges(result, '**', '**');
        if (isUnderline) result = wrapWithTokenPreservingEdges(result, '__', '__');
        if (isStrike) result = wrapWithTokenPreservingEdges(result, '~~', '~~');
        if (sizePx && Number.parseInt(sizePx, 10) >= 10 && Number.parseInt(sizePx, 10) <= 36) {
            result = wrapWithTokenPreservingEdges(result, '[size:' + Number.parseInt(sizePx, 10) + ']', '[/size]');
        }
        return result;
    }

    function serializeVisualToTemplate() {
        if (!visual) return '';
        const lines = [];
        let inlineRun = '';

        const flushInlineRun = () => {
            if (!inlineRun) return;
            lines.push(...inlineRun.split('\n'));
            inlineRun = '';
        };

        visual.childNodes.forEach(node => {
            if (node.nodeType === Node.ELEMENT_NODE) {
                const tag = node.tagName.toLowerCase();
                if (tag === 'ul' || tag === 'ol') {
                    flushInlineRun();
                    Array.from(node.children).forEach(li => {
                        if (li.tagName.toLowerCase() === 'li') {
                            const txt = serializeInlineNode(li).replace(/\n+$/, '');
                            lines.push('- ' + txt);
                        }
                    });
                    return;
                }
                if (tag === 'div' || tag === 'p') {
                    flushInlineRun();
                    if (node.childNodes.length === 1 && node.firstChild.nodeName === 'BR') {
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

        return lines.join('\n').replace(/\u200B/g, '').replace(/\u00A0/g, ' ');
    }

    function syncVisualToBody() {
        if (!body || !visual) return;
        const text = serializeVisualToTemplate();
        if (text.length <= 20000) body.value = text;
        body.dispatchEvent(new Event('input', { bubbles: true }));
    }

    function saveSelectionIfInsideVisual() {
        if (!visual) return;
        const sel = window.getSelection();
        if (!sel || sel.rangeCount === 0) return;
        const range = sel.getRangeAt(0);
        if (visual.contains(range.commonAncestorContainer)) {
            savedRange = range.cloneRange();
        }
    }

    function getActiveVisualRange() {
        if (!visual) return null;
        const sel = window.getSelection();
        if (sel && sel.rangeCount > 0) {
            const current = sel.getRangeAt(0);
            if (visual.contains(current.commonAncestorContainer)) return current;
        }
        if (savedRange && visual.contains(savedRange.commonAncestorContainer)) {
            const selObj = window.getSelection();
            selObj?.removeAllRanges();
            selObj?.addRange(savedRange);
            return savedRange;
        }
        const fallback = document.createRange();
        fallback.selectNodeContents(visual);
        fallback.collapse(false);
        const selObj = window.getSelection();
        selObj?.removeAllRanges();
        selObj?.addRange(fallback);
        savedRange = fallback;
        return fallback;
    }

    function updateToolbarStates() {
        if (!visual || !canEdit) return;
        const sel = window.getSelection();
        const inVisual = Boolean(sel && sel.rangeCount > 0 && visual.contains(sel.getRangeAt(0).commonAncestorContainer));
        formatButtons.forEach(btn => {
            const cmd = ({ bold: 'bold', italic: 'italic', underline: 'underline', strike: 'strikeThrough', bullet: 'insertUnorderedList' })[btn.dataset.emailFormat];
            let active = false;
            if (inVisual && cmd) {
                try { active = document.queryCommandState(cmd); } catch { active = false; }
            }
            btn.classList.toggle('is-active', Boolean(active));
        });
    }

    function getVisualCaretOffset() {
        if (!visual || typeof document.createRange !== 'function') return null;
        const sel = window.getSelection?.();
        let range = null;
        if (sel && sel.rangeCount > 0 && visual.contains(sel.getRangeAt(0).commonAncestorContainer)) {
            range = sel.getRangeAt(0);
        } else if (savedRange && visual.contains(savedRange.commonAncestorContainer)) {
            range = savedRange;
        }
        if (!range) return null;
        try {
            const pre = document.createRange();
            pre.selectNodeContents(visual);
            pre.setEnd(range.endContainer, range.endOffset);
            return pre.toString().length;
        } catch {
            return null;
        }
    }

    function restoreVisualCaretOffset(targetOffset) {
        if (!visual || typeof document.createRange !== 'function') return;
        const sel = window.getSelection?.();
        if (!sel) return;
        const range = document.createRange();
        if (typeof targetOffset === 'number' && typeof document.createTreeWalker === 'function' && typeof NodeFilter !== 'undefined') {
            const walker = document.createTreeWalker(visual, NodeFilter.SHOW_TEXT);
            let remaining = Math.max(0, targetOffset);
            let node = walker.nextNode();
            while (node) {
                const len = node.nodeValue ? node.nodeValue.length : 0;
                if (remaining <= len) {
                    range.setStart(node, remaining);
                    range.collapse(true);
                    sel.removeAllRanges();
                    sel.addRange(range);
                    savedRange = range.cloneRange();
                    return;
                }
                remaining -= len;
                node = walker.nextNode();
            }
        }
        range.selectNodeContents(visual);
        range.collapse(false);
        sel.removeAllRanges();
        sel.addRange(range);
        savedRange = range.cloneRange();
    }

    function clearTypingTimer() {
        if (typingTimer != null && typeof clearTimeout === 'function') {
            clearTimeout(typingTimer);
            typingTimer = null;
        }
    }

    function captureHistorySnapshot() {
        return {
            value: body ? body.value : '',
            caret: isVisualActive ? getVisualCaretOffset() : null,
            start: !isVisualActive && body ? body.selectionStart : null,
            end: !isVisualActive && body ? body.selectionEnd : null
        };
    }

    function updateHistoryButtons() {
        const hasPending = Boolean(body && historyIndex >= 0 && history[historyIndex] && body.value !== history[historyIndex].value);
        if (undoButton) undoButton.disabled = !canModifyBody() || (historyIndex <= 0 && !hasPending);
        if (redoButton) redoButton.disabled = !canModifyBody() || hasPending || historyIndex >= history.length - 1;
    }

    function pushHistorySnapshot(force = false) {
        if (!body || isApplyingHistory) return;
        if (force) clearTypingTimer();
        const snap = captureHistorySnapshot();
        if (historyIndex >= 0 && history[historyIndex].value === snap.value) {
            history[historyIndex] = snap;
            updateHistoryButtons();
            return;
        }
        if (historyIndex < history.length - 1) history.length = historyIndex + 1;
        history.push(snap);
        if (history.length > MAX_HISTORY) history.shift();
        historyIndex = history.length - 1;
        updateHistoryButtons();
    }

    function scheduleTypingSnapshot() {
        if (!body || isApplyingHistory) return;
        updateHistoryButtons();
        clearTypingTimer();
        if (typeof setTimeout === 'function') {
            typingTimer = setTimeout(() => {
                typingTimer = null;
                pushHistorySnapshot(false);
            }, 450);
        } else {
            pushHistorySnapshot(false);
        }
    }

    function flushHistoryBeforeAction() {
        if (!body || isApplyingHistory) return;
        clearTypingTimer();
        if (historyIndex < 0 || history[historyIndex].value !== body.value) {
            pushHistorySnapshot(true);
        }
    }

    function applyHistorySnapshot(snap) {
        if (!body || !snap) return;
        clearTypingTimer();
        isApplyingHistory = true;
        try {
            body.value = snap.value;
            if (isVisualActive) {
                renderTemplateToVisual(snap.value);
                visual.focus?.({ preventScroll: true });
                restoreVisualCaretOffset(snap.caret);
                saveSelectionIfInsideVisual();
                updateToolbarStates();
                syncGallerySizesFromBody();
            } else {
                body.focus?.({ preventScroll: true });
                if (typeof snap.start === 'number' && typeof snap.end === 'number') {
                    body.setSelectionRange?.(snap.start, snap.end);
                }
            }
            body.dispatchEvent?.(new Event('input', { bubbles: true }));
        } finally {
            isApplyingHistory = false;
            updateHistoryButtons();
        }
    }

    function performUndo() {
        if (!canModifyBody() || !body) return;
        if (isVisualActive) syncVisualToBody();
        if (historyIndex < 0) return;
        if (body.value !== history[historyIndex].value) {
            pushHistorySnapshot(true);
        } else {
            clearTypingTimer();
        }
        if (historyIndex <= 0) {
            updateHistoryButtons();
            return;
        }
        historyIndex -= 1;
        applyHistorySnapshot(history[historyIndex]);
    }

    function performRedo() {
        if (!canModifyBody() || !body) return;
        if (isVisualActive) syncVisualToBody();
        clearTypingTimer();
        if (historyIndex < 0 || body.value !== history[historyIndex].value || historyIndex >= history.length - 1) {
            updateHistoryButtons();
            return;
        }
        historyIndex += 1;
        applyHistorySnapshot(history[historyIndex]);
    }

    function handleHistoryKeydown(event) {
        if (!canModifyBody() || !event) return;
        if ((event.ctrlKey || event.metaKey) && !event.altKey) {
            const key = String(event.key || '').toLowerCase();
            if (key === 'z' && !event.shiftKey) {
                event.preventDefault();
                performUndo();
                return;
            }
            if ((key === 'y' && !event.shiftKey) || (key === 'z' && event.shiftKey)) {
                event.preventDefault();
                performRedo();
                return;
            }
        }
        if (event.key === 'Enter' && !event.ctrlKey && !event.metaKey && !event.altKey) {
            if (isVisualActive) syncVisualToBody();
            flushHistoryBeforeAction();
        }
    }

    function insertTextFallback(before, after = '') {
        if (!body || body.readOnly) return;
        flushHistoryBeforeAction();
        const start = body.selectionStart, end = body.selectionEnd;
        const value = before + body.value.slice(start, end) + after;
        if (body.value.length - (end - start) + value.length > 20000) return;
        body.setRangeText(value, start, end, 'end');
        if (after && start === end) body.setSelectionRange(start + before.length, start + before.length);
        body.dispatchEvent(new Event('input', { bubbles: true }));
        pushHistorySnapshot(true);
        body.focus({ preventScroll: true });
    }

    function insertVisualText(text) {
        if (!visual || !canEdit) {
            insertTextFallback(text);
            return;
        }
        flushHistoryBeforeAction();
        visual.focus({ preventScroll: true });
        const range = getActiveVisualRange();
        if (!range) return;
        range.deleteContents();
        const lines = text.split('\n');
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
            sel?.removeAllRanges();
            sel?.addRange(afterRange);
            savedRange = afterRange.cloneRange();
        }
        syncVisualToBody();
        pushHistorySnapshot(true);
    }

    function applyVisualFontSize(size) {
        if (!visual || !canEdit || !size) return;
        flushHistoryBeforeAction();
        visual.focus({ preventScroll: true });
        const range = getActiveVisualRange();
        if (!range) return;

        const unwrapNestedSizes = root => {
            root.querySelectorAll('[data-email-font-size]').forEach(span => {
                while (span.firstChild) span.parentNode.insertBefore(span.firstChild, span);
                span.remove();
            });
        };

        if (range.collapsed) {
            const span = document.createElement('span');
            span.dataset.emailFontSize = size;
            span.style.fontSize = size + 'px';
            const zwsp = document.createTextNode('\u200B');
            span.appendChild(zwsp);
            range.insertNode(span);
            const next = document.createRange();
            next.setStart(zwsp, 1);
            next.collapse(true);
            const sel = window.getSelection();
            sel?.removeAllRanges();
            sel?.addRange(next);
            savedRange = next.cloneRange();
            syncVisualToBody();
            pushHistorySnapshot(true);
            return;
        }

        const fragment = range.extractContents();
        unwrapNestedSizes(fragment);

        const wrapBlock = container => {
            const hasBlock = Array.from(container.childNodes).some(n => n.nodeType === Node.ELEMENT_NODE && /^(div|p|li|ul|ol)$/i.test(n.tagName));
            if (!hasBlock) {
                const span = document.createElement('span');
                span.dataset.emailFontSize = size;
                span.style.fontSize = size + 'px';
                span.appendChild(container);
                return span;
            }
            Array.from(container.childNodes).forEach(child => {
                if (child.nodeType === Node.ELEMENT_NODE && /^(div|p|li)$/i.test(child.tagName)) {
                    const span = document.createElement('span');
                    span.dataset.emailFontSize = size;
                    span.style.fontSize = size + 'px';
                    while (child.firstChild) span.appendChild(child.firstChild);
                    if (!span.childNodes.length) return;
                    child.appendChild(span);
                } else if (child.nodeType === Node.TEXT_NODE && child.nodeValue.trim()) {
                    const span = document.createElement('span');
                    span.dataset.emailFontSize = size;
                    span.style.fontSize = size + 'px';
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
            sel?.removeAllRanges();
            sel?.addRange(next);
            savedRange = next.cloneRange();
        }
        syncVisualToBody();
        pushHistorySnapshot(true);
    }

    function insertImageToken(token) {
        if (!token) return;
        const match = /^\[\[img:([a-f0-9]{32})(?::([0-9]+))?\]\]$/.exec(token);
        if (!isVisualActive || !match) {
            if (!body || body.readOnly) return;
            const start = body.selectionStart, end = body.selectionEnd;
            const beforeChar = start > 0 ? body.value[start - 1] : '\n';
            const afterChar = end < body.value.length ? body.value[end] : '\n';
            insertTextFallback((beforeChar === '\n' ? '' : '\n') + token + (afterChar === '\n' ? '' : '\n'));
            return;
        }
        if (!canEdit) return;
        flushHistoryBeforeAction();
        visual.focus({ preventScroll: true });
        const range = getActiveVisualRange();
        if (!range) return;
        range.deleteContents();
        const id = match[1];
        const width = normalizeWidth(match[2] || '');
        const block = document.createElement('div');
        const img = document.createElement('img');
        img.className = 'email-visual-inline-image';
        img.dataset.emailInlineId = id;
        if (width) {
            img.dataset.emailInlineWidth = width;
            img.width = Number.parseInt(width, 10);
        }
        img.src = imageSrcUrl(id);
        img.alt = '';
        img.style.maxWidth = '100%';
        img.style.height = 'auto';
        if (width) img.style.width = width + 'px';
        block.appendChild(img);
        range.insertNode(block);

        const nextLine = document.createElement('div');
        nextLine.appendChild(document.createElement('br'));
        block.after(nextLine);
        const afterRange = document.createRange();
        afterRange.setStart(nextLine, 0);
        afterRange.collapse(true);
        const sel = window.getSelection();
        sel?.removeAllRanges();
        sel?.addRange(afterRange);
        savedRange = afterRange.cloneRange();
        syncVisualToBody();
        pushHistorySnapshot(true);
    }

    function updateTokenInBody(id, width, immediate = true) {
        if (!id || !canModifyBody()) return;
        const cleanWidth = normalizeWidth(width);
        if (isVisualActive) {
            if (immediate) flushHistoryBeforeAction();
            let changed = false;
            visual.querySelectorAll('img[data-email-inline-id="' + id + '"]').forEach(img => {
                changed = true;
                if (cleanWidth) {
                    img.dataset.emailInlineWidth = cleanWidth;
                    img.width = Number.parseInt(cleanWidth, 10);
                    img.style.width = cleanWidth + 'px';
                } else {
                    delete img.dataset.emailInlineWidth;
                    img.removeAttribute('width');
                    img.style.width = 'auto';
                }
            });
            if (changed) {
                syncVisualToBody();
                if (immediate) pushHistorySnapshot(true);
                else scheduleTypingSnapshot();
            }
            return;
        }
        if (!body || body.readOnly) return;
        const pattern = new RegExp('\\[\\[img:' + id + '(?::[0-9]+)?\\]\\]', 'g');
        if (!pattern.test(body.value)) return;
        if (immediate) flushHistoryBeforeAction();
        const replacement = buildImageToken(id, cleanWidth);
        const pos = body.selectionStart;
        body.value = body.value.replace(pattern, replacement);
        body.setSelectionRange(Math.min(pos, body.value.length), Math.min(pos, body.value.length));
        body.dispatchEvent(new Event('input', { bubbles: true }));
        if (immediate) pushHistorySnapshot(true);
        else scheduleTypingSnapshot();
    }

    if (isVisualActive) {
        body.classList.add('is-visual-hidden');
        visual.hidden = false;
        renderTemplateToVisual(body.value);

        visual.addEventListener('input', () => {
            saveSelectionIfInsideVisual();
            syncVisualToBody();
            scheduleTypingSnapshot();
            updateToolbarStates();
        });

        visual.addEventListener('keydown', handleHistoryKeydown);

        visual.addEventListener('click', event => {
            const img = event.target.closest('img.email-visual-inline-image');
            if (!img) return;
            const range = document.createRange();
            range.selectNode(img);
            const sel = window.getSelection();
            if (sel) {
                sel.removeAllRanges();
                sel.addRange(range);
            }
            saveSelectionIfInsideVisual();
            updateToolbarStates();
        });
        visual.addEventListener('blur', () => {
            syncVisualToBody();
            pushHistorySnapshot(true);
        });
        visual.addEventListener('keyup', () => {
            saveSelectionIfInsideVisual();
            updateToolbarStates();
        });
        visual.addEventListener('mouseup', () => {
            saveSelectionIfInsideVisual();
            updateToolbarStates();
        });
        visual.addEventListener('paste', event => {
            event.preventDefault();
            const text = (event.clipboardData || window.clipboardData)?.getData('text/plain') || '';
            if (text) insertVisualText(text);
        });
        document.addEventListener('selectionchange', () => {
            saveSelectionIfInsideVisual();
            updateToolbarStates();
        });
    } else if (body) {
        body.addEventListener?.('input', () => {
            if (!isApplyingHistory) scheduleTypingSnapshot();
        });
        body.addEventListener?.('keydown', handleHistoryKeydown);
    }

    if (body) {
        history = [captureHistorySnapshot()];
        historyIndex = 0;
        updateHistoryButtons();
    }

    undoButton?.addEventListener('click', () => performUndo());
    redoButton?.addEventListener('click', () => performRedo());

    function setTestStatus(message, isError = false) {
        if (!testStatus) return;
        if (!message) {
            testStatus.hidden = true;
            testStatus.textContent = '';
            return;
        }
        testStatus.hidden = false;
        testStatus.classList.toggle('is-error', isError);
        testStatus.textContent = message;
    }

    let testSubmitPending = false;
    testButton?.addEventListener?.('click', () => {
        testSubmitPending = true;
    });
    form?.addEventListener?.('invalid', () => {
        testSubmitPending = false;
    }, true);

    form?.addEventListener?.('submit', async event => {
        if (isVisualActive) syncVisualToBody();
        const submitter = event.submitter;
        const isTestSubmit = (submitter?.name === 'operation' && submitter?.value === 'test') || (!submitter && testSubmitPending);
        testSubmitPending = false;
        if (!isTestSubmit || typeof fetch !== 'function') return;

        event.preventDefault();
        if (testTools) testTools.open = true;
        if (testButton) testButton.disabled = true;
        setTestStatus(testTools?.dataset.sendingLabel || 'Queuing test email…', false);

        const formData = new FormData(form);
        formData.set('operation', 'test');
        const url = submitter?.getAttribute?.('formaction') || testButton?.getAttribute?.('formaction') || form.getAttribute?.('action') || window.location.href;
        try {
            const response = await fetch(url, {
                method: 'POST',
                body: formData,
                headers: { 'X-Requested-With': 'XMLHttpRequest' }
            });
            const payload = await response.json().catch(() => ({}));
            if (!response.ok) {
                setTestStatus(payload.error || testTools?.dataset.errorLabel || 'Could not queue test email.', true);
                return;
            }
            setTestStatus(payload.message || '', false);
        } catch {
            setTestStatus(testTools?.dataset.errorLabel || 'Could not queue test email.', true);
        } finally {
            if (testButton) testButton.disabled = false;
        }
    });

    document.querySelectorAll('[data-email-placeholder]').forEach(button => button.addEventListener('click', () => {
        const name = button.dataset.emailPlaceholder;
        const snippet = (name.endsWith('Link') ? '\n' : '') + '{{' + name + '}}' + (name.endsWith('Link') ? '\n' : '');
        if (isVisualActive) insertVisualText(snippet);
        else insertTextFallback(snippet);
    }));

    formatButtons.forEach(button => button.addEventListener('click', () => {
        const type = button.dataset.emailFormat;
        if (isVisualActive && canEdit) {
            flushHistoryBeforeAction();
            visual.focus({ preventScroll: true });
            getActiveVisualRange();
            const cmd = ({ bold: 'bold', italic: 'italic', underline: 'underline', strike: 'strikeThrough', bullet: 'insertUnorderedList' })[type];
            if (cmd) document.execCommand(cmd, false, null);
            saveSelectionIfInsideVisual();
            syncVisualToBody();
            pushHistorySnapshot(true);
            updateToolbarStates();
            return;
        }
        switch (type) {
            case 'bold': insertTextFallback('**', '**'); break;
            case 'italic': insertTextFallback('*', '*'); break;
            case 'underline': insertTextFallback('__', '__'); break;
            case 'strike': insertTextFallback('~~', '~~'); break;
            case 'bullet': insertTextFallback('\n- '); break;
        }
    }));

    fontSizeSelect?.addEventListener('change', () => {
        const size = fontSizeSelect.value;
        fontSizeSelect.value = '';
        if (!size) return;
        if (isVisualActive && canEdit) {
            applyVisualFontSize(size);
            return;
        }
        if (!body || body.readOnly) return;
        const start = body.selectionStart, end = body.selectionEnd;
        if (start === end) {
            insertTextFallback('[size:' + size + ']', '[/size]');
            return;
        }
        flushHistoryBeforeAction();
        const raw = body.value.slice(start, end).replace(/\[\/?size(?::\d+)?\]/gi, '');
        const wrapped = raw.split('\n').map(line => (line.length > 0 ? '[size:' + size + ']' + line + '[/size]' : '')).join('\n');
        if (body.value.length - (end - start) + wrapped.length > 20000) return;
        body.setRangeText(wrapped, start, end, 'select');
        body.dispatchEvent(new Event('input', { bubbles: true }));
        pushHistorySnapshot(true);
        body.focus({ preventScroll: true });
    });

    document.querySelectorAll('form[data-email-confirm]').forEach(confirmForm => confirmForm.addEventListener('submit', event => {
        if (!window.confirm(confirmForm.dataset.emailConfirm)) event.preventDefault();
    }));

    function setImageStatus(message, isError = true) {
        if (!imageStatus) return;
        if (!message) {
            imageStatus.hidden = true;
            imageStatus.textContent = '';
            return;
        }
        imageStatus.hidden = false;
        imageStatus.classList.toggle('is-error', isError);
        imageStatus.textContent = message;
    }

    function syncCardControls(card, width) {
        if (!card) return;
        const select = card.querySelector('.email-image-size');
        const input = card.querySelector('.email-image-width-input');
        const clean = normalizeWidth(width);
        if (input) input.value = clean;
        if (select) select.value = ['160', '320', '480'].includes(clean) ? clean : '';
    }

    function syncGallerySizesFromBody() {
        if (!body || !galleryList) return;
        const seen = new Map();
        for (const match of body.value.matchAll(/\[\[img:([a-f0-9]{32})(?::([0-9]+))?\]\]/g)) {
            if (!seen.has(match[1])) seen.set(match[1], match[2] || '');
        }
        seen.forEach((width, id) => {
            const card = galleryList.querySelector('[data-email-image-card="' + id + '"]');
            if (card) syncCardControls(card, width);
        });
    }

    function appendImageCard(item) {
        if (!galleryList || !gallery) return;
        galleryList.querySelector('.email-image-empty')?.remove();
        const card = document.createElement('div');
        card.className = 'email-image-card';
        card.dataset.emailImageCard = item.id;

        const thumb = document.createElement('img');
        thumb.className = 'email-image-thumb';
        thumb.src = item.url;
        thumb.alt = item.fileName || '';
        thumb.loading = 'lazy';

        const meta = document.createElement('div');
        meta.className = 'email-image-meta';
        const nameEl = document.createElement('strong');
        nameEl.textContent = item.fileName || '';
        const dimEl = document.createElement('small');
        dimEl.textContent = item.width + ' × ' + item.height + ' px';
        meta.append(nameEl, dimEl);

        const actions = document.createElement('div');
        actions.className = 'email-image-actions';

        const sizeSelect = document.createElement('select');
        sizeSelect.className = 'email-image-size';
        sizeSelect.dataset.emailImageSize = item.id;
        sizeSelect.setAttribute('aria-label', gallery.dataset.sizeLabel || 'Width (px)');
        [
            ['', gallery.dataset.sizeAuto || 'Auto (full)'],
            ['160', gallery.dataset.sizeSmall || 'Small (160 px)'],
            ['320', gallery.dataset.sizeMedium || 'Medium (320 px)'],
            ['480', gallery.dataset.sizeLarge || 'Large (480 px)']
        ].forEach(([val, label]) => {
            const opt = document.createElement('option');
            opt.value = val;
            opt.textContent = label;
            sizeSelect.append(opt);
        });

        const widthInput = document.createElement('input');
        widthInput.type = 'number';
        widthInput.className = 'email-image-width-input';
        widthInput.dataset.emailImageWidth = item.id;
        widthInput.min = '40';
        widthInput.max = '600';
        widthInput.step = '10';
        widthInput.placeholder = String(item.width || 600);
        widthInput.title = gallery.dataset.sizeLabel || 'Width (px)';
        widthInput.setAttribute('aria-label', gallery.dataset.sizeLabel || 'Width (px)');

        const insertBtn = document.createElement('button');
        insertBtn.type = 'button';
        insertBtn.dataset.emailInsertImage = item.id;
        insertBtn.textContent = gallery.dataset.insertLabel || 'Insert';
        actions.append(sizeSelect, widthInput, insertBtn);

        if (item.canDelete) {
            const delBtn = document.createElement('button');
            delBtn.type = 'button';
            delBtn.className = 'email-image-delete';
            delBtn.dataset.emailDeleteImage = item.id;
            delBtn.textContent = gallery.dataset.deleteLabel || 'Delete';
            actions.append(delBtn);
        }

        card.append(thumb, meta, actions);
        galleryList.prepend(card);
    }

    syncGallerySizesFromBody();

    document.querySelector('[data-email-image-trigger]')?.addEventListener('click', () => {
        if (!imageInput || !body || body.readOnly) return;
        saveSelectionIfInsideVisual();
        setImageStatus('');
        imageInput.click();
    });

    imageInput?.addEventListener('change', async () => {
        const file = imageInput.files?.[0];
        imageInput.value = '';
        if (!file || !gallery) return;
        setImageStatus('');
        const formData = new FormData();
        formData.append('file', file);
        formData.append('__RequestVerificationToken', csrfToken());
        try {
            const response = await fetch(gallery.dataset.uploadUrl, { method: 'POST', body: formData, headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            const payload = await response.json().catch(() => ({}));
            if (!response.ok || !payload.token) {
                setImageStatus(payload.error || gallery.dataset.uploadError || 'Image upload failed.');
                return;
            }
            appendImageCard(payload);
            insertImageToken(payload.token);
        } catch {
            setImageStatus(gallery.dataset.uploadError || 'Image upload failed.');
        }
    });

    galleryList?.addEventListener('change', event => {
        const sizeSelect = event.target.closest('[data-email-image-size]');
        if (sizeSelect) {
            const card = sizeSelect.closest('.email-image-card');
            const id = sizeSelect.dataset.emailImageSize;
            syncCardControls(card, sizeSelect.value);
            updateTokenInBody(id, sizeSelect.value);
            return;
        }
        const widthInput = event.target.closest('[data-email-image-width]');
        if (widthInput) {
            const card = widthInput.closest('.email-image-card');
            const id = widthInput.dataset.emailImageWidth;
            const raw = widthInput.value.trim();
            if (raw === '') {
                syncCardControls(card, '');
                updateTokenInBody(id, '');
                return;
            }
            const parsed = Number.parseInt(raw, 10);
            if (!Number.isNaN(parsed)) {
                const clamped = String(Math.min(600, Math.max(40, parsed)));
                syncCardControls(card, clamped);
                updateTokenInBody(id, clamped);
            }
        }
    });

    galleryList?.addEventListener('input', event => {
        const widthInput = event.target.closest('[data-email-image-width]');
        if (!widthInput) return;
        const card = widthInput.closest('.email-image-card');
        const id = widthInput.dataset.emailImageWidth;
        const raw = widthInput.value.trim();
        if (raw === '' || (/^\d+$/.test(raw) && Number(raw) >= 40 && Number(raw) <= 600)) {
            const select = card?.querySelector('.email-image-size');
            if (select) select.value = ['160', '320', '480'].includes(raw) ? raw : '';
            updateTokenInBody(id, raw, false);
        }
    });

    galleryList?.addEventListener('click', async event => {
        const insertBtn = event.target.closest('[data-email-insert-image]');
        if (insertBtn) {
            setImageStatus('');
            const card = insertBtn.closest('.email-image-card');
            insertImageToken(buildImageToken(insertBtn.dataset.emailInsertImage, cardWidth(card)));
            return;
        }
        const delBtn = event.target.closest('[data-email-delete-image]');
        if (!delBtn || !gallery) return;
        if (gallery.dataset.deleteConfirm && !window.confirm(gallery.dataset.deleteConfirm)) return;
        setImageStatus('');
        const formData = new FormData();
        formData.append('id', delBtn.dataset.emailDeleteImage);
        formData.append('__RequestVerificationToken', csrfToken());
        try {
            const response = await fetch(gallery.dataset.deleteUrl, { method: 'POST', body: formData, headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            const payload = await response.json().catch(() => ({}));
            if (!response.ok) {
                setImageStatus(payload.error || gallery.dataset.uploadError || 'Image upload failed.');
                return;
            }
            const delId = delBtn.dataset.emailDeleteImage;
            if (delId) {
                flushHistoryBeforeAction();
                if (isVisualActive) {
                    visual.querySelectorAll('img[data-email-inline-id]').forEach(img => {
                        if (img.dataset.emailInlineId !== delId) return;
                        const parent = img.parentElement;
                        img.remove();
                        if (parent && parent !== visual && parent.textContent === '' && !parent.querySelector('img')) {
                            parent.remove();
                        }
                    });
                    syncVisualToBody();
                } else {
                    const tokenRe = new RegExp(`\\n?\\[\\[img:${delId.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(?::\\d+)?\\]\\]`, 'gi');
                    body.value = body.value.replace(tokenRe, '');
                }
                pushHistorySnapshot(true);
            }
            delBtn.closest('.email-image-card')?.remove();
            if (galleryList.querySelectorAll('.email-image-card').length === 0) {
                const empty = document.createElement('p');
                empty.className = 'email-help email-image-empty';
                empty.textContent = gallery.dataset.emptyLabel || '';
                galleryList.append(empty);
            }
        } catch {
            setImageStatus(gallery.dataset.uploadError || 'Image upload failed.');
        }
    });
})();
