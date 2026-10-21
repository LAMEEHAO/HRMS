const fs = require('fs');

// 1. Update wwwroot/css/recruitment-shared.css to add styles for is-prepare and is-convert
const cssFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/wwwroot/css/recruitment-shared.css';
let cssText = fs.readFileSync(cssFile, 'utf8');

const targetManageCss = `.action-icon-btn.is-manage:hover,
.action-icon-btn.is-manage:focus-visible {
  border-color: #cbd5e1;
  background: #f1f5f9;
  color: #0f172a;
}`;

const newManageCss = `.action-icon-btn.is-manage:hover,
.action-icon-btn.is-manage:focus-visible {
  border-color: #cbd5e1;
  background: #f1f5f9;
  color: #0f172a;
}

.action-icon-btn.is-prepare:hover,
.action-icon-btn.is-prepare:focus-visible {
  border-color: #fde68a;
  background: #fefce8;
  color: #b45309;
}

.action-icon-btn.is-convert:hover,
.action-icon-btn.is-convert:focus-visible {
  border-color: #bbf7d0;
  background: #f0fdf4;
  color: #15803d;
}`;

let cssNorm = cssText.replace(/\r\n/g, '\n');
if (cssNorm.includes(targetManageCss.replace(/\r\n/g, '\n'))) {
  cssNorm = cssNorm.replace(targetManageCss.replace(/\r\n/g, '\n'), newManageCss.replace(/\r\n/g, '\n'));
  fs.writeFileSync(cssFile, cssNorm.replace(/\n/g, '\r\n'), 'utf8');
  console.log('recruitment-shared.css updated!');
} else {
  console.log('CSS target not found, might already have styles');
}

// 2. Update Pages/Dashboard/RecruitmentOffers.cshtml
const viewFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/Pages/Dashboard/RecruitmentOffers.cshtml';
let viewText = fs.readFileSync(viewFile, 'utf8');

const oldActionsCell = `                                <td style="padding: 12px; text-align: right;">
                                    @if (o.Id == 0)
                                    {
                                        <a class="dashboard-button small primary" href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "add", applicationId = o.ApplicationId })">
                                            + Prepare offer
                                        </a>
                                    }
                                    else if (o.CanConvert)
                                    {
                                        <a class="dashboard-button small primary" href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "convert", id = o.Id })">
                                            Convert to employee
                                        </a>
                                    }
                                    else
                                    {
                                        <a class="dashboard-button small secondary" href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "view", id = o.Id })">
                                            Manage
                                        </a>
                                    }
                                </td>`;

const newActionsCell = `                                <td style="padding: 12px; text-align: right;">
                                    <div class="action-icon-group" style="justify-content: flex-end; gap: 6px;">
                                        @if (o.Id == 0)
                                        {
                                            <a class="action-icon-btn is-prepare"
                                               href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "add", applicationId = o.ApplicationId })"
                                               aria-label="Prepare offer">
                                                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                                                    <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/>
                                                    <polyline points="14 2 14 8 20 8"/>
                                                    <line x1="12" y1="18" x2="12" y2="12"/>
                                                    <line x1="9" y1="15" x2="15" y2="15"/>
                                                </svg>
                                                <span class="action-tooltip">Prepare offer</span>
                                            </a>
                                        }
                                        else if (o.CanConvert)
                                        {
                                            <a class="action-icon-btn is-convert"
                                               href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "convert", id = o.Id })"
                                               aria-label="Convert to employee">
                                                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                                                    <path d="M16 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/>
                                                    <circle cx="8.5" cy="7" r="4"/>
                                                    <polyline points="17 11 19 13 23 9"/>
                                                </svg>
                                                <span class="action-tooltip">Convert to employee</span>
                                            </a>
                                        }
                                        else
                                        {
                                            <a class="action-icon-btn is-manage"
                                               href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "view", id = o.Id })"
                                               aria-label="Manage offer">
                                                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                                                    <path d="M17 3a2.828 2.828 0 1 1 4 4L7.5 20.5 2 22l1.5-5.5L17 3z"/>
                                                </svg>
                                                <span class="action-tooltip">Manage</span>
                                            </a>
                                        }
                                    </div>
                                </td>`;

let viewNorm = viewText.replace(/\r\n/g, '\n');
if (!viewNorm.includes(oldActionsCell.replace(/\r\n/g, '\n'))) {
  console.error('view oldActionsCell not found');
  process.exit(1);
}

viewNorm = viewNorm.replace(oldActionsCell.replace(/\r\n/g, '\n'), newActionsCell.replace(/\r\n/g, '\n'));

const scriptBlock = `
<script>
if (!window._recruitmentOffersActionDelegationBound) {
    window._recruitmentOffersActionDelegationBound = true;
    document.addEventListener('click', (e) => {
        const btn = e.target.closest('.action-icon-btn');
        document.querySelectorAll('.action-icon-btn.show-tooltip').forEach(other => {
            if (other !== btn) other.classList.remove('show-tooltip');
        });
        if (btn) {
            btn.classList.toggle('show-tooltip');
        }
    });
}
</script>`;

if (!viewNorm.includes('_recruitmentOffersActionDelegationBound')) {
  viewNorm = viewNorm + scriptBlock;
}

fs.writeFileSync(viewFile, viewNorm.replace(/\n/g, '\r\n'), 'utf8');
console.log('RecruitmentOffers.cshtml updated with action-icon-btn!');
