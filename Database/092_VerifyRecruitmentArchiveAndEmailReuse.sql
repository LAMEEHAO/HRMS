IF OBJECT_ID('dbo.recruitment_candidate_identities','U') IS NULL OR OBJECT_ID('dbo.recruitment_email_verifications','U') IS NULL
 OR COL_LENGTH('dbo.job_applications','candidate_identity_id') IS NULL
 THROW 51000,'Candidate identity/verification schema is missing.',1;
IF EXISTS(SELECT 1 FROM (VALUES ('job_requisitions'),('job_vacancies'),('job_applications'),('applicant_fill_up_forms'),
 ('application_interviews'),('job_offers'),('onboarding_cases')) x(name)
 WHERE COL_LENGTH('dbo.'+name,'archived_at') IS NULL OR COL_LENGTH('dbo.'+name,'archived_by') IS NULL OR COL_LENGTH('dbo.'+name,'archive_reason') IS NULL)
 THROW 51000,'Recruitment archive metadata is missing.',1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE name IN ('FK_recruitment_candidate_identity_company',
 'FK_job_applications_candidate_identity','FK_recruitment_email_verification_company','FK_recruitment_email_verification_vacancy') AND is_disabled=0)<>4
 THROW 51000,'Recruitment ownership/reference constraints are missing or disabled.',1;
IF EXISTS(SELECT 1 FROM dbo.job_applications a JOIN dbo.recruitment_candidate_identities c ON a.candidate_identity_id=c.Id WHERE a.applied_company_id<>c.CompanyId)
 THROW 51000,'Cross-company candidate identity link detected.',1;
PRINT 'Recruitment archive and verified email reuse schema verified. No historical records merged or deleted.';
