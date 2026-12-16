(() => {
    const clamp = (val, min, max) => Math.min(max, Math.max(min, val));

    const initCarouselSetup = () => {
        const root = document.querySelector("[data-carousel-setup]");
        if (!root || root.dataset.carouselBound === "true") return;
        root.dataset.carouselBound = "true";

        const dialog = root.querySelector("[data-carousel-dialog]");
        const form = root.querySelector("[data-carousel-form]");
        const openDialog = () => {
            if (dialog instanceof HTMLDialogElement && !dialog.open) dialog.showModal();
        };

        // --- Interactive Photo Crop & Resize Editor ---
        const cropEditor = form?.querySelector("[data-crop-editor]");
        const cropCanvas = cropEditor?.querySelector("[data-crop-canvas]");
        const cropStage = cropEditor?.querySelector(".carousel-crop-stage");
        const cropHint = cropEditor?.querySelector("[data-crop-hint]");
        const cropDims = cropEditor?.querySelector("[data-crop-dims]");
        const panXInput = form?.querySelector("[data-crop-pan-x]");
        const panYInput = form?.querySelector("[data-crop-pan-y]");
        const zoomInput = form?.querySelector("[data-crop-zoom-input]");
        const rotInput = form?.querySelector("[data-crop-rotation]");
        const fitInput = form?.querySelector("[data-crop-fit-input]");
        const modInput = form?.querySelector("[data-crop-modified]");
        const zoomSlider = cropEditor?.querySelector("[data-crop-zoom-slider]");
        const zoomPct = cropEditor?.querySelector("[data-crop-zoom-pct]");
        const sizeSelect = cropEditor?.querySelector("[data-crop-output-size]");
        const fitButtons = cropEditor ? [...cropEditor.querySelectorAll("[data-crop-fit]")] : [];

        const crop = {
            image: null,
            objectUrl: null,
            panX: 0,
            panY: 0,
            zoom: 1,
            rotation: 0,
            fitMode: "cover",
            outputSize: "standard",
            modified: false,
            drag: null
        };

        const computeGeometry = () => {
            if (!crop.image || !cropCanvas) return null;
            const cw = cropCanvas.width;
            const ch = cropCanvas.height;
            const swapped = crop.rotation === 90 || crop.rotation === 270;
            const rw = swapped ? crop.image.naturalHeight : crop.image.naturalWidth;
            const rh = swapped ? crop.image.naturalWidth : crop.image.naturalHeight;
            const baseScale = crop.fitMode === "contain"
                ? Math.min(cw / rw, ch / rh)
                : Math.max(cw / rw, ch / rh);
            const scale = baseScale * crop.zoom;
            const maxX = crop.fitMode === "contain"
                ? Math.max((rw * scale - cw) / 2, cw / 3)
                : Math.max(0, (rw * scale - cw) / 2);
            const maxY = crop.fitMode === "contain"
                ? Math.max((rh * scale - ch) / 2, ch / 3)
                : Math.max(0, (rh * scale - ch) / 2);
            return { cw, ch, rw, rh, scale, maxX, maxY };
        };

        const syncCropInputs = () => {
            if (!cropEditor) return;
            if (panXInput) panXInput.value = crop.panX.toFixed(4);
            if (panYInput) panYInput.value = crop.panY.toFixed(4);
            if (zoomInput) zoomInput.value = crop.zoom.toFixed(3);
            if (rotInput) rotInput.value = String(crop.rotation);
            if (fitInput) fitInput.value = crop.fitMode;
            if (modInput) modInput.value = crop.modified ? "true" : "false";
            if (zoomSlider) {
                zoomSlider.min = crop.fitMode === "contain" ? "0.5" : "1";
                zoomSlider.value = String(crop.zoom);
            }
            if (zoomPct) zoomPct.textContent = `${Math.round(crop.zoom * 100)}%`;
            fitButtons.forEach(btn => btn.classList.toggle("is-active", btn.dataset.cropFit === crop.fitMode));

            if (cropDims) {
                if (crop.outputSize === "compact") cropDims.textContent = "960 × 300 px";
                else if (crop.outputSize === "hd") cropDims.textContent = "1600 × 500 px";
                else if (crop.outputSize === "original" && crop.image) {
                    const swapped = crop.rotation === 90 || crop.rotation === 270;
                    const rw = swapped ? crop.image.naturalHeight : crop.image.naturalWidth;
                    const rh = swapped ? crop.image.naturalWidth : crop.image.naturalHeight;
                    const s = Math.min(1, 1600 / rw, 1200 / rh);
                    cropDims.textContent = `${Math.round(rw * s)} × ${Math.round(rh * s)} px`;
                } else {
                    cropDims.textContent = "1280 × 400 px";
                }
            }
        };

        let previewFrame;
        const scheduleSlidePreview = () => {
            if (previewFrame) return;
            previewFrame = requestAnimationFrame(() => {
                previewFrame = undefined;
                const preview = form?.querySelector("[data-slide-preview]");
                if (!preview) return;
                const card = preview.querySelector("[data-slide-card]");
                const field = name => form.elements.namedItem("Input." + name);
                const layout = field("Layout").value;
                const image = card.querySelector("img");
                const source = field("RemoveImage")?.checked ? "" : crop.image?.src;
                if (source) {
                    const previewSource = layout === "banner" && crop.modified && cropCanvas
                        ? cropCanvas.toDataURL() : source;
                    if (image.getAttribute("src") !== previewSource) image.src = previewSource;
                } else image.removeAttribute("src");
                image.hidden = !source;

                const parts = [
                    [".hero-carousel-badge", field("BadgeText").value],
                    ["h3", field("Title").value],
                    ["p", field("Subtitle").value],
                    [".hero-carousel-cta", field("ActionUrl").value.trim() && field("ActionLabel").value.trim()
                        ? field("ActionLabel").value.trim() + " →" : ""]
                ];
                for (const [selector, value] of parts) {
                    const element = card.querySelector(selector);
                    element.textContent = value.trim();
                    element.hidden = !element.textContent;
                }
                const hasText = parts.some(([, value]) => value.trim());
                card.querySelector(".hero-carousel-overlay").hidden = !hasText;
                card.dataset.layout = layout;
                card.dataset.tone = field("Tone").value;
                card.dataset.focus = field("Focus").value;
                card.classList.toggle("has-photo", Boolean(source));
                card.classList.toggle("is-photo-only", !hasText);
                preview.hidden = !source && !hasText;
                if (cropEditor) cropEditor.hidden = !source || layout !== "banner";
                form.querySelector("[data-slide-focus-wrap]").hidden = layout !== "banner";
            });
        };

        const drawCrop = () => {
            scheduleSlidePreview();
            syncCropInputs();
            if (!cropCanvas || !crop.image) return;
            const ctx = cropCanvas.getContext("2d");
            if (!ctx) return;
            const cw = cropCanvas.width;
            const ch = cropCanvas.height;
            ctx.clearRect(0, 0, cw, ch);
            ctx.fillStyle = "#0f172a";
            ctx.fillRect(0, 0, cw, ch);

            const rad = crop.rotation * Math.PI / 180;
            const iw = crop.image.naturalWidth;
            const ih = crop.image.naturalHeight;

            if (crop.outputSize === "original") {
                const swapped = crop.rotation === 90 || crop.rotation === 270;
                const rw = swapped ? ih : iw;
                const rh = swapped ? iw : ih;
                const s = Math.min(cw / rw, ch / rh);
                ctx.save();
                ctx.translate(cw / 2, ch / 2);
                ctx.rotate(rad);
                ctx.scale(s, s);
                ctx.drawImage(crop.image, -iw / 2, -ih / 2);
                ctx.restore();
                return;
            }

            const g = computeGeometry();
            if (!g) return;

            if (crop.fitMode === "contain") {
                const bgScale = Math.max(cw / g.rw, ch / g.rh) * 1.08;
                ctx.save();
                ctx.filter = "blur(14px)";
                ctx.translate(cw / 2, ch / 2);
                ctx.rotate(rad);
                ctx.scale(bgScale, bgScale);
                ctx.drawImage(crop.image, -iw / 2, -ih / 2);
                ctx.restore();
                ctx.fillStyle = "rgba(15, 23, 42, 0.28)";
                ctx.fillRect(0, 0, cw, ch);
            }

            const dx = crop.panX * g.maxX;
            const dy = crop.panY * g.maxY;
            ctx.save();
            ctx.translate(cw / 2 + dx, ch / 2 + dy);
            ctx.rotate(rad);
            ctx.scale(g.scale, g.scale);
            ctx.drawImage(crop.image, -iw / 2, -ih / 2);
            ctx.restore();
        };

        const resetCrop = (markModified = false) => {
            crop.panX = 0;
            crop.panY = 0;
            crop.zoom = 1;
            crop.rotation = 0;
            crop.fitMode = "cover";
            crop.outputSize = sizeSelect?.value || "standard";
            crop.modified = markModified;
            if (cropHint) cropHint.hidden = false;
            drawCrop();
        };

        let imageRequest = 0;
        const loadImageSrc = src => {
            if (!cropEditor) return;
            const request = ++imageRequest;
            const img = new Image();
            img.onload = () => {
                if (request !== imageRequest) return;
                crop.image = img;
                resetCrop();
            };
            img.src = src;
        };

        const removeImageCheck = form?.querySelector("[data-remove-image]");
        if (cropEditor?.dataset.existingImageUrl && !removeImageCheck?.checked) {
            loadImageSrc(cropEditor.dataset.existingImageUrl);
        }

        if (cropCanvas) {
            cropCanvas.addEventListener("pointerdown", event => {
                if (!crop.image || crop.outputSize === "original") return;
                crop.drag = { x: event.clientX, y: event.clientY, panX: crop.panX, panY: crop.panY };
                cropStage?.classList.add("is-dragging");
                cropCanvas.setPointerCapture(event.pointerId);
            });
            cropCanvas.addEventListener("pointermove", event => {
                if (!crop.drag) return;
                const rect = cropCanvas.getBoundingClientRect();
                const g = computeGeometry();
                if (!g) return;
                const dxCanvas = (event.clientX - crop.drag.x) * (cropCanvas.width / rect.width);
                const dyCanvas = (event.clientY - crop.drag.y) * (cropCanvas.height / rect.height);
                if (g.maxX > 0.5) crop.panX = clamp(crop.drag.panX + dxCanvas / g.maxX, -1, 1);
                if (g.maxY > 0.5) crop.panY = clamp(crop.drag.panY + dyCanvas / g.maxY, -1, 1);
                crop.modified = true;
                if (cropHint) cropHint.hidden = true;
                drawCrop();
            });
            const endDrag = () => {
                crop.drag = null;
                cropStage?.classList.remove("is-dragging");
            };
            cropCanvas.addEventListener("pointerup", endDrag);
            cropCanvas.addEventListener("pointercancel", endDrag);
            cropCanvas.addEventListener("lostpointercapture", endDrag);
        }

        cropEditor?.addEventListener("click", event => {
            const fitBtn = event.target.closest("[data-crop-fit]");
            if (fitBtn) {
                crop.fitMode = fitBtn.dataset.cropFit === "contain" ? "contain" : "cover";
                if (crop.fitMode === "cover" && crop.zoom < 1) crop.zoom = 1;
                crop.panX = 0;
                crop.panY = 0;
                crop.modified = true;
                drawCrop();
                return;
            }
            const alignBtn = event.target.closest("[data-crop-align]");
            if (alignBtn) {
                const pos = alignBtn.dataset.cropAlign;
                crop.panY = pos === "top" ? 1 : pos === "bottom" ? -1 : 0;
                crop.panX = 0;
                crop.modified = true;
                if (cropHint) cropHint.hidden = true;
                drawCrop();
                return;
            }
            const zoomStepBtn = event.target.closest("[data-crop-zoom-step]");
            if (zoomStepBtn) {
                const step = Number(zoomStepBtn.dataset.cropZoomStep) || 0;
                const minZ = crop.fitMode === "contain" ? 0.5 : 1;
                crop.zoom = clamp(Number((crop.zoom + step).toFixed(2)), minZ, 3);
                crop.modified = true;
                drawCrop();
                return;
            }
            if (event.target.closest("[data-crop-rotate]")) {
                crop.rotation = (crop.rotation + 90) % 360;
                crop.panX = 0;
                crop.panY = 0;
                crop.modified = true;
                drawCrop();
                return;
            }
            if (event.target.closest("[data-crop-reset]")) {
                if (sizeSelect) sizeSelect.value = "standard";
                resetCrop(true);
            }
        });

        zoomSlider?.addEventListener("input", () => {
            const minZ = crop.fitMode === "contain" ? 0.5 : 1;
            crop.zoom = clamp(Number(zoomSlider.value) || 1, minZ, 3);
            crop.modified = true;
            drawCrop();
        });

        sizeSelect?.addEventListener("change", () => {
            crop.outputSize = sizeSelect.value || "standard";
            crop.modified = true;
            drawCrop();
        });

        // --- Audience & Schedule Sync ---
        const syncEntireFromDepts = () => {
            if (!form) return;
            const entire = form.querySelector("[data-entire-company]");
            const depts = [...form.querySelectorAll("[data-dept-check]")];
            if (!entire || depts.length === 0) return;
            const checkedCount = depts.filter(d => d.checked).length;
            entire.checked = checkedCount === depts.length;
            entire.indeterminate = checkedCount > 0 && checkedCount < depts.length;
        };

        const applyEntireToDepts = checked => {
            if (!form) return;
            const entire = form.querySelector("[data-entire-company]");
            if (entire) {
                entire.checked = checked;
                entire.indeterminate = false;
            }
            form.querySelectorAll("[data-dept-check]").forEach(d => {
                d.checked = checked;
            });
        };

        const syncFormControls = () => {
            if (!form) return;
            const sched = form.querySelector("input[name='Input.StartMode'][value='schedule']")?.checked;
            const startWrap = form.querySelector("[data-start-input-wrap]");
            if (startWrap) startWrap.hidden = !sched;

            const preset = form.querySelector("[data-duration-preset]")?.value;
            const endWrap = form.querySelector("[data-end-input-wrap]");
            if (endWrap) endWrap.hidden = preset !== "custom";

            syncEntireFromDepts();
            scheduleSlidePreview();
        };

        let announcements = [];
        if (form?.dataset.announcementsJson) {
            try { announcements = JSON.parse(form.dataset.announcementsJson) || []; } catch { announcements = []; }
        }

        const applyAnnouncement = id => {
            if (!form || !id) return;
            const picked = announcements.find(a => a.id === id);
            if (!picked) return;
            const setVal = (selector, val) => {
                const el = form.querySelector(selector);
                if (el) el.value = val ?? "";
            };
            setVal("[name='Input.Title']", picked.title);
            setVal("[name='Input.Subtitle']", picked.subtitle);
            setVal("[name='Input.BadgeText']", picked.category === "Info" ? (form.dataset.labelAnnouncementBadge || "Announcement") : picked.category);
            setVal("[name='Input.Tone']", picked.tone || "brand");
            setVal("[name='Input.ActionLabel']", form.dataset.labelReadAnnouncement || "Read announcement");
            setVal("[name='Input.ActionUrl']", picked.linkUrl);

            if (picked.entireCompany) {
                applyEntireToDepts(true);
            } else {
                const targetSet = new Set((picked.departmentIds || []).map(Number));
                form.querySelectorAll("[data-dept-check]").forEach(d => {
                    d.checked = targetSet.has(Number(d.value));
                });
                syncEntireFromDepts();
            }

            if (picked.startsAtLocal) {
                const schedRadio = form.querySelector("input[name='Input.StartMode'][value='schedule']");
                if (schedRadio) schedRadio.checked = true;
                setVal("[name='Input.StartsAtLocal']", picked.startsAtLocal);
            } else {
                const nowRadio = form.querySelector("input[name='Input.StartMode'][value='now']");
                if (nowRadio) nowRadio.checked = true;
            }
            if (picked.endsAtLocal) {
                setVal("[name='Input.DurationPreset']", "custom");
                setVal("[name='Input.EndsAtLocal']", picked.endsAtLocal);
            } else {
                setVal("[name='Input.DurationPreset']", "forever");
                setVal("[name='Input.EndsAtLocal']", "");
            }
            syncFormControls();
        };

        root.addEventListener("click", event => {
            if (event.target.closest("[data-open-carousel-editor]")) {
                if (form && !location.search.includes("editId=") && !location.search.includes("fromAnnouncement=")) {
                    form.reset();
                    const idField = form.querySelector("input[name='Input.Id']");
                    if (idField) idField.value = "";
                    const picker = form.querySelector("[data-announcement-picker]");
                    if (picker) picker.value = "";
                    imageRequest++;
                    crop.image = null;
                    if (crop.objectUrl) { URL.revokeObjectURL(crop.objectUrl); crop.objectUrl = null; }
                    if (cropEditor) cropEditor.hidden = true;
                    resetCrop(false);
                    applyEntireToDepts(true);
                    syncFormControls();
                }
                openDialog();
                return;
            }
            if (event.target.closest("[data-close-carousel-dialog]")) {
                if (dialog instanceof HTMLDialogElement) dialog.close();
            }
        });

        if (dialog instanceof HTMLDialogElement && dialog.dataset.openOnLoad === "true") {
            openDialog();
        }

        if (form) {
            form.addEventListener("submit", () => syncCropInputs());
            form.addEventListener("input", scheduleSlidePreview);
            form.addEventListener("change", event => {
                scheduleSlidePreview();
                const target = event.target;
                if (target.matches("[data-entire-company]")) {
                    applyEntireToDepts(Boolean(target.checked));
                    return;
                }
                if (target.matches("[data-dept-check]")) {
                    syncEntireFromDepts();
                    return;
                }
                if (target.matches("[data-announcement-picker]")) {
                    applyAnnouncement(target.value);
                    return;
                }
                if (target.matches("[data-remove-image]")) {
                    if (cropEditor) {
                        const removing = Boolean(target.checked);
                        cropEditor.hidden = removing;
                        if (!removing && !crop.image && cropEditor.dataset.existingImageUrl) {
                            loadImageSrc(cropEditor.dataset.existingImageUrl);
                        }
                    }
                    return;
                }
                if (target.matches("[data-start-mode], [data-duration-preset]")) {
                    syncFormControls();
                }
                if (target.matches("[data-carousel-file]")) {
                    const file = target.files?.[0];
                    if (file && cropEditor) {
                        if (crop.objectUrl) URL.revokeObjectURL(crop.objectUrl);
                        crop.image = null;
                        crop.objectUrl = URL.createObjectURL(file);
                        const removeCheck = form.querySelector("[data-remove-image]");
                        if (removeCheck) removeCheck.checked = false;
                        loadImageSrc(crop.objectUrl);
                    }
                }
            });
            syncFormControls();
        }

        const preview = root.querySelector("[data-preview-carousel]");
        if (preview) {
            const slides = [...preview.querySelectorAll("[data-preview-slide]")];
            const dots = [...preview.querySelectorAll("[data-preview-dot]")];
            if (slides.length > 1) {
                let idx = 0;
                const show = next => {
                    idx = ((next % slides.length) + slides.length) % slides.length;
                    slides.forEach((s, i) => s.classList.toggle("is-current", i === idx));
                    dots.forEach((d, i) => d.classList.toggle("is-current", i === idx));
                };
                preview.querySelector("[data-preview-prev]")?.addEventListener("click", () => show(idx - 1));
                preview.querySelector("[data-preview-next]")?.addEventListener("click", () => show(idx + 1));
                dots.forEach(d => d.addEventListener("click", () => show(Number(d.dataset.previewDot) || 0)));
            }
        }
    };

    initCarouselSetup();
    document.addEventListener("hrms:page-ready", initCarouselSetup);
})();
