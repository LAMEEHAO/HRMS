(() => {
    if (window.employeeDirectoryCopyInitialized) return;
    window.employeeDirectoryCopyInitialized = true;

    document.addEventListener("click", event => {
        const button = event.target.closest("[data-directory-copy]");
        const directory = button?.closest("[data-directory-ui]");
        if (!directory) return;
        void window.hrmsToast?.copyText(button, button.dataset.directoryCopy, {
            success: button.dataset.copySuccess ?? directory.dataset.copySuccess,
            error: button.dataset.copyError ?? directory.dataset.copyError
        });
    });
})();
