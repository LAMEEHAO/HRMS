(() => {
    const initialize = () => {
        const tabBar = document.querySelector('[data-interview-tabs]');
        if (tabBar && !tabBar.dataset.interviewBound) {
            tabBar.dataset.interviewBound = 'true';
            const activateTab = (targetName) => {
                if (!targetName) return;
                document.querySelectorAll('[data-tab-target]').forEach(btn => {
                    const active = btn.dataset.tabTarget === targetName;
                    btn.classList.toggle('is-active', active);
                    btn.setAttribute('aria-selected', active ? 'true' : 'false');
                });
                document.querySelectorAll('[data-tab-panel]').forEach(panel => {
                    const active = panel.dataset.tabPanel === targetName;
                    panel.classList.toggle('is-active', active);
                });
                try {
                    const url = new URL(window.location.href);
                    url.searchParams.set('Tab', targetName);
                    window.history.replaceState({}, '', url.toString());
                } catch {}
            };
            tabBar.addEventListener('click', event => {
                const btn = event.target.closest('[data-tab-target]');
                if (btn) activateTab(btn.dataset.tabTarget);
            });
            document.querySelectorAll('[data-switch-tab]').forEach(btn => {
                btn.addEventListener('click', () => {
                    activateTab(btn.dataset.switchTab);
                    tabBar.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
                });
            });
            if (document.querySelector('[data-tab-panel="scorecard"] .input-validation-error')) {
                activateTab('scorecard');
            } else if (document.querySelector('[data-tab-panel="decision"] .input-validation-error')) {
                activateTab('decision');
            }
        }
        document.querySelectorAll('[data-next-round="true"]:not([data-interview-bound])').forEach(select=>{
            select.dataset.interviewBound='true';
            select.addEventListener('change',()=>{select.form.querySelector('[name="Schedule.RoundNo"]').value=select.selectedOptions[0]?.dataset.round||'1';});
        });
        document.querySelectorAll('[data-scorecard]:not([data-interview-bound])').forEach(form => {
            form.dataset.interviewBound = 'true';
            const update = () => {
                let sum = 0, weight = 0;
                form.querySelectorAll('[data-criterion]').forEach(item => {
                    const rating = item.querySelector('[data-rating]');
                    const omitted = item.querySelector('[data-not-assessed]')?.checked;
                    if (omitted) rating.value = '';
                    const score = Number(rating.value), w = Number(item.dataset.weight);
                    if (!omitted && score >= 1 && score <= 5 && w > 0) { sum += score * w; weight += w; }
                });
                form.querySelector('[data-score-average]').textContent = weight ? (sum / weight).toFixed(2) + ' / 5' : t('Not assessed');
            };
            form.addEventListener('change', update); update();
        });
        document.querySelectorAll('[data-template-form]:not([data-interview-bound])').forEach(form => {
            form.dataset.interviewBound = 'true';
            const container = form.querySelector('[data-template-criteria]');
            const reindex = () => container.querySelectorAll('[data-template-criterion]').forEach((item, n) => {
                item.querySelectorAll('[name]').forEach(control => control.name = control.name.replace(/Input\.Criteria\[\d+\]/, `Input.Criteria[${n}]`));
                item.querySelectorAll('[id]').forEach(control => control.id = control.id.replace(/Input_Criteria_\d+__/, `Input_Criteria_${n}__`));
                item.querySelectorAll('[data-valmsg-for]').forEach(control => control.dataset.valmsgFor = control.dataset.valmsgFor.replace(/Input\.Criteria\[\d+\]/, `Input.Criteria[${n}]`));
            });
            form.addEventListener('click', event => {
                const remove = event.target.closest('[data-remove-criterion]');
                if (remove && container.children.length > 1) { remove.closest('[data-template-criterion]').remove(); reindex(); }
                if (event.target.closest('[data-add-criterion]') && container.children.length < 20) {
                    const clone = container.firstElementChild.cloneNode(true);
                    clone.querySelectorAll('input,textarea').forEach(control => {
                        if (control.matches('[data-criterion-key]')) control.value = crypto.randomUUID().replaceAll('-', '');
                        else if (control.type === 'checkbox') control.checked = control.name.endsWith('.Required');
                        else if (control.type !== 'hidden') control.value = control.type === 'number' ? '1' : '';
                        control.classList.remove('input-validation-error'); control.removeAttribute('aria-invalid');
                    });
                    clone.querySelectorAll('[data-valmsg-for]').forEach(message => message.textContent = '');
                    container.append(clone); reindex(); clone.querySelector('input:not([type=hidden])').focus();
                }
            });
        });
        document.querySelectorAll('[data-cv-preview]:not([data-interview-bound])').forEach(details => {
            details.dataset.interviewBound = 'true';
            details.addEventListener('toggle', async () => {
                if (!details.open || details.dataset.loaded) return;
                details.dataset.loaded = 'true';
                const status = details.querySelector('[data-cv-status]'); status.textContent = t('Checking and loading document…');
                try {
                    const response = await fetch(details.dataset.cvUrl, { credentials: 'same-origin', cache: 'no-store' });
                    if (!response.ok || response.redirected) {
                        const messages = { 404:t('The document file is missing.'), 403:t('You no longer have access to this CV.'), 409:t('Document integrity verification failed.'), 503:t('The document is quarantined or scanning is unavailable. Contact your administrator.') };
                        throw new Error(messages[response.status] || t('Document access is unavailable. Sign in again or contact your administrator.'));
                    }
                    const type = response.headers.get('Content-Type')?.split(';')[0];
                    if (!['application/pdf','image/jpeg','image/png'].includes(type)) throw new Error(t('Preview is unavailable for this file type. Use Download CV.'));
                    const url = URL.createObjectURL(await response.blob());
                    const preview = document.createElement(type === 'application/pdf' ? 'iframe' : 'img');
                    preview.src = url; preview.title = t('Candidate CV'); preview.alt = t('Candidate CV');
                    details.querySelector('[data-cv-content]').replaceChildren(preview); status.textContent = '';
                    const observer = new MutationObserver(() => { if (!details.isConnected) { URL.revokeObjectURL(url); observer.disconnect(); } });
                    observer.observe(document.body, {childList:true,subtree:true});
                } catch (error) { status.textContent = error.message; status.setAttribute('role','alert'); }
            });
        });
        const form = document.getElementById('availabilityBuilderForm');
        if (form && !form.dataset.interviewBound) {
            form.dataset.interviewBound = 'true';
            const startTimeInput = document.getElementById('availStartTime');
            const endTimeInput = document.getElementById('availEndTime');
            const durationSelect = document.getElementById('availSlotDuration');
            const previewHeading = document.getElementById('slotPreviewHeading');
            const previewContainer = document.getElementById('slotPreviewPills');
            
            const updatePreview = () => {
                if (!startTimeInput || !endTimeInput || !previewContainer) return;
                const startVal = startTimeInput.value;
                const endVal = endTimeInput.value;
                const duration = Math.max(15, parseInt(durationSelect?.value || '30', 10) || 30);
                if (previewHeading) {
                    previewHeading.textContent = t('Partitioned {0}-min slots preview:', duration);
                }
                previewContainer.innerHTML = '';
                if (!startVal || !endVal) return;
                
                const [startH, startM] = startVal.split(':').map(Number);
                const [endH, endM] = endVal.split(':').map(Number);
                let startMinutes = startH * 60 + startM;
                const endMinutes = endH * 60 + endM;
                
                if (endMinutes <= startMinutes) {
                    previewContainer.innerHTML = '<span style="color:#b62323;"></span>'; previewContainer.firstChild.textContent = t('End time must be after start time');
                    return;
                }
                
                let count = 0;
                while (startMinutes + duration <= endMinutes) {
                    count++;
                    const sH = String(Math.floor(startMinutes / 60)).padStart(2, '0');
                    const sM = String(startMinutes % 60).padStart(2, '0');
                    const nextMinutes = startMinutes + duration;
                    const eH = String(Math.floor(nextMinutes / 60)).padStart(2, '0');
                    const eM = String(nextMinutes % 60).padStart(2, '0');
                    
                    const pill = document.createElement('span');
                    pill.className = 'slot-pill available';
                    pill.style.cssText = 'padding:0.25rem 0.5rem; font-size:0.8rem; background:#e6f4ea; border:1px solid #b7e1cd; color:#137333; border-radius:6px;';
                    pill.textContent = `${sH}:${sM} - ${eH}:${eM}`;
                    previewContainer.appendChild(pill);
                    startMinutes = nextMinutes;
                }
                if (count === 0) {
                    previewContainer.innerHTML = '<span style="color:#b62323;"></span>'; previewContainer.firstChild.textContent = t('Window must be at least {0} minutes', duration);
                }
            };
            
            startTimeInput?.addEventListener('input', updatePreview);
            endTimeInput?.addEventListener('input', updatePreview);
            durationSelect?.addEventListener('change', updatePreview);
            updatePreview();
        }
        // Injected CSS helper for immediate styling fidelity (even with cached stylesheets)
        if (!document.getElementById('hrmsDayModalStyles')) {
            const style = document.createElement('style');
            style.id = 'hrmsDayModalStyles';
            style.textContent = `
                .cal-modal-backdrop {
                    position: fixed !important;
                    top: 0 !important; left: 0 !important; right: 0 !important; bottom: 0 !important;
                    background: rgba(15, 23, 42, 0.5) !important;
                    backdrop-filter: blur(4px) !important;
                    -webkit-backdrop-filter: blur(4px) !important;
                    z-index: 99999 !important;
                    display: none;
                    align-items: center !important;
                    justify-content: center !important;
                    padding: 1.25rem !important;
                    opacity: 0 !important;
                    visibility: hidden !important;
                    pointer-events: none !important;
                    transition: opacity 0.2s cubic-bezier(0.16, 1, 0.3, 1), visibility 0.2s cubic-bezier(0.16, 1, 0.3, 1) !important;
                }
                .cal-modal-backdrop.is-open {
                    display: flex !important;
                    opacity: 1 !important;
                    visibility: visible !important;
                    pointer-events: auto !important;
                }
                .cal-modal-dialog {
                    background: var(--card-bg, #ffffff) !important;
                    border-radius: 16px !important;
                    box-shadow: 0 20px 45px -10px rgba(0, 0, 0, 0.25), 0 0 1px 1px rgba(0, 0, 0, 0.05) !important;
                    border: 1px solid var(--border-color, #e2e5ed) !important;
                    width: 100% !important;
                    max-width: 600px !important;
                    max-height: 88vh !important;
                    display: flex !important;
                    flex-direction: column !important;
                    overflow: hidden !important;
                    transform: translateY(14px) scale(0.97) !important;
                    transition: transform 0.22s cubic-bezier(0.16, 1, 0.3, 1) !important;
                }
                .cal-modal-backdrop.is-open .cal-modal-dialog {
                    transform: translateY(0) scale(1) !important;
                }
                .cal-modal-header {
                    display: flex !important;
                    justify-content: space-between !important;
                    align-items: flex-start !important;
                    padding: 1.25rem 1.5rem 1rem !important;
                    border-bottom: 1px solid var(--border-color, #e2e5ed) !important;
                    background: var(--surface-subtle, #fafbfd) !important;
                }
                .cal-modal-title {
                    margin: 0.2rem 0 0 !important;
                    font-size: 1.25rem !important;
                    font-weight: 700 !important;
                    color: var(--text-color, #1e293b) !important;
                }
                .cal-modal-close-btn {
                    background: transparent !important;
                    border: none !important;
                    font-size: 1.75rem !important;
                    line-height: 1 !important;
                    color: var(--text-muted, #64748b) !important;
                    cursor: pointer !important;
                    padding: 0.2rem 0.5rem !important;
                    border-radius: 6px !important;
                }
                .cal-modal-close-btn:hover {
                    color: var(--text-color, #0f172a) !important;
                    background: rgba(0, 0, 0, 0.06) !important;
                }
                .cal-modal-body {
                    padding: 1.25rem 1.5rem !important;
                    overflow-y: auto !important;
                    display: flex !important;
                    flex-direction: column !important;
                    gap: 1.25rem !important;
                }
                .cal-modal-summary { display: flex !important; flex-wrap: wrap !important; gap: 0.6rem !important; }
                .cal-summary-pill {
                    display: inline-flex !important;
                    align-items: center !important;
                    gap: 0.4rem !important;
                    padding: 0.4rem 0.75rem !important;
                    border-radius: 999px !important;
                    font-size: 0.82rem !important;
                    font-weight: 600 !important;
                }
                .cal-summary-pill.open { background: #e6f4ea !important; color: #137333 !important; border: 1px solid #b7e1cd !important; }
                .cal-summary-pill.booked { background: #e8f0fe !important; color: #1a73e8 !important; border: 1px solid #c2e7ff !important; }
                .cal-modal-section { display: flex !important; flex-direction: column !important; gap: 0.6rem !important; }
                .cal-section-heading {
                    margin: 0 !important;
                    font-size: 0.9rem !important;
                    font-weight: 700 !important;
                    text-transform: uppercase !important;
                    letter-spacing: 0.03em !important;
                    color: var(--text-muted, #475569) !important;
                    display: flex !important;
                    align-items: center !important;
                    gap: 0.45rem !important;
                }
                .cal-booked-list { display: flex !important; flex-direction: column !important; gap: 0.6rem !important; }
                .cal-booked-card {
                    display: flex !important;
                    justify-content: space-between !important;
                    align-items: center !important;
                    padding: 0.85rem 1rem !important;
                    background: #f8fafd !important;
                    border: 1px solid #d0e1fd !important;
                    border-radius: 10px !important;
                    gap: 0.75rem !important;
                }
                .cal-booked-info { display: flex !important; flex-direction: column !important; gap: 0.2rem !important; min-width: 0 !important; }
                .cal-booked-time { font-size: 0.82rem !important; font-weight: 700 !important; color: #174ea6 !important; }
                .cal-booked-candidate { font-size: 0.95rem !important; font-weight: 600 !important; color: var(--text-color, #1e293b) !important; }
                .cal-booked-meta { font-size: 0.8rem !important; color: var(--text-muted, #64748b) !important; }
                .cal-booked-action .company-primary-button { font-size: 0.82rem !important; padding: 0.4rem 0.75rem !important; white-space: nowrap !important; text-decoration: none !important; }
                .cal-available-grid {
                    display: grid !important;
                    grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)) !important;
                    gap: 0.5rem !important;
                }
                .cal-available-chip {
                    padding: 0.5rem 0.65rem !important;
                    background: #e6f4ea !important;
                    border: 1px solid #b7e1cd !important;
                    border-radius: 8px !important;
                    text-align: center !important;
                    font-size: 0.85rem !important;
                    font-weight: 600 !important;
                    color: #0d652d !important;
                    display: flex !important;
                    flex-direction: column !important;
                    gap: 0.15rem !important;
                }
                .cal-available-chip small { font-size: 0.7rem !important; font-weight: 500 !important; color: #137333 !important; }
                .cal-past-chip {
                    padding: 0.5rem 0.65rem !important;
                    background: #f1f3f4 !important;
                    border: 1px solid #dadce0 !important;
                    border-radius: 8px !important;
                    text-align: center !important;
                    font-size: 0.85rem !important;
                    font-weight: 600 !important;
                    color: #5f6368 !important;
                    display: flex !important;
                    flex-direction: column !important;
                    gap: 0.15rem !important;
                }
                .cal-past-chip small { font-size: 0.7rem !important; font-weight: 400 !important; color: #80868b !important; }
                .cal-modal-empty {
                    text-align: center !important;
                    padding: 1.5rem 1rem !important;
                    background: var(--surface-muted, #f8f9fa) !important;
                    border-radius: 12px !important;
                    border: 1px dashed var(--border-color, #dce1eb) !important;
                }
                .cal-empty-icon { font-size: 2rem !important; margin-bottom: 0.5rem !important; }
                .cal-modal-footer {
                    display: flex !important;
                    justify-content: space-between !important;
                    align-items: center !important;
                    padding: 1rem 1.5rem !important;
                    border-top: 1px solid var(--border-color, #e2e5ed) !important;
                    background: var(--surface-subtle, #fafbfd) !important;
                    gap: 0.75rem !important;
                }
                @media (max-width: 600px) {
                    .cal-modal-dialog { max-width: 95vw !important; max-height: 90vh !important; }
                    .cal-modal-header, .cal-modal-body, .cal-modal-footer { padding: 1rem !important; }
                    .cal-modal-footer { flex-direction: column !important; align-items: stretch !important; }
                    .cal-modal-footer button { width: 100% !important; }
                }
            `;
            document.head.appendChild(style);
        }

        const getOrCreateDayModal = () => {
            let modal = document.getElementById('calendarDayModal');
            if (!modal) {
                modal = document.createElement('div');
                modal.id = 'calendarDayModal';
                modal.className = 'cal-modal-backdrop';
                modal.setAttribute('aria-hidden', 'true');
                modal.setAttribute('role', 'dialog');
                modal.setAttribute('aria-modal', 'true');
                modal.setAttribute('aria-labelledby', 'calModalDateTitle');
                const esc = value => String(value).replace(/[&<>"']/g, ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[ch]);
                modal.innerHTML = `
                    <div class="cal-modal-dialog">
                        <div class="cal-modal-header">
                            <div>
                                <span class="eyebrow" style="text-transform:uppercase; font-size:0.75rem; letter-spacing:0.04em; color:var(--text-muted,#64748b);">${esc(t('Day Schedule & Details'))}</span>
                                <h3 id="calModalDateTitle" class="cal-modal-title">${esc(t('Selected Date'))}</h3>
                            </div>
                            <button type="button" class="cal-modal-close-btn" id="calModalCloseBtn" aria-label="${esc(t('Close dialog'))}">&times;</button>
                        </div>
                        <div class="cal-modal-body">
                            <div class="cal-modal-summary" id="calModalSummary">
                                <span class="cal-summary-pill open" id="calModalOpenBadge">
                                    <span class="legend-dot available"></span>
                                    <span id="calModalOpenText">${esc(t('{0} Open Slots', 0))}</span>
                                </span>
                                <span class="cal-summary-pill booked" id="calModalBookedBadge">
                                    <span class="legend-dot booked"></span>
                                    <span id="calModalBookedText">${esc(t('{0} Confirmed Interviews', 0))}</span>
                                </span>
                            </div>
                            <div class="cal-modal-section" id="calModalBookedSection" style="display:none;">
                                <h4 class="cal-section-heading">
                                    <span class="legend-dot booked"></span> ${esc(t('Scheduled & Confirmed Interviews'))}
                                </h4>
                                <div id="calModalBookedList" class="cal-booked-list"></div>
                            </div>
                            <div class="cal-modal-section" id="calModalAvailableSection" style="display:none;">
                                <h4 class="cal-section-heading">
                                    <span class="legend-dot available"></span> ${esc(t('Available Interview Slots (30 mins)'))}
                                </h4>
                                <div id="calModalAvailableGrid" class="cal-available-grid"></div>
                            </div>
                            <div class="cal-modal-section" id="calModalPastSection" style="display:none;">
                                <h4 class="cal-section-heading">
                                    <span class="legend-dot past"></span> ${esc(t('Past Slots'))}
                                </h4>
                                <div id="calModalPastGrid" class="cal-available-grid"></div>
                            </div>
                            <div id="calModalEmptyState" class="cal-modal-empty" style="display:none;">
                                <div class="cal-empty-icon">&#128197;</div>
                                <p style="margin:0 0 0.4rem; font-weight:600;">${esc(t('No interviews or availability slots on this day.'))}</p>
                                <p class="interview-muted" style="margin:0;">${esc(t('You can declare available hours for this date so candidates can book online slots.'))}</p>
                            </div>
                        </div>
                        <div class="cal-modal-footer">
                            <button type="button" class="dashboard-button company-primary-button" id="calModalAddAvailBtn">
                                + ${esc(t('Add availability on this date'))}
                            </button>
                            <button type="button" class="dashboard-button company-cancel-button" id="calModalCloseBtn2">
                                ${esc(t('Close'))}
                            </button>
                        </div>
                    </div>
                `;
                document.body.appendChild(modal);
            }
            return modal;
        };

        const calendarContainer = document.querySelector('.calendar-month-grid');
        if (calendarContainer) {
            const readMonthData = () => {
                const dataStore = document.getElementById('calendarMonthDataStore');
                if (dataStore && dataStore.value) {
                    try {
                        const parsed = JSON.parse(dataStore.value);
                        if (Array.isArray(parsed) && parsed.length > 0) {
                            return new Map(parsed.map(d => [d.date, d]));
                        }
                    } catch (e) {
                        console.error('Failed to parse calendarMonthDataStore', e);
                    }
                }
                const dataScript = document.getElementById('calendarMonthData');
                if (dataScript && dataScript.textContent) {
                    try {
                        const parsed = JSON.parse(dataScript.textContent);
                        if (Array.isArray(parsed) && parsed.length > 0) {
                            return new Map(parsed.map(d => [d.date, d]));
                        }
                    } catch (e) {
                        console.error('Failed to parse calendarMonthData', e);
                    }
                }
                const map = new Map();
                document.querySelectorAll('.calendar-day-cell[data-cal-date]').forEach(cell => {
                    const date = cell.dataset.calDate;
                    if (!date) return;
                    let slots = [];
                    if (cell.dataset.slots) {
                        try {
                            slots = JSON.parse(cell.dataset.slots);
                        } catch (e) {
                            console.error('Failed to parse cell.dataset.slots for', date, e);
                        }
                    }
                    const openCount = parseInt(cell.dataset.openCount, 10) || 0;
                    const bookedCount = parseInt(cell.dataset.bookedCount, 10) || 0;
                    const totalSlots = parseInt(cell.dataset.totalSlots, 10) || (openCount + bookedCount);
                    const dayFormatted = cell.dataset.dayFormatted || date;
                    map.set(date, {
                        date,
                        dayFormatted,
                        openCount,
                        bookedCount,
                        totalSlots,
                        slots
                    });
                });
                return map;
            };

            const dataByDate = readMonthData();

            const getDayData = (dateStr) => {
                let dayData = dataByDate.get(dateStr);
                if (!dayData || !dayData.slots || dayData.slots.length === 0) {
                    const cell = document.querySelector(`.calendar-day-cell[data-cal-date="${dateStr}"]`);
                    if (cell) {
                        let slots = [];
                        if (cell.dataset.slots) {
                            try {
                                slots = JSON.parse(cell.dataset.slots);
                            } catch (e) {
                                console.error('Failed to parse cell.dataset.slots', e);
                            }
                        }
                        const openCount = parseInt(cell.dataset.openCount, 10) || 0;
                        const bookedCount = parseInt(cell.dataset.bookedCount, 10) || 0;
                        const totalSlots = parseInt(cell.dataset.totalSlots, 10) || (openCount + bookedCount);
                        const dayFormatted = cell.dataset.dayFormatted || dateStr;

                        dayData = {
                            date: dateStr,
                            dayFormatted,
                            openCount,
                            bookedCount,
                            totalSlots,
                            slots
                        };
                        dataByDate.set(dateStr, dayData);
                    }
                }
                return dayData;
            };

            const inspector = document.getElementById('calendarDayInspector');
            const titleDate = inspector?.querySelector('.inspector-date-display');
            const summaryBadge = document.getElementById('inspectorSummaryBadge');
            const slotsContainer = document.getElementById('inspectorSlotsContainer');

            let currentSelectedDate = null;
            const initialCell = calendarContainer.querySelector('.calendar-day-cell.is-selected')
                || calendarContainer.querySelector('.calendar-day-cell.is-today')
                || calendarContainer.querySelector('.calendar-day-cell');
            if (initialCell?.dataset.calDate) {
                currentSelectedDate = initialCell.dataset.calDate;
            }

            const closeDayModal = () => {
                const dayModal = document.getElementById('calendarDayModal');
                if (!dayModal) return;
                dayModal.classList.remove('is-open');
                dayModal.setAttribute('aria-hidden', 'true');
                document.body.style.overflow = '';
            };

            const openDayModal = (dateStr) => {
                const dayModal = getOrCreateDayModal();
                currentSelectedDate = dateStr;

                const dayData = getDayData(dateStr) || {
                    date: dateStr,
                    dayFormatted: dateStr,
                    openCount: 0,
                    bookedCount: 0,
                    totalSlots: 0,
                    slots: []
                };

                const modalDateTitle = dayModal.querySelector('#calModalDateTitle');
                const modalOpenText = dayModal.querySelector('#calModalOpenText');
                const modalBookedText = dayModal.querySelector('#calModalBookedText');
                const modalBookedSection = dayModal.querySelector('#calModalBookedSection');
                const modalBookedList = dayModal.querySelector('#calModalBookedList');
                const modalAvailableSection = dayModal.querySelector('#calModalAvailableSection');
                const modalAvailableGrid = dayModal.querySelector('#calModalAvailableGrid');
                const modalPastSection = dayModal.querySelector('#calModalPastSection');
                const modalPastGrid = dayModal.querySelector('#calModalPastGrid');
                const modalEmptyState = dayModal.querySelector('#calModalEmptyState');

                if (modalDateTitle) modalDateTitle.textContent = dayData.dayFormatted || dateStr;

                const openCount = dayData.openCount || 0;
                const bookedCount = dayData.bookedCount || 0;

                if (modalOpenText) {
                    modalOpenText.textContent = openCount === 1 ? t('{0} Open Slot', openCount) : t('{0} Open Slots', openCount);
                }
                if (modalBookedText) {
                    modalBookedText.textContent = bookedCount === 1 ? t('{0} Confirmed Interview', bookedCount) : t('{0} Confirmed Interviews', bookedCount);
                }

                const slots = dayData.slots || [];
                const bookedSlots = slots.filter(s => s.isBooked);
                const availableSlots = slots.filter(s => !s.isBooked && !s.isPast);
                const pastSlots = slots.filter(s => !s.isBooked && s.isPast);

                // Booked interviews list
                if (modalBookedList && modalBookedSection) {
                    modalBookedList.innerHTML = '';
                    if (bookedSlots.length > 0) {
                        modalBookedSection.style.display = 'flex';
                        bookedSlots.forEach(s => {
                            const card = document.createElement('div');
                            card.className = 'cal-booked-card';

                            const info = document.createElement('div');
                            info.className = 'cal-booked-info';

                            const time = document.createElement('span');
                            time.className = 'cal-booked-time';
                            const durLabel = s.durationMinutes ? t('{0} mins', s.durationMinutes) : t('Booked');
                            time.textContent = s.end ? `${s.start} – ${s.end} (${durLabel})` : s.start;
                            info.appendChild(time);

                            const cand = document.createElement('span');
                            cand.className = 'cal-booked-candidate';
                            cand.textContent = `${s.candidateName || t('Candidate')}${s.roundNo ? ` · ${t('Round {0}', s.roundNo)}` : ''}`;
                            info.appendChild(cand);

                            if (s.vacancyTitle) {
                                const meta = document.createElement('span');
                                meta.className = 'cal-booked-meta';
                                meta.textContent = s.vacancyTitle;
                                info.appendChild(meta);
                            }
                            card.appendChild(info);

                            if (s.detailUrl) {
                                const action = document.createElement('div');
                                action.className = 'cal-booked-action';
                                const link = document.createElement('a');
                                link.href = s.detailUrl;
                                link.className = 'dashboard-button company-primary-button';
                                link.textContent = t('View & Score');
                                action.appendChild(link);
                                card.appendChild(action);
                            }
                            modalBookedList.appendChild(card);
                        });
                    } else {
                        modalBookedSection.style.display = 'none';
                    }
                }

                // Available slots grid
                if (modalAvailableGrid && modalAvailableSection) {
                    modalAvailableGrid.innerHTML = '';
                    if (availableSlots.length > 0) {
                        modalAvailableSection.style.display = 'flex';
                        availableSlots.forEach(s => {
                            const chip = document.createElement('div');
                            chip.className = 'cal-available-chip';
                            const span = document.createElement('span');
                            span.textContent = s.end ? `${s.start} – ${s.end}` : s.start;
                            const small = document.createElement('small');
                            small.textContent = t('Available · {0}m', s.durationMinutes || 30);
                            chip.appendChild(span);
                            chip.appendChild(small);
                            modalAvailableGrid.appendChild(chip);
                        });
                    } else {
                        modalAvailableSection.style.display = 'none';
                    }
                }

                // Past slots grid
                if (modalPastGrid && modalPastSection) {
                    modalPastGrid.innerHTML = '';
                    if (pastSlots.length > 0) {
                        modalPastSection.style.display = 'flex';
                        pastSlots.forEach(s => {
                            const chip = document.createElement('div');
                            chip.className = 'cal-past-chip';
                            const span = document.createElement('span');
                            span.textContent = s.end ? `${s.start} – ${s.end}` : s.start;
                            const small = document.createElement('small');
                            small.textContent = t('Past slot');
                            chip.appendChild(span);
                            chip.appendChild(small);
                            modalPastGrid.appendChild(chip);
                        });
                    } else {
                        modalPastSection.style.display = 'none';
                    }
                }

                // Empty day state
                if (modalEmptyState) {
                    modalEmptyState.style.display = (slots.length === 0 && openCount === 0 && bookedCount === 0) ? 'block' : 'none';
                }

                dayModal.classList.add('is-open');
                dayModal.setAttribute('aria-hidden', 'false');
                document.body.style.overflow = 'hidden';
            };

            const selectDay = (dateStr) => {
                currentSelectedDate = dateStr;

                calendarContainer.querySelectorAll('.calendar-day-cell').forEach(cell => {
                    const match = cell.dataset.calDate === dateStr;
                    cell.classList.toggle('is-selected', match);
                    if (match) cell.setAttribute('aria-current', 'date');
                    else cell.removeAttribute('aria-current');
                });

                const dayData = getDayData(dateStr);
                if (!dayData || !inspector || !slotsContainer) return;

                if (titleDate) titleDate.textContent = dayData.dayFormatted;
                if (summaryBadge) {
                    summaryBadge.textContent = t('{0} total slots ({1} available, {2} booked)', dayData.totalSlots, dayData.openCount, dayData.bookedCount);
                }

                slotsContainer.innerHTML = '';
                if (!dayData.slots || dayData.slots.length === 0) {
                    const emptyP = document.createElement('p');
                    emptyP.className = 'interview-muted';
                    emptyP.id = 'inspectorEmptyMsg';
                    emptyP.textContent = t('No availability blocks or scheduled interviews on this date. Click on another day or configure availability windows above.');
                    slotsContainer.appendChild(emptyP);
                    return;
                }

                dayData.slots.forEach(slot => {
                    if (slot.isBooked) {
                        const a = document.createElement('a');
                        a.className = 'slot-pill booked';
                        if (slot.detailUrl) a.href = slot.detailUrl;
                        a.title = t('Click to view interview details and scorecard');

                        const strong = document.createElement('strong');
                        strong.textContent = `${slot.start} – ${slot.end}`;
                        a.appendChild(strong);

                        const span = document.createElement('span');
                        span.className = 'pill-candidate';
                        span.textContent = `${slot.candidateName || t('Candidate')} (${t('R{0}', slot.roundNo || 1)})`;
                        a.appendChild(span);

                        if (slot.vacancyTitle) {
                            const small = document.createElement('small');
                            small.className = 'pill-vacancy';
                            small.textContent = slot.vacancyTitle;
                            a.appendChild(small);
                        }
                        slotsContainer.appendChild(a);
                    } else if (slot.isPast) {
                        const div = document.createElement('div');
                        div.className = 'slot-pill past';
                        const strong = document.createElement('strong');
                        strong.textContent = `${slot.start} – ${slot.end}`;
                        div.appendChild(strong);
                        const span = document.createElement('span');
                        span.textContent = t('Past Slot');
                        div.appendChild(span);
                        slotsContainer.appendChild(div);
                    } else {
                        const div = document.createElement('div');
                        div.className = 'slot-pill available';
                        const strong = document.createElement('strong');
                        strong.textContent = `${slot.start} – ${slot.end}`;
                        div.appendChild(strong);
                        const span = document.createElement('span');
                        span.textContent = t('Available · Open');
                        div.appendChild(span);
                        slotsContainer.appendChild(div);
                    }
                });
            };

            // Register calendar operations for global delegator
            window.__hrmsCalendar = {
                selectDay,
                openDayModal,
                closeDayModal,
                getCurrentSelectedDate: () => currentSelectedDate
            };
        } else {
            window.__hrmsCalendar = null;
        }

        if (!window.__hrmsCalEventsBound) {
            window.__hrmsCalEventsBound = true;

            document.addEventListener('click', event => {
                const cal = window.__hrmsCalendar;
                if (!cal) return;

                // Close button clicked
                if (event.target.closest('#calModalCloseBtn, #calModalCloseBtn2')) {
                    event.preventDefault();
                    cal.closeDayModal();
                    return;
                }

                // Backdrop click closes modal
                const modal = document.getElementById('calendarDayModal');
                if (modal && event.target === modal) {
                    cal.closeDayModal();
                    return;
                }

                // Add availability from modal clicked
                if (event.target.closest('#calModalAddAvailBtn')) {
                    event.preventDefault();
                    cal.closeDayModal();
                    const curDate = cal.getCurrentSelectedDate();
                    const availDateInput = document.getElementById('availDate');
                    if (availDateInput && curDate) {
                        availDateInput.value = curDate;
                        availDateInput.dispatchEvent(new Event('change', { bubbles: true }));
                    }
                    const availForm = document.getElementById('availabilityBuilderForm');
                    if (availForm) {
                        availForm.scrollIntoView({ behavior: 'smooth', block: 'center' });
                        const startTimeInput = document.getElementById('availStartTime');
                        startTimeInput?.focus();
                    }
                    return;
                }

                // Inspector button clicked
                if (event.target.closest('#btnOpenDayModal')) {
                    event.preventDefault();
                    const curDate = cal.getCurrentSelectedDate();
                    if (curDate) {
                        cal.openDayModal(curDate);
                    }
                    return;
                }

                // Calendar day cell or its children clicked
                const cell = event.target.closest('.calendar-day-cell');
                if (cell && cell.dataset.calDate) {
                    // Allow Ctrl/Cmd + click on booked links to open scorecard in new tab
                    if (event.target.closest('a.calendar-slot-badge') && (event.ctrlKey || event.metaKey)) {
                        return;
                    }

                    event.preventDefault();
                    cal.selectDay(cell.dataset.calDate);
                    cal.openDayModal(cell.dataset.calDate);
                }
            });

            document.addEventListener('keydown', event => {
                const cal = window.__hrmsCalendar;
                if (!cal) return;

                const modal = document.getElementById('calendarDayModal');
                if (event.key === 'Escape' && modal?.classList.contains('is-open')) {
                    cal.closeDayModal();
                    return;
                }

                if (event.key === 'Enter' || event.key === ' ') {
                    const cell = event.target.closest('.calendar-day-cell');
                    if (cell && cell.dataset.calDate) {
                        event.preventDefault();
                        cal.selectDay(cell.dataset.calDate);
                        cal.openDayModal(cell.dataset.calDate);
                    }
                }
            });
        }
        const summary = document.querySelector('.interview-validation.validation-summary-errors');
        if (summary) {
            document.querySelectorAll('.interview-page .input-validation-error').forEach(field => field.setAttribute('aria-invalid','true'));
            summary.focus({preventScroll:true});
        }
    };
    if (!window.__hrmsInterviews) { window.__hrmsInterviews = true; document.addEventListener('hrms:page-ready',initialize); }
    initialize();
})();
