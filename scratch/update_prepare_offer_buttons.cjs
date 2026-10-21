const fs = require('fs');

const file = 'c:/Users/user/Documents/work/HQHRMS-fukit/Pages/Dashboard/Recruitment.cshtml';
let text = fs.readFileSync(file, 'utf8');

const oldCards = `            <div class="offer-action-cards">
                <button type="submit" name="offerAction" value="draft" class="offer-submit-card offer-submit-draft">
                    <strong>Save Draft</strong>
                    <small>Save the offer without sending it.</small>
                </button>
                @if(Model.HasActiveOfferWorkflow){
                    <button type="submit" name="offerAction" value="submit" class="offer-submit-card offer-submit-approval">
                        <strong>Submit for Approval</strong>
                        <small>Route the offer through the required approval workflow.</small>
                    </button>
                }else{
                    <button type="button" class="offer-submit-card offer-submit-approval" disabled style="opacity:0.6;cursor:not-allowed;" title="Job offer approval workflow is currently inactive for @Model.CompanyName.">
                        <strong>Submit for Approval</strong>
                        <small>Workflow inactive. Please configure and activate an approval workflow above.</small>
                    </button>
                }
            </div>`;

const newButtons = `            <div class="offer-action-buttons" style="display: flex; align-items: center; gap: 10px;">
                <button type="submit" name="offerAction" value="draft" class="dashboard-button company-cancel-button" style="display: inline-flex; align-items: center; gap: 7px; font-weight: 500;">
                    <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M19 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11l5 5v11a2 2 0 0 1-2 2z"/><polyline points="17 21 17 13 7 13 7 21"/><polyline points="7 3 7 8 15 8"/></svg>
                    <span>Save Draft</span>
                </button>
                @if(Model.HasActiveOfferWorkflow){
                    <button type="submit" name="offerAction" value="submit" class="dashboard-button company-primary-button" style="display: inline-flex; align-items: center; gap: 7px; font-weight: 600;">
                        <span>Submit for Approval</span>
                        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><line x1="5" y1="12" x2="19" y2="12"/><polyline points="12 5 19 12 12 19"/></svg>
                    </button>
                }else{
                    <button type="button" class="dashboard-button company-primary-button" disabled style="opacity:0.6;cursor:not-allowed;display:inline-flex;align-items:center;gap:7px;" title="Job offer approval workflow is currently inactive for @Model.CompanyName.">
                        <span>Submit for Approval</span>
                        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><line x1="5" y1="12" x2="19" y2="12"/><polyline points="12 5 19 12 12 19"/></svg>
                    </button>
                }
            </div>`;

let norm = text.replace(/\r\n/g, '\n');
if (!norm.includes(oldCards.replace(/\r\n/g, '\n'))) {
  console.error('oldCards not found');
  process.exit(1);
}

norm = norm.replace(oldCards.replace(/\r\n/g, '\n'), newButtons.replace(/\r\n/g, '\n'));
fs.writeFileSync(file, norm.replace(/\n/g, '\r\n'), 'utf8');
console.log('Recruitment.cshtml updated with Compact Standard Button Bar!');
