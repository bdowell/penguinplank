# Willaphant Pilot - Gmail Configuration Guide

**Gmail Account**: bret.dowell@gmail.com  
**Date**: 2026-12-18 06:43:15

---

## Gmail Prerequisites

### 1. Create Gmail App Password (Required)

Gmail requires an **App Password** for IMAP access (your regular password won't work).

**Steps to create App Password**:
1. Go to https://myaccount.google.com/security
2. Enable **2-Step Verification** (if not already enabled)
3. Go to https://myaccount.google.com/apppasswords
4. Select app: **Mail**
5. Select device: **Windows Computer** (or Other)
6. Click **Generate**
7. **Copy the 16-character password** (format: xxxx xxxx xxxx xxxx)
8. Store it securely - you'll use it in the next step

**Note**: This is NOT your regular Gmail password. It's a one-time generated password specifically for IMAP access.

### 2. Create Test Label in Gmail

To isolate pilot testing from production emails:

1. Open Gmail web interface
2. Create a new label: **"Willaphant-Test"** or **"Test"**
3. Move ONE real Willaphant order notification email into this label
4. Verify the email is complete (order number, dates, line items)

**Gmail IMAP Folder Structure**:
- Gmail labels appear as IMAP folders with format: `[Gmail]/LabelName`
- For label "Willaphant-Test" → IMAP folder: `Willaphant-Test`
- For label "Test" → IMAP folder: `Test`

---

## Pilot Configuration

### Configure Mailbox Credentials

\\\powershell
# From repository root
cd scripts

# Use Gmail IMAP settings
.\Set-WillaphantMailbox.ps1 
    -ImapServer "imap.gmail.com" 
    -Port 993 
    -Username "bret.dowell@gmail.com" 
    -Password "YOUR_16_CHAR_APP_PASSWORD" 
    -Folder "Willaphant-Test"
\\\

**Replace**: `YOUR_16_CHAR_APP_PASSWORD` with the App Password from step 1

**Example**:
\\\powershell
.\Set-WillaphantMailbox.ps1 
    -ImapServer "imap.gmail.com" 
    -Port 993 
    -Username "bret.dowell@gmail.com" 
    -Password "abcd efgh ijkl mnop" 
    -Folder "Willaphant-Test"
\\\

---

## Gmail IMAP Settings (Reference)

| Setting | Value |
|---------|-------|
| IMAP Server | imap.gmail.com |
| Port | 993 |
| SSL | Yes (required) |
| Username | bret.dowell@gmail.com |
| Password | App Password (16 chars) |
| Folder | Willaphant-Test (your label name) |

---

## Verify Gmail IMAP is Enabled

1. Go to Gmail Settings (gear icon → See all settings)
2. Click **Forwarding and POP/IMAP** tab
3. Verify **IMAP access** is **Enabled**
4. If disabled, click **Enable IMAP** and **Save Changes**

---

## Pilot Test Execution

Once configured, proceed with the pilot tests:

### Quick Pilot (30 minutes)
Follow: `WILLAPHANT-PILOT-QUICKSTART.md`

**Tests**:
1. Manual sync - import one order
2. Deduplication - sync same order again
3. Planning demand - verify quantities
4. (Optional) Enable polling - one scheduled run

### Start Development App
\\\powershell
cd src/PenguinPlank.Api
dotnet run --environment Development
\\\

App will be accessible at: http://localhost:5256

---

## Troubleshooting

### "Authentication failed" Error

**Cause**: Using regular Gmail password instead of App Password

**Solution**: 
1. Create App Password (see Prerequisites above)
2. Re-run Set-WillaphantMailbox.ps1 with App Password

### "Folder not found" Error

**Cause**: Gmail label doesn't exist or wrong folder name

**Solution**:
1. Verify label exists in Gmail
2. Check folder name matches label exactly (case-sensitive)
3. Try without `[Gmail]/` prefix (script uses label name directly)

### "IMAP is disabled" Error

**Cause**: IMAP not enabled in Gmail settings

**Solution**:
1. Go to Gmail Settings → Forwarding and POP/IMAP
2. Click "Enable IMAP"
3. Save changes
4. Wait a few minutes for changes to propagate

### Connection Timeout

**Cause**: Firewall or network blocking port 993

**Solution**:
1. Check firewall allows outbound connections on port 993
2. Verify network allows IMAP connections
3. Try from different network if corporate firewall blocks

---

## Production Configuration (After Pilot)

For production, use the actual label/folder where Willaphant emails arrive:

**Option A: Use existing label** (if you already filter Willaphant emails)
\\\powershell
.\Set-WillaphantMailbox.ps1 
    -ImapServer "imap.gmail.com" 
    -Port 993 
    -Username "bret.dowell@gmail.com" 
    -Password "YOUR_APP_PASSWORD" 
    -Folder "Willaphant"
\\\

**Option B: Use Inbox** (if no filtering)
\\\powershell
.\Set-WillaphantMailbox.ps1 
    -ImapServer "imap.gmail.com" 
    -Port 993 
    -Username "bret.dowell@gmail.com" 
    -Password "YOUR_APP_PASSWORD" 
    -Folder "INBOX"
\\\

**Note**: The script's default SenderFilter (`noreply@willaphant.com`) will filter messages even if using INBOX.

---

## Gmail-Specific Notes

### Gmail Labels vs IMAP Folders
- Gmail uses labels, not folders
- Labels appear as IMAP folders
- Multiple labels = message appears in multiple "folders"
- Moving a message in IMAP = changing labels in Gmail

### Message Tracking
- Willaphant uses IMAP UID to track processed messages
- Gmail UIDs are stable unless you delete and recreate labels
- Deduplication prevents reprocessing same email

### Performance
- Gmail IMAP is fast and reliable
- 15-minute polling interval is appropriate
- No rate limiting concerns for typical order volume

### Security
- App Password is scoped to IMAP only
- Revoking App Password immediately blocks access
- Read-only IMAP access (no message deletion)
- Credentials stored locally with ACL protection

---

## Quick Reference Card

\\\
Gmail IMAP Configuration for Willaphant Pilot
━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
Server:   imap.gmail.com
Port:     993
Username: bret.dowell@gmail.com
Password: [App Password - 16 chars]
Folder:   Willaphant-Test (pilot)
          Willaphant or INBOX (production)

App Password: https://myaccount.google.com/apppasswords
IMAP Enable:  Gmail Settings → Forwarding/POP/IMAP
━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
\\\

---

## Next Steps

1. ✅ Create Gmail App Password
2. ✅ Create "Willaphant-Test" label in Gmail
3. ✅ Move one Willaphant email to that label
4. ✅ Run configuration script (above)
5. ✅ Start development app
6. ✅ Follow WILLAPHANT-PILOT-QUICKSTART.md

**Ready to begin pilot testing!**

