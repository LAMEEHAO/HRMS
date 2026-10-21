/* Read-only verification: never backfills photos/logos or changes records. */
SET NOCOUNT ON;
IF OBJECT_ID('dbo.profile_images','U') IS NULL THROW 55810,'Profile image store is missing.',1;
IF (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.profile_images') AND name IN('id','company_id','employee_id','kind','content','width','height','created_at','created_by'))<>9
 THROW 55811,'Profile image store columns are incomplete.',1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.profile_images') AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0 AND name IN('FK_profile_images_company','FK_profile_images_employee','FK_profile_images_actor'))<>3
 THROW 55812,'Image ownership foreign keys must be trusted, enabled and non-cascading.',1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.profile_images') AND name IN('CK_profile_images_owner','CK_profile_images_size') AND is_disabled=0 AND is_not_trusted=0)<>2
 THROW 55813,'Image ownership and size constraints must be enabled and trusted.',1;
IF (SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.profile_images') AND name IN('IX_profile_images_owner_created','IX_profile_images_actor_created') AND is_disabled=0)<>2
 THROW 55814,'Image ownership/rate-limit indexes are missing.',1;
