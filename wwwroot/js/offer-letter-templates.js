(function () {
    "use strict";

    const t = typeof window.t === "function" ? window.t : function (s) { return s; };
    const MAX_FILE_BYTES = 10 * 1024 * 1024;

    const uploadModal = document.getElementById("uploadTemplateModal");
    const uploadForm = document.getElementById("uploadTemplateForm");
    const previewModal = document.getElementById("previewTemplateModal");
    const editModal = document.getElementById("editTemplateModal");

    const uploadTitleInput = document.getElementById("uploadTemplateTitleInput");
    const uploadEmpType = document.getElementById("uploadTemplateEmpType");
    const uploadFileInput = document.getElementById("uploadTemplateFileInput");
    const uploadDropzone = document.getElementById("uploadDropzone");
    const uploadDropEmpty = document.getElementById("uploadDropEmpty");
    const uploadDropSelected = document.getElementById("uploadDropSelected");
    const uploadSelectedExt = document.getElementById("uploadSelectedExt");
    const uploadSelectedName = document.getElementById("uploadSelectedName");
    const uploadSelectedSize = document.getElementById("uploadSelectedSize");
    const uploadBrowseBtn = document.getElementById("uploadBrowseBtn");
    const uploadChangeFileBtn = document.getElementById("uploadChangeFileBtn");
    const uploadClearFileBtn = document.getElementById("uploadClearFileBtn");
    const uploadFileError = document.getElementById("uploadFileError");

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

    // Category quick chips -----------------------------------------------
    function syncChipsForInput(inputId) {
        const input = document.getElementById(inputId);
        if (!input) return;
        const current = (input.value || "").trim().toLowerCase();
        document.querySelectorAll("[data-tpl-category-chip][data-tpl-target='" + inputId + "']").forEach(function (chip) {
            const val = (chip.getAttribute("data-tpl-category-chip") || "").trim().toLowerCase();
            chip.classList.toggle("is-selected", current !== "" && current === val);
        });
    }

    document.querySelectorAll("[data-tpl-category-chip]").forEach(function (chip) {
        chip.addEventListener("click", function () {
            const targetId = chip.getAttribute("data-tpl-target");
            const val = chip.getAttribute("data-tpl-category-chip") || "";
            const target = targetId ? document.getElementById(targetId) : null;
            if (!target) return;
            target.value = (target.value || "").trim().toLowerCase() === val.toLowerCase() ? "" : val;
            syncChipsForInput(targetId);
        });
    });

    if (uploadEmpType) {
        uploadEmpType.addEventListener("input", function () { syncChipsForInput("uploadTemplateEmpType"); });
    }
    if (editEmpType) {
        editEmpType.addEventListener("input", function () { syncChipsForInput("editTemplateEmpType"); });
    }

    // Upload modal dropzone & file state ---------------------------------
    function formatBytes(bytes) {
        if (bytes >= 1024 * 1024) {
            return (bytes / (1024 * 1024)).toFixed(1) + " MB";
        }
        return Math.max(1, Math.ceil(bytes / 1024)) + " KB";
    }

    function clearUploadError() {
        if (uploadFileError) {
            uploadFileError.textContent = "";
            uploadFileError.hidden = true;
        }
        if (uploadDropzone) {
            uploadDropzone.classList.remove("is-invalid");
        }
    }

    function showUploadError(message) {
        if (uploadFileError) {
            uploadFileError.textContent = message;
            uploadFileError.hidden = false;
        }
        if (uploadDropzone) {
            uploadDropzone.classList.add("is-invalid");
        }
    }

    function validateTemplateFile(file) {
        const lower = (file.name || "").toLowerCase();
        if (!lower.endsWith(".pdf") && !lower.endsWith(".docx")) {
            return t("Only Word (.docx) or PDF (.pdf) templates are supported.");
        }
        if (file.size <= 0) {
            return t("The selected template file is empty.");
        }
        if (file.size > MAX_FILE_BYTES) {
            return t("Template file exceeds the 10 MB size limit.");
        }
        return null;
    }

    function renderSelectedUploadFile(file) {
        if (!file) {
            if (uploadDropEmpty) uploadDropEmpty.hidden = false;
            if (uploadDropSelected) uploadDropSelected.hidden = true;
            return;
        }

        const lower = (file.name || "").toLowerCase();
        const ext = lower.endsWith(".pdf") ? "PDF" : (lower.endsWith(".docx") ? "DOCX" : "FILE");

        if (uploadSelectedExt) {
            uploadSelectedExt.textContent = ext;
            uploadSelectedExt.classList.remove("is-pdf", "is-docx");
            if (ext === "PDF") uploadSelectedExt.classList.add("is-pdf");
            else if (ext === "DOCX") uploadSelectedExt.classList.add("is-docx");
        }
        if (uploadSelectedName) uploadSelectedName.textContent = file.name;
        if (uploadSelectedSize) uploadSelectedSize.textContent = formatBytes(file.size);
        if (uploadDropEmpty) uploadDropEmpty.hidden = true;
        if (uploadDropSelected) uploadDropSelected.hidden = false;
    }

    function attachUploadFile(file) {
        clearUploadError();
        if (!file) {
            if (uploadFileInput) uploadFileInput.value = "";
            renderSelectedUploadFile(null);
            return true;
        }

        const err = validateTemplateFile(file);
        if (err) {
            if (uploadFileInput) uploadFileInput.value = "";
            renderSelectedUploadFile(null);
            showUploadError(err);
            return false;
        }

        if (uploadFileInput) {
            try {
                const dt = new DataTransfer();
                dt.items.add(file);
                uploadFileInput.files = dt.files;
            } catch (_) {
                // Keep native FileList if browser initiated via <input type="file">.
            }
        }

        renderSelectedUploadFile(file);

        if (uploadTitleInput && !uploadTitleInput.value.trim()) {
            const base = file.name.replace(/\.[^.]+$/, "").replace(/[_-]+/g, " ").trim();
            if (base) {
                uploadTitleInput.value = base.replace(/\b\w/g, function (c) { return c.toUpperCase(); });
            }
        }
        return true;
    }

    function openUploadModalWithFile(file) {
        if (!uploadModal) return;
        if (uploadForm) uploadForm.reset();
        clearUploadError();
        renderSelectedUploadFile(null);
        syncChipsForInput("uploadTemplateEmpType");

        if (file) {
            attachUploadFile(file);
        }

        uploadModal.showModal();
    }

    if (uploadModal) {
        document.querySelectorAll("[data-tpl-open-upload]").forEach(function (btn) {
            btn.addEventListener("click", function () {
                openUploadModalWithFile(null);
            });
        });

        if (uploadFileInput) {
            uploadFileInput.addEventListener("change", function () {
                const file = uploadFileInput.files && uploadFileInput.files[0];
                if (!file) {
                    attachUploadFile(null);
                    return;
                }
                const err = validateTemplateFile(file);
                if (err) {
                    uploadFileInput.value = "";
                    renderSelectedUploadFile(null);
                    showUploadError(err);
                    return;
                }
                clearUploadError();
                renderSelectedUploadFile(file);
                if (uploadTitleInput && !uploadTitleInput.value.trim()) {
                    const base = file.name.replace(/\.[^.]+$/, "").replace(/[_-]+/g, " ").trim();
                    if (base) {
                        uploadTitleInput.value = base.replace(/\b\w/g, function (c) { return c.toUpperCase(); });
                    }
                }
            });
        }

        if (uploadBrowseBtn && uploadFileInput) {
            uploadBrowseBtn.addEventListener("click", function (ev) {
                ev.stopPropagation();
                uploadFileInput.click();
            });
        }

        if (uploadChangeFileBtn && uploadFileInput) {
            uploadChangeFileBtn.addEventListener("click", function (ev) {
                ev.stopPropagation();
                uploadFileInput.click();
            });
        }

        if (uploadClearFileBtn) {
            uploadClearFileBtn.addEventListener("click", function (ev) {
                ev.stopPropagation();
                attachUploadFile(null);
            });
        }

        if (uploadDropzone && uploadFileInput) {
            uploadDropzone.addEventListener("click", function (ev) {
                if (ev.target.closest("#uploadDropSelected")) return;
                uploadFileInput.click();
            });

            uploadDropzone.addEventListener("keydown", function (ev) {
                if ((ev.key === "Enter" || ev.key === " ") && !ev.target.closest("#uploadDropSelected")) {
                    ev.preventDefault();
                    uploadFileInput.click();
                }
            });

            uploadDropzone.addEventListener("dragenter", function (ev) {
                ev.preventDefault();
                uploadDropzone.classList.add("is-dragover");
            });

            uploadDropzone.addEventListener("dragover", function (ev) {
                ev.preventDefault();
                uploadDropzone.classList.add("is-dragover");
            });

            uploadDropzone.addEventListener("dragleave", function (ev) {
                if (!uploadDropzone.contains(ev.relatedTarget)) {
                    uploadDropzone.classList.remove("is-dragover");
                }
            });

            uploadDropzone.addEventListener("drop", function (ev) {
                ev.preventDefault();
                uploadDropzone.classList.remove("is-dragover");
                const files = ev.dataTransfer ? ev.dataTransfer.files : null;
                if (files && files.length > 0) {
                    attachUploadFile(files[0]);
                }
            });
        }

        if (uploadForm) {
            uploadForm.addEventListener("submit", function (ev) {
                const file = uploadFileInput && uploadFileInput.files ? uploadFileInput.files[0] : null;
                if (!file) {
                    ev.preventDefault();
                    showUploadError(t("Choose a Word (.docx) or PDF (.pdf) master offer letter template file."));
                    if (uploadDropzone) uploadDropzone.focus();
                    return;
                }
                const err = validateTemplateFile(file);
                if (err) {
                    ev.preventDefault();
                    showUploadError(err);
                    if (uploadDropzone) uploadDropzone.focus();
                }
            });
        }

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
                openUploadModalWithFile(files[0]);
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
                const title = btn.getAttribute("data-title") || t("Template Preview");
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
                syncChipsForInput("editTemplateEmpType");
                editModal.showModal();
            });
        });
    }
})();
