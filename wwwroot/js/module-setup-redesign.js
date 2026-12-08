(() => {
    function attach() {
        const page = document.querySelector('[data-module-setup-page]');
        if (!page || page.dataset.msEnhanced) return;
        page.dataset.msEnhanced = 'true';

        const notice = page.querySelector('[data-ms-notice]');
        const learn = page.querySelector('[data-ms-learn]');
        const details = page.querySelector('#ms-guidance-details');
        const noticeKey = 'hrms:module-setup:guidance-dismissed';
        try { notice.hidden = localStorage.getItem(noticeKey) === '1'; } catch {}
        function showGuidance(open) {
            details.hidden = !open;
            learn.setAttribute('aria-expanded', String(open));
        }
        learn.addEventListener('click', () => showGuidance(details.hidden));
        page.querySelector('[data-ms-guidance]').addEventListener('click', () => {
            notice.hidden = false;
            showGuidance(true);
            learn.focus();
        });
        page.querySelector('[data-ms-dismiss]').addEventListener('click', () => {
            notice.hidden = true;
            try { localStorage.setItem(noticeKey, '1'); } catch {}
            page.querySelector('[data-ms-guidance]').focus();
        });

        const filter = page.querySelector('[data-ms-filter]');
        filter.addEventListener('keydown', event => {
            if (event.key === 'Enter') event.preventDefault();
        });
        const preview = page.querySelector('[data-ms-preview]');
        const previewList = page.querySelector('[data-ms-sidebar-preview]');
        const tree = page.querySelector('.ms-tree-scroll');
        preview.addEventListener('click', () => {
            previewList.hidden = !previewList.hidden;
            tree.hidden = !previewList.hidden;
            preview.setAttribute('aria-pressed', String(!previewList.hidden));
        });

        const tabs = [...page.querySelectorAll('[data-ms-tab]')];
        function showTab(index, focus = false) {
            tabs.forEach((tab, position) => {
                const active = position === index;
                tab.setAttribute('aria-selected', String(active));
                tab.tabIndex = active ? 0 : -1;
                page.querySelector('#' + tab.getAttribute('aria-controls')).hidden = !active;
            });
            if (focus) tabs[index].focus();
        }
        if (tabs.length) {
            showTab(0);
            tabs.forEach((tab, index) => {
                tab.addEventListener('click', () => showTab(index));
                tab.addEventListener('keydown', event => {
                    const next = { ArrowRight: (index + 1) % tabs.length, ArrowLeft: (index + tabs.length - 1) % tabs.length,
                        Home: 0, End: tabs.length - 1 }[event.key];
                    if (next === undefined) return;
                    event.preventDefault();
                    showTab(next, true);
                });
            });
        }

        page.querySelector('[data-ms-copy]')?.addEventListener('click', async event => {
            const chip = event.currentTarget;
            try {
                await navigator.clipboard.writeText(chip.dataset.msCopy);
                const announcement = page.querySelector('[data-ms-announcement]');
                announcement.textContent = announcement.dataset.copied;
                chip.title = announcement.dataset.copied;
            } catch {
                const selection = window.getSelection();
                const range = document.createRange();
                range.selectNodeContents(chip.querySelector('code'));
                selection?.removeAllRanges();
                selection?.addRange(range);
            }
        });
        page.querySelectorAll('[data-ms-archive-jump]').forEach(button => button.addEventListener('click', () => {
            const menu = page.querySelector('#ms-detail-menu');
            if (menu?.matches(':popover-open')) menu.hidePopover();
            const danger = page.querySelector('[data-ms-danger]');
            if (!danger) return;
            danger.open = true;
            danger.querySelector('summary').focus();
            danger.scrollIntoView({ block: 'nearest' });
        }));

        const picker = page.querySelector('#ms-parent-picker');
        if (picker) {
            const search = picker.querySelector('[data-ms-parent-search]');
            const select = picker.querySelector('select');
            const submit = picker.querySelector('button[type="submit"]');
            const empty = picker.querySelector('[data-ms-parent-empty]');
            const options = [...select.options];
            const more = page.querySelector('[data-ms-more-trigger]');
            const initialSelection = select.options[select.selectedIndex];
            let selection = initialSelection;

            function filterParents() {
                const term = search.value.trim().toLowerCase();
                const matches = options.filter(option => option.textContent.toLowerCase().includes(term));
                select.replaceChildren(...matches);
                select.selectedIndex = matches.indexOf(selection);
                empty.hidden = matches.length > 0;
                submit.disabled = select.selectedIndex < 0;
            }

            page.querySelector('[data-ms-parent-open]').addEventListener('click', () => {
                page.querySelector('#ms-detail-menu').hidePopover();
                search.value = '';
                selection = initialSelection;
                filterParents();
                picker.showModal();
                search.focus();
            });
            picker.querySelectorAll('[data-ms-parent-close]').forEach(button =>
                button.addEventListener('click', () => picker.close()));
            picker.addEventListener('close', () => more?.focus({ preventScroll: true }));
            search.addEventListener('input', filterParents);
            select.addEventListener('change', () => {
                selection = select.options[select.selectedIndex];
                submit.disabled = select.selectedIndex < 0;
            });
        }

        const dialog = page.querySelector('[data-ms-editor-dialog]');
        const mobileDialog = page.querySelector('[data-ms-detail-dialog]');
        const detail = page.querySelector('[data-ms-detail]');
        const mobile = matchMedia('(max-width: 899px)');
        const catalog = JSON.parse(page.dataset.msCatalog || '[]');
        let opener;
        let pending;
        function initForm(editor) {
            const form = editor.querySelector('[data-ms-form]');
            const name = form.elements.namedItem('Input.ModuleName');
            const code = form.elements.namedItem('Input.ModuleCode');
            const slug = form.elements.namedItem('Input.RouteSlug');
            const type = form.elements.namedItem('Input.ModuleType');
            const parent = form.elements.namedItem('Input.ParentModuleId');
            const id = form.elements.namedItem('Input.Id').value;
            const save = form.querySelector('button[type=submit]');
            const namePreview = form.querySelector('[data-ms-preview-name]');
            const defaultName = namePreview.textContent;
            function checkUnique(field, value, property, enabled) {
                if (!field) return false;
                const duplicate = enabled && value !== '' && catalog.some(node => String(node.Id) !== id && node[property] === value);
                const message = field.closest('label').querySelector('[data-ms-duplicate]');
                if (message) message.hidden = !duplicate;
                return duplicate;
            }
            function update() {
                const group = type.value === 'GROUP';
                const route = slug?.value.trim().toLowerCase() || '';
                const normalizedCode = code.value.trim().toUpperCase();
                form.querySelector('[data-ms-preview-page]').hidden = group;
                form.querySelector('[data-ms-preview-group]').hidden = !group;
                namePreview.textContent = name.value.trim() || defaultName;
                const slugField = form.querySelector('[data-ms-slug-field]');
                if (slugField) slugField.hidden = group;
                const iconField = form.querySelector('[data-ms-icon-field]');
                if (iconField) iconField.hidden = !(group && !parent?.value);
                const codeTaken = checkUnique(code, normalizedCode, 'ModuleCode', !code.readOnly);
                const slugTaken = checkUnique(slug, route, 'RouteSlug', !group && !slug?.readOnly);
                save.disabled = !name.value.trim() || (!code.readOnly && !/^[A-Z][A-Z0-9_]{2,99}$/.test(normalizedCode))
                    || codeTaken || slugTaken || (!group && slug && !slug.readOnly && !/^[a-z0-9]+(-[a-z0-9]+)*$/.test(route));
            }
            form.addEventListener('input', update);
            form.addEventListener('change', update);
            update();
        }
        function openEditor(editor) {
            dialog.replaceChildren(editor);
            editor.querySelector('[data-ms-form]').dataset.smoothSubmit = '';
            initForm(editor);
            if (!dialog.open) dialog.showModal();
            const summary = editor.querySelector('.validation-summary-errors');
            const focus = summary || editor.querySelector('h2');
            focus.tabIndex = -1;
            focus.focus();
        }
        const standalone = page.querySelector('[data-ms-editor]');
        if (standalone) openEditor(standalone);
        const workspace = page.querySelector('[data-ms-root]');
        const syncDetail = () => {
            if (!detail) return;
            if (mobile.matches) {
                mobileDialog.append(detail);
                if (!mobileDialog.open) mobileDialog.showModal();
            } else {
                if (mobileDialog.open) mobileDialog.close();
                workspace.append(detail);
            }
        };
        const lifetime = new AbortController();
        mobile.addEventListener('change', () => {
            if (page.isConnected) syncDetail();
            else lifetime.abort();
        }, { signal: lifetime.signal });
        syncDetail();

        page.addEventListener('click', async event => {
            const close = event.target.closest('[data-ms-editor-close]');
            if (close && dialog.open && dialog.contains(close)) {
                event.preventDefault();
                event.stopPropagation();
                dialog.close();
                return;
            }
            const trigger = event.target.closest('[data-ms-editor-open]');
            if (!trigger || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
            event.preventDefault();
            opener = trigger;
            const loading = document.createElement('p');
            loading.className = 'ms-dialog-notice';
            loading.setAttribute('role', 'status');
            loading.textContent = dialog.dataset.loading;
            const dismiss = document.createElement('button');
            dismiss.type = 'button';
            dismiss.className = 'ms-ghost';
            dismiss.textContent = dialog.dataset.close;
            dismiss.addEventListener('click', () => dialog.close());
            dialog.replaceChildren(loading, dismiss);
            if (!dialog.open) dialog.showModal();
            pending?.abort();
            const controller = new AbortController();
            pending = controller;
            try {
                const url = new URL(trigger.href);
                const term = filter.value.trim();
                if (term) url.searchParams.set('q', term);
                else url.searchParams.delete('q');
                const response = await fetch(url, { signal: controller.signal, credentials: 'same-origin', cache: 'no-store' });
                if (!response.ok) throw new Error();
                const doc = new DOMParser().parseFromString(await response.text(), 'text/html');
                const editor = doc.querySelector('[data-ms-editor]');
                if (!editor) throw new Error();
                if (dialog.open && !controller.signal.aborted) openEditor(document.importNode(editor, true));
            } catch {
                if (!controller.signal.aborted) loading.textContent = dialog.dataset.error;
            }
        });
        dialog.addEventListener('close', () => {
            pending?.abort();
            dialog.replaceChildren();
            (opener || page.querySelector('.ms-tree-row.selected a') || filter).focus({ preventScroll: true });
        });
        mobileDialog.addEventListener('close', () => {
            if (mobile.matches) page.querySelector('.ms-tree-row.selected a')?.focus({ preventScroll: true });
        });

        const dragForm = page.querySelector('[data-ms-drag-form]');
        const parentForm = page.querySelector('[data-ms-drag-parent-form]');
        let dragged;
        let marked;
        function targetDirection(row) {
            if (!dragged || !row || row === dragged || row.dataset.msParent !== dragged.dataset.msParent
                || row.dataset.msKind !== dragged.dataset.msKind) return '';
            const siblings = catalog.filter(node => !node.IsArchived && String(node.ParentModuleId ?? '') === dragged.dataset.msParent
                && node.ModuleType === dragged.dataset.msKind).sort((a, b) => a.SortOrder - b.SortOrder || a.Id - b.Id);
            const index = siblings.findIndex(node => String(node.Id) === dragged.dataset.msId);
            if (String(siblings[index - 1]?.Id) === row.dataset.msId) return 'up';
            if (String(siblings[index + 1]?.Id) === row.dataset.msId) return 'down';
            return '';
        }
        function dropTarget(row) {
            const direction = targetDirection(row);
            if (direction) return { direction };
            if (!parentForm || !row || row === dragged || dragged?.dataset.msKind !== 'PAGE') return null;
            const target = catalog.find(node => String(node.Id) === row.dataset.msId);
            if (!target || target.IsArchived) return null;
            if (target.ModuleType === 'GROUP' && row.dataset.msId !== dragged.dataset.msParent)
                return { direction: 'inside', parentId: target.Id };
            if (target.ModuleType === 'PAGE' && target.ParentModuleId != null && row.dataset.msParent !== dragged.dataset.msParent)
                return { direction: 'down', parentId: target.ParentModuleId, afterId: target.Id };
            return null;
        }
        if (dragForm) {
            tree.addEventListener('dragstart', event => {
                const handle = event.target.closest('[data-ms-drag]');
                if (!handle) return;
                dragged = handle.closest('.ms-tree-row');
                event.dataTransfer.setData('text/plain', dragged.dataset.msId);
                event.dataTransfer.effectAllowed = 'move';
            });
            tree.addEventListener('dragover', event => {
                const row = event.target.closest('.ms-tree-row');
                const destination = dropTarget(row);
                marked?.removeAttribute('data-ms-drop');
                marked = null;
                if (!destination) return;
                event.preventDefault();
                event.dataTransfer.dropEffect = 'move';
                row.dataset.msDrop = destination.direction;
                marked = row;
            });
            tree.addEventListener('drop', event => {
                const destination = dropTarget(event.target.closest('.ms-tree-row'));
                if (!destination) return;
                event.preventDefault();
                if (destination.parentId != null) {
                    parentForm.elements.namedItem('id').value = dragged.dataset.msId;
                    parentForm.elements.namedItem('newParentId').value = destination.parentId;
                    parentForm.elements.namedItem('afterModuleId').value = destination.afterId ?? '';
                    parentForm.requestSubmit();
                    return;
                }
                dragForm.elements.namedItem('id').value = dragged.dataset.msId;
                dragForm.elements.namedItem('direction').value = destination.direction;
                dragForm.requestSubmit();
            });
            tree.addEventListener('dragend', () => {
                marked?.removeAttribute('data-ms-drop');
                marked = dragged = null;
            });
        }
    }
    if (!document.documentElement.dataset.moduleSetupRedesignBound) {
        document.documentElement.dataset.moduleSetupRedesignBound = 'true';
        document.addEventListener('hrms:page-ready', attach);
    }
    attach();
})();
