(() => {
    const form = document.querySelector("[data-import-upload]");
    if (!form || form.dataset.importReady) return;
    form.dataset.importReady = "true";

    const input = form.querySelector('input[type="file"]');
    const drop = form.querySelector("[data-import-drop]");
    const browse = form.querySelector("[data-import-browse]");
    const fileRow = form.querySelector("[data-import-file]");
    const filename = form.querySelector("[data-import-filename]");
    const filesize = form.querySelector("[data-import-filesize]");
    const submit = form.querySelector('button[type="submit"]');
    const error = form.querySelector("[data-import-error]");
    const maxBytes = Number(form.dataset.maxBytes);
    const number = new Intl.NumberFormat(document.documentElement.lang || undefined, { maximumFractionDigits: 1 });

    const showSelection = (file, message = "") => {
        browse.hidden = Boolean(file);
        fileRow.hidden = !file;
        submit.disabled = !file;
        error.textContent = message;
        error.parentElement.hidden = !message;
        browse.setAttribute("aria-invalid", message ? "true" : "false");
        if (!file) return;
        filename.textContent = file.name;
        const [amount, unit] = file.size >= 1024 * 1024
            ? [file.size / (1024 * 1024), "MB"] : [Math.max(0.1, file.size / 1024), "KB"];
        filesize.textContent = `${number.format(amount)} ${unit}`;
    };

    const selectFiles = (files, fromDrop = false) => {
        const file = files[0];
        const message = files.length > 1 ? form.dataset.countError
            : file && !/\.xlsx$/i.test(file.name) ? form.dataset.typeError
            : file && (file.size === 0 || file.size > maxBytes) ? form.dataset.sizeError : "";
        if (message || !file) {
            input.value = "";
            showSelection(null, message);
            return;
        }
        if (fromDrop) {
            const transfer = new DataTransfer();
            transfer.items.add(file);
            input.files = transfer.files;
        }
        showSelection(file);
    };

    input.hidden = true;
    drop.hidden = false;
    submit.disabled = true;
    browse.setAttribute("aria-describedby", error.parentElement.id);
    browse.addEventListener("click", () => input.click());
    const remove = form.querySelector("[data-import-remove]");
    input.addEventListener("change", () => {
        selectFiles(input.files);
        if (!fileRow.hidden) remove.focus();
    });
    remove.addEventListener("click", () => {
        selectFiles([]);
        browse.focus();
    });
    for (const eventName of ["dragenter", "dragover"]) {
        drop.addEventListener(eventName, (event) => {
            event.preventDefault();
            drop.classList.add("is-drag-over");
        });
    }
    drop.addEventListener("dragleave", (event) => {
        if (!drop.contains(event.relatedTarget)) drop.classList.remove("is-drag-over");
    });
    drop.addEventListener("drop", (event) => {
        event.preventDefault();
        drop.classList.remove("is-drag-over");
        if (form.getAttribute("aria-busy") !== "true") selectFiles(event.dataTransfer.files, true);
    });
    form.addEventListener("submit", (event) => {
        if (event.defaultPrevented) return;
        if (!input.files.length || form.getAttribute("aria-busy") === "true") {
            event.preventDefault();
            return;
        }
        form.setAttribute("aria-busy", "true");
        submit.disabled = true;
        remove.disabled = true;
        form.querySelector("[data-import-submit-label]").hidden = true;
        form.querySelector("[data-import-loading-label]").hidden = false;
    });

    const history = document.querySelector("[data-import-history]");
    const filter = history.querySelector("[data-import-status-filter]");
    if (!filter) return;
    filter.parentElement.hidden = false;
    const rows = [...history.querySelectorAll("[data-import-status]")];
    filter.addEventListener("change", () => {
        rows.forEach((row) => { row.hidden = Boolean(filter.value && row.dataset.importStatus !== filter.value); });
        history.querySelector("[data-import-filter-empty]").hidden = rows.some((row) => !row.hidden);
    });
})();
