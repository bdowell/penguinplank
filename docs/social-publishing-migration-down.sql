BEGIN TRANSACTION;
SET XACT_ABORT ON; IF EXISTS (SELECT 1 FROM [dbo].[PublishApprovals]) OR EXISTS (SELECT 1 FROM [dbo].[PublishJobs]) OR EXISTS (SELECT 1 FROM [dbo].[PublishAttempts]) OR EXISTS (SELECT 1 FROM [dbo].[PublishEvidence]) OR EXISTS (SELECT 1 FROM [dbo].[PublishAuditEntries]) OR EXISTS (SELECT 1 FROM [dbo].[DeliveryLinks]) OR EXISTS (SELECT 1 FROM [dbo].[PreparedImages]) OR EXISTS (SELECT 1 FROM [dbo].[MetaConnections]) THROW 50020, N'AddSocialPublishing cannot be reversed while publishing data exists. Restore from backup instead.', 1;

DROP TRIGGER IF EXISTS [dbo].[TR_PublishAuditEntries_AppendOnly];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishEvidence_NoDelete];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishEvidence_Guard];

DROP TRIGGER IF EXISTS [dbo].[TR_PreparedImages_NoDelete];

DROP TRIGGER IF EXISTS [dbo].[TR_PreparedImages_Guard];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishAttempts_NoDelete];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishAttempts_Guard];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishJobs_LeaseAttempt];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishJobs_NoDelete];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishJobs_Guard];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishApprovals_NoDelete];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishApprovals_Guard];

DROP TRIGGER IF EXISTS [dbo].[TR_PublishApprovals_NoInsertApproved];

DROP TABLE [PublishAuditEntries];

DROP TABLE [DeliveryLinks];

DROP TABLE [PublishEvidence];

DROP TABLE [PublishAttempts];

DROP TABLE [PublishJobs];

DROP TABLE [PublishApprovals];

DROP TABLE [MetaConnections];

DROP TABLE [PreparedImages];

DELETE FROM [__EFMigrationsHistory]
WHERE [MigrationId] = N'20261215170323_AddSocialPublishing';

COMMIT;
GO

