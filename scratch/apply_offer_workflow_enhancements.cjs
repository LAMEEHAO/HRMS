const fs = require('fs');

// 1. Update Services/RecruitmentStatusRegistry.cs
const regFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/Services/RecruitmentStatusRegistry.cs';
let regText = fs.readFileSync(regFile, 'utf8');

const oldOfferBlock = `        // 6. Job Offers
        ["SENT"] = new("SENT", "Sent to Candidate", "Offers", StatusColour.Info),`;

const newOfferBlock = `        // 6. Job Offers
        ["OFFER_PREPARATION"] = new("OFFER_PREPARATION", "Pending Offer Draft", "Offers", StatusColour.Warning),
        ["OFFER_PENDING_APPROVAL"] = new("OFFER_PENDING_APPROVAL", "Pending Approval", "Offers", StatusColour.Warning),
        ["OFFER_APPROVED"] = new("OFFER_APPROVED", "Offer Approved", "Offers", StatusColour.Success),
        ["OFFER_EXTENDED"] = new("OFFER_EXTENDED", "Offer Extended", "Offers", StatusColour.Info),
        ["OFFER_ACCEPTED"] = new("OFFER_ACCEPTED", "Offer Accepted", "Offers", StatusColour.Success),
        ["SENT"] = new("SENT", "Sent to Candidate", "Offers", StatusColour.Info),`;

if (regText.replace(/\r\n/g, '\n').includes(oldOfferBlock.replace(/\r\n/g, '\n'))) {
  regText = regText.replace(/\r\n/g, '\n').replace(oldOfferBlock.replace(/\r\n/g, '\n'), newOfferBlock.replace(/\r\n/g, '\n')).replace(/\n/g, '\r\n');
  fs.writeFileSync(regFile, regText, 'utf8');
  console.log('RecruitmentStatusRegistry updated');
} else {
  console.log('RecruitmentStatusRegistry target not found, checking if already updated...');
}

// 2. Update Services/RecruitmentNextStep.cs
const nextFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/Services/RecruitmentNextStep.cs';
let nextText = fs.readFileSync(nextFile, 'utf8');

const oldNextStepCand = `            if (offStatus is "PENDING_APPROVAL" or "DRAFT" or "RETURNED_FOR_REVISION")
            {
                var stepText = offerTotalSteps > 0 ? $\"Step {offerStep} of {offerTotalSteps}\" : \"Pending approval\";
                var who = !string.IsNullOrWhiteSpace(offerApprover) ? $\"waiting on {offerApprover}\" : \"under review\";
                return new NextStepInfo(\"Offers\", $\"Offer {stepText} ({who})\", offerApprover);
            }`;

const newNextStepCand = `            if (offStatus is "PENDING_APPROVAL" or "DRAFT" or "RETURNED_FOR_REVISION")
            {
                var stepText = offerTotalSteps switch
                {
                    1 => "Step 1 of 1",
                    > 1 => $"Step {offerStep} of {offerTotalSteps}",
                    _ => "Pending approval"
                };
                var who = !string.IsNullOrWhiteSpace(offerApprover) ? $"waiting on {offerApprover}" : "under review";
                return new NextStepInfo("Offers", $"Offer {stepText} ({who})", offerApprover);
            }`;

const oldNextStepOffer = `        if (status is "PENDING_APPROVAL" or "RETURNED_FOR_REVISION")
        {
            var stepText = approvalTotalSteps > 0 ? $\"Step {approvalStep} of {approvalTotalSteps}\" : \"Pending approval\";
            var waiting = !string.IsNullOrWhiteSpace(approverName) ? $\"waiting on {approverName}\" : \"under review\";
            return new NextStepInfo(\"Offers\", $\"Approval {stepText} ({waiting})\", approverName);
        }`;

const newNextStepOffer = `        if (status is "PENDING_APPROVAL" or "RETURNED_FOR_REVISION")
        {
            var stepText = approvalTotalSteps switch
            {
                1 => "Step 1 of 1",
                > 1 => $"Step {approvalStep} of {approvalTotalSteps}",
                _ => "Pending approval"
            };
            var waiting = !string.IsNullOrWhiteSpace(approverName) ? $"waiting on {approverName}" : "under review";
            return new NextStepInfo("Offers", $"Approval {stepText} ({waiting})", approverName);
        }`;

let nextNormalized = nextText.replace(/\r\n/g, '\n');
if (nextNormalized.includes(oldNextStepCand.replace(/\r\n/g, '\n'))) {
  nextNormalized = nextNormalized.replace(oldNextStepCand.replace(/\r\n/g, '\n'), newNextStepCand.replace(/\r\n/g, '\n'));
}
if (nextNormalized.includes(oldNextStepOffer.replace(/\r\n/g, '\n'))) {
  nextNormalized = nextNormalized.replace(oldNextStepOffer.replace(/\r\n/g, '\n'), newNextStepOffer.replace(/\r\n/g, '\n'));
}
fs.writeFileSync(nextFile, nextNormalized.replace(/\n/g, '\r\n'), 'utf8');
console.log('RecruitmentNextStep updated');

// 3. Update tests/HRMS.Tests/RecruitmentStatusRegistryTests.cs
const testFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/tests/HRMS.Tests/RecruitmentStatusRegistryTests.cs';
let testText = fs.readFileSync(testFile, 'utf8');

const oldTestBlock = `    [InlineData("NO_SHOW")]
    [InlineData("SENT")]`;

const newTestBlock = `    [InlineData("NO_SHOW")]
    [InlineData("OFFER_PREPARATION")]
    [InlineData("OFFER_PENDING_APPROVAL")]
    [InlineData("OFFER_APPROVED")]
    [InlineData("OFFER_EXTENDED")]
    [InlineData("OFFER_ACCEPTED")]
    [InlineData("SENT")]`;

if (testText.replace(/\r\n/g, '\n').includes(oldTestBlock.replace(/\r\n/g, '\n'))) {
  testText = testText.replace(/\r\n/g, '\n').replace(oldTestBlock.replace(/\r\n/g, '\n'), newTestBlock.replace(/\r\n/g, '\n')).replace(/\n/g, '\r\n');
  fs.writeFileSync(testFile, testText, 'utf8');
  console.log('RecruitmentStatusRegistryTests updated');
}

console.log('Core updates finished');
