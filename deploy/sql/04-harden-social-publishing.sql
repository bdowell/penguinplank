-- OPTIONAL least-privilege hardening of the social publishing tables for the RUNTIME principal.
--
-- ############################################################################################
-- # NEVER APPLIED AUTOMATICALLY. This script is not called by deploy/Apply-Migrations.ps1,     #
-- # by 02-create-runtime-principal.sql, by any test fixture of the application or by CI.      #
-- # It must NOT be run against an existing installation (any database that holds real data)   #
-- # without the Owner's explicit approval, a verified backup and a separate review of this    #
-- # file. Run it only after migration AddSocialPublishing has been applied and after          #
-- # 02-create-runtime-principal.sql has created the runtime user.                              #
-- ############################################################################################
--
-- What it does: the database triggers of migration AddSocialPublishing already refuse to change or
-- delete approvals, evidence, prepared images, attempts, jobs and audit entries for ANY login. This
-- script adds a second line of defence by denying the runtime principal the permissions it never needs:
--   * UPDATE and DELETE on PublishAuditEntries (append-only; the application only inserts and reads).
--   * DELETE on PublishApprovals, PublishJobs, PublishAttempts, PublishEvidence, PreparedImages,
--     DeliveryLinks and MetaConnections (rows are retired by state, purge timestamps, revocation or
--     demotion of the current connection; no code path deletes them).
-- INSERT and SELECT stay through db_datawriter and db_datareader. UPDATE stays on every table except
-- the audit table, because approvals, jobs, attempts, images, evidence, links and connections change by design.
-- No column-level DENY is added: it would duplicate the triggers and need revisiting whenever a column is added.
--
-- Principals and permissions (see docs/social-publishing-persistence.md):
--   migration principal (01-create-migration-principal.sql): db_ddladmin + db_datareader + db_datawriter.
--     Needs CREATE TABLE, ALTER (on the new tables, for the foreign key to SocialDrafts and for triggers) and
--     CREATE TRIGGER while migration AddSocialPublishing is applied. It is never used by the running API.
--   runtime principal (02-create-runtime-principal.sql): db_datareader + db_datawriter, DENY CREATE TABLE,
--     DENY ALTER ANY USER/ROLE, DENY BACKUP DATABASE. It cannot create or alter triggers or tables.
--   This script (optional) narrows the runtime principal further, as listed above.
--
-- Idempotent: DENY of an already denied permission is a no-op, so the script can be re-run (for example after a
-- restore into a new database). Values come from sqlcmd scripting variables, read from ENVIRONMENT VARIABLES
-- as in 02-create-runtime-principal.sql, so no secret is stored here:
--   PP_DB_NAME, PP_RUNTIME_LOGIN (the runtime user created by 02-create-runtime-principal.sql)
--
--   sqlcmd -S .\SQLEXPRESS -E -b -i deploy\sql\04-harden-social-publishing.sql
:setvar DbName "$(PP_DB_NAME)"
:setvar LoginName "$(PP_RUNTIME_LOGIN)"
:on error exit
USE [$(DbName)];
GO
IF USER_ID(N'$(LoginName)') IS NULL
    THROW 50030, N'The runtime database user does not exist. Run 02-create-runtime-principal.sql first.', 1;
GO
IF OBJECT_ID(N'[dbo].[PublishAuditEntries]', N'U') IS NOT NULL
    DENY UPDATE, DELETE ON OBJECT::[dbo].[PublishAuditEntries] TO [$(LoginName)];
IF OBJECT_ID(N'[dbo].[PublishApprovals]', N'U') IS NOT NULL
    DENY DELETE ON OBJECT::[dbo].[PublishApprovals] TO [$(LoginName)];
IF OBJECT_ID(N'[dbo].[PublishJobs]', N'U') IS NOT NULL
    DENY DELETE ON OBJECT::[dbo].[PublishJobs] TO [$(LoginName)];
IF OBJECT_ID(N'[dbo].[PublishAttempts]', N'U') IS NOT NULL
    DENY DELETE ON OBJECT::[dbo].[PublishAttempts] TO [$(LoginName)];
IF OBJECT_ID(N'[dbo].[PublishEvidence]', N'U') IS NOT NULL
    DENY DELETE ON OBJECT::[dbo].[PublishEvidence] TO [$(LoginName)];
IF OBJECT_ID(N'[dbo].[PreparedImages]', N'U') IS NOT NULL
    DENY DELETE ON OBJECT::[dbo].[PreparedImages] TO [$(LoginName)];
IF OBJECT_ID(N'[dbo].[DeliveryLinks]', N'U') IS NOT NULL
    DENY DELETE ON OBJECT::[dbo].[DeliveryLinks] TO [$(LoginName)];
IF OBJECT_ID(N'[dbo].[MetaConnections]', N'U') IS NOT NULL
    DENY DELETE ON OBJECT::[dbo].[MetaConnections] TO [$(LoginName)];
GO
-- Verification: every row should show DENY for the runtime user.
SELECT OBJECT_NAME(p.major_id) AS TableName, p.permission_name AS PermissionName, p.state_desc AS StateDesc
FROM sys.database_permissions AS p
JOIN sys.database_principals AS u ON u.principal_id = p.grantee_principal_id
WHERE u.name = N'$(LoginName)'
  AND p.class_desc = N'OBJECT_OR_COLUMN'
  AND OBJECT_NAME(p.major_id) IN (N'PublishAuditEntries', N'PublishApprovals', N'PublishJobs', N'PublishAttempts', N'PublishEvidence', N'PreparedImages', N'DeliveryLinks', N'MetaConnections')
ORDER BY TableName, PermissionName;
GO
