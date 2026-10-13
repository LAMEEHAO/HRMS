SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;
SET ANSI_PADDING ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
BEGIN TRANSACTION;
DECLARE @seed TABLE(type_code varchar(100),code varchar(100),name nvarchar(200),sort_order int);
INSERT @seed VALUES
('APPLICATION_STATUS','INVITED','Invited',1),
('APPLICATION_STATUS','NEW','Unprocessed',2),
('APPLICATION_STATUS','SCREENING','Screening',3),
('APPLICATION_STATUS','INTERVIEW','Interview',4),
('APPLICATION_STATUS','OFFER','Offer',5),
('APPLICATION_STATUS','HIRED','Hired',6),
('APPLICATION_STATUS','REJECTED','Rejected',7),
('APPLICATION_STATUS','WITHDRAWN','Withdrawn',8),
('OFFER_STATUS','DRAFT','Draft',1),
('OFFER_STATUS','PENDING_APPROVAL','Pending Approval',2),
('OFFER_STATUS','APPROVED','Approved',3),
('OFFER_STATUS','SENT','Sent',4),
('OFFER_STATUS','ACCEPTED','Accepted',5),
('OFFER_STATUS','REJECTED','Rejected',6),
('OFFER_STATUS','EXPIRED','Expired',7),
('REQUISITION_STATUS','DRAFT','Draft',1),
('REQUISITION_STATUS','SUBMITTED','Submitted',2),
('REQUISITION_STATUS','APPROVED','Approved',3),
('REQUISITION_STATUS','REJECTED','Rejected',4),
('REQUISITION_STATUS','CANCELLED','Cancelled',5),
('REQUISITION_STATUS','FULFILLED','Fulfilled',6),
('REQUISITION_REASON','NEW_ROLE','New Role',1),
('REQUISITION_REASON','REPLACEMENT','Replacement',2),
('REQUISITION_REASON','EXPANSION','Expansion',3),
('REQUISITION_REASON','TEMPORARY','Temporary',4),
('JOB_PLATFORM','JOBSTREET','Jobstreet',1),
('JOB_PLATFORM','LINKEDIN','Linkedin',2),
('JOB_PLATFORM','COMPANY_SITE','Company Site',3),
('JOB_PLATFORM','REFERRAL','Referral',4),
('JOB_PLATFORM','OTHER','Other',5),
('APPLICATION_SOURCE','JOBSTREET','Jobstreet',1),
('APPLICATION_SOURCE','LINKEDIN','Linkedin',2),
('APPLICATION_SOURCE','EMAIL','Email',3),
('APPLICATION_SOURCE','REFERRAL','Referral',4),
('APPLICATION_SOURCE','OTHER','Other',5),
('INTERVIEW_RECOMMENDATION','STRONG_HIRE','Strong Hire',1),
('INTERVIEW_RECOMMENDATION','HIRE','Hire',2),
('INTERVIEW_RECOMMENDATION','HOLD','Hold',3),
('INTERVIEW_RECOMMENDATION','NO_HIRE','No Hire',4),
('HIRING_DECISION','NEXT_ROUND','Next Round',1),
('HIRING_DECISION','OFFER','Offer',2),
('HIRING_DECISION','REJECT','Reject',3),
('HIRING_DECISION','HOLD','Hold',4),
('DOCUMENT_TYPE','CV','Cv',1),
('DOCUMENT_TYPE','CERTIFICATE','Certificate',2),
('DOCUMENT_TYPE','ID_COPY','Id Copy',3),
('DOCUMENT_TYPE','SUPPORTING','Supporting',4),
('ONBOARDING_TASK_STATUS','PENDING','Pending',1),
('ONBOARDING_TASK_STATUS','IN_PROGRESS','In Progress',2),
('ONBOARDING_TASK_STATUS','COMPLETED','Completed',3),
('PRIVACY_NOTICE_VERSION','RECRUITMENT_V1','Recruitment V1',1);
INSERT dbo.reference_types(type_code,name,is_system,is_active,created_at)
SELECT DISTINCT s.type_code,REPLACE(s.type_code,'_',' '),1,1,SYSDATETIMEOFFSET() FROM @seed s
WHERE NOT EXISTS(SELECT 1 FROM dbo.reference_types t WHERE t.type_code=s.type_code);
INSERT dbo.reference_values(reference_type_id,company_id,value_code,value_name,sort_order,is_system,is_active,created_at)
SELECT t.id,NULL,s.code,s.name,s.sort_order,1,1,SYSDATETIMEOFFSET() FROM @seed s JOIN dbo.reference_types t ON t.type_code=s.type_code
WHERE NOT EXISTS(SELECT 1 FROM dbo.reference_values v WHERE v.reference_type_id=t.id AND v.company_id IS NULL AND v.value_code=s.code);
COMMIT;
GO
