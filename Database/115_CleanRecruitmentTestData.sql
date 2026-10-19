/*
    HQ HRMS - Clean Recruitment Test Data

    Cleanly deletes all transactional and operational recruitment records from the database
    so recruitment stages (Overview, Requisitions, Vacancies & Postings, Candidates & Applicants,
    Interviews, Offers, Onboarding, Email Delivery Outbox) appear completely clean and ready
    for fresh testing.

    Preserves configuration and reference data:
    - onboarding_stage_definitions
    - onboarding_task_templates
    - interview_scorecard_templates definitions
    - job_grades / company_job_grades
    - reference_values / reference_types
    - modules / module_actions / role_module_permissions
    - companies / employees / users
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS'
    THROW 55440, 'Run this script against HRMS.', 1;

BEGIN TRANSACTION;

-- 0. Nullify source pointers in employee tables that were linked during test onboarding conversions
UPDATE dbo.employee_education
SET source_applicant_education_id = NULL
WHERE source_applicant_education_id IS NOT NULL;

UPDATE dbo.employee_employment_history
SET source_applicant_employment_history_id = NULL
WHERE source_applicant_employment_history_id IS NOT NULL;

-- 1. Recruitment Notifications (deliveries, recipients, events)
DELETE d
FROM dbo.notification_delivery_outbox d
INNER JOIN dbo.notification_recipients r ON d.RecipientId = r.Id
WHERE r.EntityType IN (
    'ApplicantFillUpForm', 'ApplicationDecision', 'ApplicationInterview', 'ApplicationInterviewer',
    'InterviewFeedback', 'JobApplication', 'JobOffer', 'JobRequisition',
    'JobRequisitionApproval', 'OnboardingCase', 'OnboardingTask', 'RequisitionHrRoute'
)
OR r.EventId IN (
    SELECT Id FROM dbo.notification_events
    WHERE EntityType IN (
        'ApplicantFillUpForm', 'ApplicationDecision', 'ApplicationInterview', 'ApplicationInterviewer',
        'InterviewFeedback', 'JobApplication', 'JobOffer', 'JobRequisition',
        'JobRequisitionApproval', 'OnboardingCase', 'OnboardingTask', 'RequisitionHrRoute'
    )
);

DELETE r
FROM dbo.notification_recipients r
WHERE r.EntityType IN (
    'ApplicantFillUpForm', 'ApplicationDecision', 'ApplicationInterview', 'ApplicationInterviewer',
    'InterviewFeedback', 'JobApplication', 'JobOffer', 'JobRequisition',
    'JobRequisitionApproval', 'OnboardingCase', 'OnboardingTask', 'RequisitionHrRoute'
)
OR r.EventId IN (
    SELECT Id FROM dbo.notification_events
    WHERE EntityType IN (
        'ApplicantFillUpForm', 'ApplicationDecision', 'ApplicationInterview', 'ApplicationInterviewer',
        'InterviewFeedback', 'JobApplication', 'JobOffer', 'JobRequisition',
        'JobRequisitionApproval', 'OnboardingCase', 'OnboardingTask', 'RequisitionHrRoute'
    )
);

DELETE FROM dbo.notification_events
WHERE EntityType IN (
    'ApplicantFillUpForm', 'ApplicationDecision', 'ApplicationInterview', 'ApplicationInterviewer',
    'InterviewFeedback', 'JobApplication', 'JobOffer', 'JobRequisition',
    'JobRequisitionApproval', 'OnboardingCase', 'OnboardingTask', 'RequisitionHrRoute'
);

-- 2. Approval Tasks, Versions, and Requests
DELETE FROM dbo.approval_tasks;
DELETE FROM dbo.job_offer_document_versions;
DELETE FROM dbo.approval_requests;

-- 3. Applicant Fill-up Submissions and Forms
DELETE FROM dbo.applicant_fill_up_submissions;
DELETE FROM dbo.applicant_fill_up_forms;

-- 4. Application Invitations and Onboarding
DELETE FROM dbo.application_invitations;
DELETE FROM dbo.onboarding_tasks;
DELETE FROM dbo.onboarding_cases;

-- 5. Interviews & Feedback
DELETE FROM dbo.interview_feedback_revisions;
DELETE FROM dbo.interview_feedback;
DELETE FROM dbo.interview_events;
DELETE FROM dbo.application_interviewers;
DELETE FROM dbo.application_decisions;
DELETE FROM dbo.application_interviews;
DELETE FROM dbo.interviewer_availabilities;

-- 6. Applicant Details & Submissions
DELETE FROM dbo.applicant_emergency_contacts;
DELETE FROM dbo.applicant_dependents;
DELETE FROM dbo.applicant_education;
DELETE FROM dbo.applicant_employment_history;
DELETE FROM dbo.applicant_references;
DELETE FROM dbo.applicant_personal_details;
DELETE FROM dbo.applicant_statutory_info;
DELETE FROM dbo.applicant_declarations;
DELETE FROM dbo.applicant_documents;
DELETE FROM dbo.application_screening_assessments;
DELETE FROM dbo.application_status_history;

-- 7. Email Outbox (all recruitment transactional emails)
DELETE FROM dbo.email_outbox;

-- 8. Job Offers
DELETE FROM dbo.job_offers;

-- 9. Job Applications
DELETE FROM dbo.job_applications;

-- 10. Candidate Identities & Stored Files
DELETE FROM dbo.recruitment_candidate_identities;
DELETE FROM dbo.recruitment_stored_files;

-- 11. Vacancies & Postings
DELETE FROM dbo.job_postings;
DELETE FROM dbo.recruitment_email_verifications;
DELETE FROM dbo.job_vacancies;

-- 12. Requisitions
DELETE FROM dbo.requisition_vacancy_drafts;
DELETE FROM dbo.requisition_hr_events;
DELETE FROM dbo.requisition_hr_routes;
DELETE FROM dbo.job_requisition_approvals;
DELETE FROM dbo.job_requisitions;

COMMIT TRANSACTION;
GO
