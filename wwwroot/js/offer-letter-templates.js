(function () {
    "use strict";

    const uploadModal = document.getElementById("uploadTemplateModal");
    const previewModal = document.getElementById("previewTemplateModal");
    const editModal = document.getElementById("editTemplateModal");

    const uploadTitleInput = document.getElementById("uploadTemplateTitleInput");
    const uploadFileInput = document.getElementById("uploadTemplateFileInput");
    const uploadDropNotice = document.getElementById("uploadDropNotice");
    const uploadDropFileName = document.getElementById("uploadDropFileName");

    const previewFrame = document.getElementById("previewTemplateFrame");
    const previewLoading = document.getElementById("previewTemplateLoading");
    const previewTitle = document.getElementById("previewTemplateTitle");
    const previewExt = document.getElementById("previewTemplateExt");
    const previewVersion = document.getElementById("previewTemplateVersion");
    const previewMeta = document.getElementById("previewTemplateMeta");
    const previewDownload = document.getElementById("previewTemplateDownload");
    const previewNewTab = document.getElementById("previewTemplateNewTab");

    const editId = document.getElementById("editTemplateId");
    const editTitle = document.getElementById("editTemplateTitleInput");
    const editEmpType = document.getElementById("editTemplateEmpType");
    const editVersion = document.getElementById("editTemplateVersion");
    const editDescription = document.getElementById("editTemplateDescription");
    const editCurrentFile = document.getElementById("editTemplateCurrentFile");
    const editFileInput = document.getElementById("editTemplateFile");

    const searchInput = document.getElementById("tplSearchInput");
    const filterButtons = document.querySelectorAll("[data-tpl-filter]");
    const templateCards = Array.from(document.querySelectorAll("[data-tpl-card]"));
    const noMatchNotice = document.getElementById("tplNoMatch");
    const resetFiltersBtn = document.getElementById("tplResetFilters");

    let activeFilter = "ALL";

    function wireDialogDismiss(dialog) {
        if (!dialog) return;
        dialog.querySelectorAll("[data-tpl-close]").forEach(function (btn) {
            btn.addEventListener("click", function () {
                dialog.close();
            });
        });
        dialog.addEventListener("click", function (ev) {
            if (ev.target === dialog) {
                dialog.close();
            }
        });
    }

    wireDialogDismiss(uploadModal);
    wireDialogDismiss(previewModal);
    wireDialogDismiss(editModal);

    // Search & format filtering ------------------------------------------
    function applyFilters() {
        const query = (searchInput ? searchInput.value : "").trim().toLowerCase();
        let visibleCount = 0;

        templateCards.forEach(function (card) {
            const ext = (card.getAttribute("data-ext") || "").toUpperCase();
            const search = (card.getAttribute("data-search") || "").toLowerCase();
            const matchesExt = activeFilter === "ALL" || ext === activeFilter;
            const matchesQuery = !query || search.indexOf(query) !== -1;
            const visible = matchesExt && matchesQuery;
            card.hidden = !visible;
            if (visible) visibleCount += 1;
        });

        if (noMatchNotice) {
            noMatchNotice.hidden = templateCards.length === 0 || visibleCount > 0;
        }
    }

    if (searchInput) {
        searchInput.addEventListener("input", applyFilters);
    }

    filterButtons.forEach(function (btn) {
        btn.addEventListener("click", function () {
            activeFilter = (btn.getAttribute("data-tpl-filter") || "ALL").toUpperCase();
            filterButtons.forEach(function (other) {
                const selected = other === btn;
                other.classList.toggle("is-active", selected);
                other.setAttribute("aria-pressed", selected ? "true" : "false");
            });
            applyFilters();
        });
    });

    if (resetFiltersBtn) {
        resetFiltersBtn.addEventListener("click", function () {
            if (searchInput) searchInput.value = "";
            activeFilter = "ALL";
            filterButtons.forEach(function (btn) {
                const isAll = (btn.getAttribute("data-tpl-filter") || "").toUpperCase() === "ALL";
                btn.classList.toggle("is-active", isAll);
                btn.setAttribute("aria-pressed", isAll ? "true" : "false");
            });
            applyFilters();
        });
    }

    // Card more-actions popover ------------------------------------------
    function closeAllMenus(exceptMenu) {
        document.querySelectorAll("[data-tpl-menu]").forEach(function (menu) {
            if (menu === exceptMenu) return;
            menu.hidden = true;
            const wrap = menu.closest(".tpl-menu-wrap");
            const btn = wrap ? wrap.querySelector("[data-tpl-menu-btn]") : null;
            if (btn) btn.setAttribute("aria-expanded", "false");
        });
    }

    document.querySelectorAll("[data-tpl-menu-btn]").forEach(function (btn) {
        btn.addEventListener("click", function (ev) {
            ev.stopPropagation();
            const wrap = btn.closest(".tpl-menu-wrap");
            const menu = wrap ? wrap.querySelector("[data-tpl-menu]") : null;
            if (!menu) return;
            const willOpen = menu.hidden;
            closeAllMenus(menu);
            menu.hidden = !willOpen;
            btn.setAttribute("aria-expanded", willOpen ? "true" : "false");
        });
    });

    document.addEventListener("click", function (ev) {
        if (!ev.target.closest || !ev.target.closest(".tpl-menu-wrap")) {
            closeAllMenus(null);
        }
    });

    document.addEventListener("keydown", function (ev) {
        if (ev.key === "Escape") {
            closeAllMenus(null);
        }
    });

    // Upload modal & dropzone card ---------------------------------------
    function openUploadModalWithFile(file) {
        if (!uploadModal) return;
        const form = uploadModal.querySelector("form");
        if (form) form.reset();

        if (uploadDropNotice) uploadDropNotice.hidden = true;
        if (uploadDropFileName) uploadDropFileName.textContent = "";

        if (file && uploadFileInput) {
            try {
                const dt = new DataTransfer();
                dt.items.add(file);
                uploadFileInput.files = dt.files;
                if (uploadDropNotice) uploadDropNotice.hidden = false;
                if (uploadDropFileName) uploadDropFileName.textContent = file.name;
            } catch (_) {
                // Browser without DataTransfer assignment falls back to manual file picker.
            }

            if (uploadTitleInput && !uploadTitleInput.value) {
                const base = file.name.replace(/\.[^.]+$/, "").replace(/[_-]+/g, " ").trim();
                if (base) {
                    uploadTitleInput.value = base.replace(/\b\w/g, function (c) { return c.toUpperCase(); });
                }
            }
        }

        uploadModal.showModal();
    }

    if (uploadModal) {
        document.querySelectorAll("[data-tpl-open-upload]").forEach(function (btn) {
            btn.addEventListener("click", function () {
                openUploadModalWithFile(null);
            });
        });

        document.querySelectorAll("[data-tpl-dropzone]").forEach(function (zone) {
            zone.addEventListener("click", function () {
                openUploadModalWithFile(null);
            });

            zone.addEventListener("keydown", function (ev) {
                if (ev.key === "Enter" || ev.key === " ") {
                    ev.preventDefault();
                    openUploadModalWithFile(null);
                }
            });

            zone.addEventListener("dragenter", function (ev) {
                ev.preventDefault();
                zone.classList.add("is-dragover");
            });

            zone.addEventListener("dragover", function (ev) {
                ev.preventDefault();
                zone.classList.add("is-dragover");
            });

            zone.addEventListener("dragleave", function (ev) {
                if (!zone.contains(ev.relatedTarget)) {
                    zone.classList.remove("is-dragover");
                }
            });

            zone.addEventListener("drop", function (ev) {
                ev.preventDefault();
                zone.classList.remove("is-dragover");
                const files = ev.dataTransfer ? ev.dataTransfer.files : null;
                if (!files || files.length === 0) return;

                const file = files[0];
                const lowerName = (file.name || "").toLowerCase();
                if (!lowerName.endsWith(".pdf") && !lowerName.endsWith(".docx")) {
                    alert("Only Word (.docx) or PDF (.pdf) templates are supported.");
                    return;
                }

                openUploadModalWithFile(file);
            });
        });
    }

    // Preview modal ------------------------------------------------------
    if (previewModal && previewFrame) {
        previewFrame.addEventListener("load", function () {
            if (previewLoading) previewLoading.hidden = true;
        });

        previewModal.addEventListener("close", function () {
            previewFrame.src = "about:blank";
            if (previewLoading) previewLoading.hidden = true;
        });

        document.querySelectorAll("[data-tpl-preview]").forEach(function (btn) {
            btn.addEventListener("click", function () {
                closeAllMenus(null);
                const previewUrl = btn.getAttribute("data-preview-url") || "";
                const downloadUrl = btn.getAttribute("data-download-url") || "#";
                const title = btn.getAttribute("data-title") || "Template Preview";
                const ext = (btn.getAttribute("data-ext") || "FILE").toUpperCase();
                const version = btn.getAttribute("data-version") || "";
                const meta = btn.getAttribute("data-meta") || "";

                if (previewTitle) previewTitle.textContent = title;
                if (previewMeta) previewMeta.textContent = meta;
                if (previewVersion) previewVersion.textContent = version;
                if (previewExt) {
                    previewExt.textContent = ext;
                    previewExt.classList.remove("is-pdf", "is-docx");
                    if (ext === "PDF") previewExt.classList.add("is-pdf");
                    else if (ext === "DOCX") previewExt.classList.add("is-docx");
                }
                if (previewDownload) previewDownload.setAttribute("href", downloadUrl);
                if (previewNewTab) previewNewTab.setAttribute("href", previewUrl);

                if (previewLoading) previewLoading.hidden = false;
                previewFrame.src = previewUrl;
                previewModal.showModal();
            });
        });
    }

    // Edit / New Version modal ------------------------------------------
    if (editModal) {
        document.querySelectorAll("[data-tpl-edit]").forEach(function (btn) {
            btn.addEventListener("click", function () {
                closeAllMenus(null);
                if (editId) editId.value = btn.getAttribute("data-id") || "";
                if (editTitle) editTitle.value = btn.getAttribute("data-title") || "";
                if (editEmpType) editEmpType.value = btn.getAttribute("data-emp-type") || "";
                if (editVersion) editVersion.value = btn.getAttribute("data-version") || "";
                if (editDescription) editDescription.value = btn.getAttribute("data-description") || "";
                if (editCurrentFile) editCurrentFile.textContent = btn.getAttribute("data-file-name") || "";
                if (editFileInput) editFileInput.value = "";
                editModal.showModal();
            });
        });
    }
})();
