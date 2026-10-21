(() => {
    const body = document.getElementById('email-template-body');
    function insert(before, after = '') {
        if (!body || body.readOnly) return;
        const start = body.selectionStart, end = body.selectionEnd;
        const value = before + body.value.slice(start, end) + after;
        if (body.value.length - (end - start) + value.length > 20000) return;
        body.setRangeText(value, start, end, 'end');
        if (after && start === end) body.setSelectionRange(start + before.length, start + before.length);
        body.dispatchEvent(new Event('input', { bubbles: true }));
        body.focus({ preventScroll: true });
    }
    document.querySelectorAll('[data-email-placeholder]').forEach(button => button.addEventListener('click', () => {
        const name = button.dataset.emailPlaceholder;
        insert((name.endsWith('Link') ? '\n' : '') + '{{' + name + '}}' + (name.endsWith('Link') ? '\n' : ''));
    }));
    document.querySelectorAll('[data-email-format]').forEach(button => button.addEventListener('click', () => {
        switch (button.dataset.emailFormat) {
            case 'bold': insert('**', '**'); break;
            case 'italic': insert('*', '*'); break;
            case 'bullet': insert('\n- '); break;
        }
    }));
    document.querySelectorAll('form[data-email-confirm]').forEach(form => form.addEventListener('submit', event => {
        if (!window.confirm(form.dataset.emailConfirm)) event.preventDefault();
    }));
})();
