(() => {
    function attach(root) {
        root.querySelectorAll('[data-cycle-transition-link]').forEach(link => {
            link.addEventListener('click', event => {
                const form = document.getElementById(link.hash.slice(1));
                if (!form) return;
                event.preventDefault();
                link.closest('details').open = false;
                form.hidden = false;
                form.querySelector('[name="Input.Reason"]').focus();
            });
        });

        root.querySelectorAll('[data-cycle-shift]').forEach(panel => {
            const slider = panel.querySelector('input[type="range"]');
            const number = panel.querySelector('[data-shift-number]');
            const output = panel.querySelector('output');
            const hint = panel.querySelector('[data-shift-hint]');
            const preview = panel.querySelector('[data-shift-preview]');
            const apply = panel.querySelector('[data-shift-apply]');
            const reason = panel.querySelector('[data-shift-reason]');
            const rows = [...panel.querySelectorAll('[data-shift-date]')];
            const formatter = new Intl.DateTimeFormat('en-GB',
                { day: '2-digit', month: 'short', year: 'numeric', timeZone: 'UTC' });
            const refresh = () => {
                const days = Number(slider.value);
                const absolute = Math.abs(days);
                const label = days === 0 ? t('No change')
                    : days < 0 ? t(absolute === 1 ? '{0} day earlier' : '{0} days earlier', absolute)
                    : t(absolute === 1 ? '{0} day later' : '{0} days later', absolute);
                number.value = slider.value;
                slider.setAttribute('aria-valuetext', label);
                slider.style.setProperty('--shift-start', Math.min(50, (days + 30) / .6) + '%');
                slider.style.setProperty('--shift-end', Math.max(50, (days + 30) / .6) + '%');
                output.textContent = label;
                hint.hidden = days !== 0;
                preview.hidden = days === 0;
                let valid = true;
                rows.forEach(row => {
                    const original = row.dataset.shiftDate;
                    const date = new Date(original + 'T00:00:00Z');
                    date.setUTCDate(date.getUTCDate() + days);
                    const supported = Boolean(original) && date.getUTCFullYear() >= 1 && date.getUTCFullYear() <= 9999;
                    valid &&= supported;
                    row.querySelector('input').value = supported ? date.toISOString().slice(0, 10) : '';
                    row.querySelector('[data-shift-after]').textContent = supported ? formatter.format(date) : '—';
                    row.classList.toggle('is-changed', supported && days !== 0);
                });
                apply.hidden = days === 0 || !valid;
                if (days !== 0 && !valid) output.textContent = t('Some dates cannot be shifted. Review the dates in the cycle editor.');
                if (reason) {
                    reason.hidden = apply.hidden;
                    reason.querySelector('input').disabled = apply.hidden;
                }
            };
            const setDays = value => {
                slider.value = String(Math.max(-30, Math.min(30, Math.round(value))));
                refresh();
            };
            slider.addEventListener('input', refresh);
            number.addEventListener('input', () => {
                if (number.value !== '' && number.validity.valid) setDays(Number(number.value));
            });
            number.addEventListener('change', () => setDays(Number(number.value) || 0));
            panel.querySelectorAll('[data-shift-step]').forEach(button => button.addEventListener('click', () => {
                setDays(Number(slider.value) + Number(button.dataset.shiftStep));
            }));
            panel.querySelector('[data-shift-reset]').addEventListener('click', () => setDays(0));
            panel.querySelector('[data-shift-save]').addEventListener('submit', event => {
                if (apply.hidden) event.preventDefault();
            });
            refresh();
            panel.hidden = false;
        });

    }
    window.hrmsCycleDrawer = { attach };
})();
