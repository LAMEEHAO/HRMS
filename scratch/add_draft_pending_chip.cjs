const fs = require('fs');

// 1. Update Pages/Dashboard/RecruitmentOffers.cshtml
const viewFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/Pages/Dashboard/RecruitmentOffers.cshtml';
let viewText = fs.readFileSync(viewFile, 'utf8');

const oldChips = `    var chips = new List<(string Label, string Value, int? Count, bool IsActive)>
    {
        ("All", "", null, string.IsNullOrEmpty(Model.Filter)),
        ("Needs action", "needs-action", null, Model.Filter == "needs-action"),
        ("Pending approval", "pending-approval", null, Model.Filter == "pending-approval"),`;

const newChips = `    var chips = new List<(string Label, string Value, int? Count, bool IsActive)>
    {
        ("All", "", null, string.IsNullOrEmpty(Model.Filter)),
        ("Needs action", "needs-action", null, Model.Filter == "needs-action"),
        ("Draft pending", "draft-pending", null, Model.Filter == "draft-pending"),
        ("Pending approval", "pending-approval", null, Model.Filter == "pending-approval"),`;

if (!viewText.replace(/\r\n/g, '\n').includes(oldChips.replace(/\r\n/g, '\n'))) {
  console.error('view chips target not found');
  process.exit(1);
}

viewText = viewText.replace(/\r\n/g, '\n').replace(oldChips.replace(/\r\n/g, '\n'), newChips.replace(/\r\n/g, '\n')).replace(/\n/g, '\r\n');
fs.writeFileSync(viewFile, viewText, 'utf8');
console.log('RecruitmentOffers.cshtml updated!');

// 2. Update Pages/Dashboard/RecruitmentOffers.cshtml.cs
const csFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/Pages/Dashboard/RecruitmentOffers.cshtml.cs';
let csText = fs.readFileSync(csFile, 'utf8');

const oldFilterBlock = `            if (filter == "pending-approval")
            {
                query = query.Where(x => x.StatusCode == "PENDING_APPROVAL" || x.StatusCode == "DRAFT");
            }
            else if (filter == "approved")
            {
                query = query.Where(x => x.StatusCode == "APPROVED");
            }
            else if (filter == "sent")
            {
                query = query.Where(x => x.StatusCode == "SENT");
            }
            else if (filter == "accepted")
            {
                query = query.Where(x => x.StatusCode == "ACCEPTED");
            }
            else if (filter == "declined")
            {
                query = query.Where(x => x.StatusCode == "DECLINED" || x.StatusCode == "REJECTED");
            }
            else if (filter == "needs-action")
            {
                query = query.Where(x => x.StatusCode == "PENDING_APPROVAL" || (x.StatusCode == "ACCEPTED" && !x.IsConverted));
            }`;

const newFilterBlock = `            if (filter == "draft-pending")
            {
                query = query.Where(x => x.StatusCode == "DRAFT");
            }
            else if (filter == "pending-approval")
            {
                query = query.Where(x => x.StatusCode == "PENDING_APPROVAL");
            }
            else if (filter == "approved")
            {
                query = query.Where(x => x.StatusCode == "APPROVED");
            }
            else if (filter == "sent")
            {
                query = query.Where(x => x.StatusCode == "SENT");
            }
            else if (filter == "accepted")
            {
                query = query.Where(x => x.StatusCode == "ACCEPTED");
            }
            else if (filter == "declined")
            {
                query = query.Where(x => x.StatusCode == "DECLINED" || x.StatusCode == "REJECTED");
            }
            else if (filter == "needs-action")
            {
                query = query.Where(x => x.StatusCode == "PENDING_APPROVAL"
                    || x.StatusCode == "DRAFT"
                    || x.StatusCode == "APPROVED"
                    || x.StatusCode == "RETURNED_FOR_REVISION"
                    || (x.StatusCode == "ACCEPTED" && !x.IsConverted));
            }`;

const oldPendingDraftCondition = `if (filter is "all" or "needs-action")`;
const newPendingDraftCondition = `if (filter is "all" or "needs-action" or "draft-pending")`;

let csNorm = csText.replace(/\r\n/g, '\n');
if (!csNorm.includes(oldFilterBlock.replace(/\r\n/g, '\n'))) {
  console.error('cs filter block not found');
  process.exit(1);
}
if (!csNorm.includes(oldPendingDraftCondition)) {
  console.error('cs pending draft condition not found');
  process.exit(1);
}

csNorm = csNorm.replace(oldFilterBlock.replace(/\r\n/g, '\n'), newFilterBlock.replace(/\r\n/g, '\n'));
csNorm = csNorm.replace(oldPendingDraftCondition, newPendingDraftCondition);

fs.writeFileSync(csFile, csNorm.replace(/\n/g, '\r\n'), 'utf8');
console.log('RecruitmentOffers.cshtml.cs updated!');
