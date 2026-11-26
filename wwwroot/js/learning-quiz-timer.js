(function () {
    if (typeof window.__hrmsQuizTimerCleanup === 'function') {
        window.__hrmsQuizTimerCleanup();
    }

    var timerEl = document.getElementById('quizTimer');
    if (!timerEl) return;

    var initialRemaining = parseInt(timerEl.getAttribute('data-remaining'), 10);
    if (isNaN(initialRemaining) || initialRemaining <= 0) return;

    var display = document.getElementById('timerDisplay');
    var form = document.getElementById('quizSubmitForm');
    var statusEl = document.getElementById('quizTimerStatus');
    var expiredLabel = timerEl.getAttribute('data-expired-label') || '0:00 (Time Expired)';
    var expiredNotice = timerEl.getAttribute('data-expired-notice') || '';

    var deadlineMs = Date.now() + initialRemaining * 1000;
    var intervalId = null;
    var isDone = false;

    function formatTime(totalSeconds) {
        var mins = Math.floor(totalSeconds / 60);
        var secs = totalSeconds % 60;
        return mins + ':' + (secs < 10 ? '0' : '') + secs;
    }

    function isAttached() {
        return !!(document.body && typeof document.body.contains === 'function' && document.body.contains(timerEl));
    }

    function cleanup() {
        if (intervalId !== null) {
            clearInterval(intervalId);
            intervalId = null;
        }
        document.removeEventListener('visibilitychange', sync);
        window.removeEventListener('focus', sync);
        window.removeEventListener('pageshow', sync);
        document.removeEventListener('hrms:page-ready', onPageReady);
        if (form) {
            form.removeEventListener('submit', onFormSubmit);
        }
        if (window.__hrmsQuizTimerCleanup === cleanup) {
            window.__hrmsQuizTimerCleanup = null;
        }
    }

    function onFormSubmit() {
        if (isDone) return;
        isDone = true;
        cleanup();
    }

    function onPageReady() {
        if (!isAttached()) {
            isDone = true;
            cleanup();
        }
    }

    function sync() {
        if (isDone) return;
        if (!isAttached()) {
            isDone = true;
            cleanup();
            return;
        }

        var remaining = Math.max(0, Math.ceil((deadlineMs - Date.now()) / 1000));

        if (remaining <= 60) {
            timerEl.classList.add('is-warning');
        }

        if (remaining <= 0) {
            isDone = true;
            cleanup();
            if (display) {
                display.textContent = expiredLabel;
            }
            if (statusEl && expiredNotice) {
                statusEl.textContent = expiredNotice;
                statusEl.classList.remove('lms-hidden');
            }
            if (form) {
                var submitButtons = form.querySelectorAll('button[type="submit"], input[type="submit"]');
                for (var i = 0; i < submitButtons.length; i++) {
                    submitButtons[i].disabled = true;
                }
                form.submit();
            }
            return;
        }

        if (display) {
            display.textContent = formatTime(remaining);
        }
    }

    window.__hrmsQuizTimerCleanup = cleanup;
    document.addEventListener('visibilitychange', sync);
    window.addEventListener('focus', sync);
    window.addEventListener('pageshow', sync);
    document.addEventListener('hrms:page-ready', onPageReady);
    if (form) {
        form.addEventListener('submit', onFormSubmit);
    }

    sync();
    if (!isDone) {
        intervalId = setInterval(sync, 1000);
    }
})();
