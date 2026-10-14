SET NOCOUNT ON;
IF OBJECT_ID('dbo.interviewer_availabilities','U') IS NULL
    OR COL_LENGTH('dbo.interviewer_availabilities','slot_duration_minutes') IS NULL
    THROW 51018, 'Table interviewer_availabilities or slot_duration_minutes column is missing.', 1;
IF COL_LENGTH('dbo.application_interviews','interviewer_employee_id') IS NULL
    OR COL_LENGTH('dbo.application_interviews','slot_booked_at') IS NULL
    OR COL_LENGTH('dbo.application_interviews','candidate_ip_address') IS NULL
    THROW 51019, 'Self scheduling columns on application_interviews are missing.', 1;
IF NOT EXISTS(SELECT 1 FROM dbo.reference_values v JOIN dbo.reference_types t ON t.id=v.reference_type_id WHERE t.type_code='INTERVIEW_STATUS' AND v.value_code='PENDING_SLOT_SELECTION')
    THROW 51020, 'Reference value PENDING_SLOT_SELECTION is missing.', 1;
SELECT COUNT(*) AS total_availabilities FROM dbo.interviewer_availabilities;
SELECT 'Interviewer availability and self-scheduling verification passed' AS result;

