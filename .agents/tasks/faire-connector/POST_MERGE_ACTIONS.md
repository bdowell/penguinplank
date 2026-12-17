# Post-PR #73 Merge Actions

## Automated Steps After PR #73 Merges

### 1. Detect PR #73 Merge

**Check GitHub API or local git state:**
```powershell
cd C:\Users\Bret\Documents\GitHub\penguinplank
git fetch origin main

# Check if PR #73 commits are in origin/main
$pr73HeadCommit = "3e8f544" # Latest commit on feature/shopify-auto-sync
$merged = git branch -r --contains $pr73HeadCommit | Select-String "origin/main"

if ($merged) {
    Write-Host "✓ PR #73 has been merged into main"
} else {
    Write-Host "⏳ PR #73 not yet merged, waiting..."
}
```

### 2. Fetch Latest Origin

```powershell
cd C:\Users\Bret\Documents\GitHub\penguinplank\.worktrees\faire-connector
git fetch origin
```

**Expected output:**
```
remote: Enumerating objects: ...
remote: Counting objects: ...
Fetching origin
From https://github.com/bdowell/penguinplank
   8672ef3..{new-sha}  main       -> origin/main
```

### 3. Rebase feature/faire-connector onto origin/main

```powershell
cd C:\Users\Bret\Documents\GitHub\penguinplank\.worktrees\faire-connector
git rebase origin/main
```

**Expected output (clean rebase):**
```
Successfully rebased and updated refs/heads/feature/faire-connector.
```

**If conflicts occur:**
```
Auto-merging {file}
CONFLICT (content): Merge conflict in {file}
error: could not apply {commit}...
```

**Conflict Resolution (if needed):**
- Most likely conflict: None (Faire connector is new code, PR #73 adds UnifiedOrders.cs)
- If `.gitattributes`, `Directory.Build.props`, or shared config conflicts, resolve manually
- After resolution: `git add {files}` then `git rebase --continue`

### 4. Verify Rebase Success

```powershell
# Check that feature/faire-connector now includes PR #73 commits
git log --oneline --graph -10

# Verify UnifiedOrders.cs exists
Test-Path src\PenguinPlank.Web\Fulfillment\UnifiedOrders.cs
# Expected: True

# Verify Set-FaireApiKey.ps1 exists
Test-Path deploy\Set-FaireApiKey.ps1
# Expected: True

# Verify OrdersPage.razor has unified screen
Select-String -Path src\PenguinPlank.Web\Pages\Costing\OrdersPage.razor -Pattern "UnifiedOrder" -Quiet
# Expected: True
```

### 5. Update Workflow Prompt (if needed)

**Check if ShopifyOrderSyncHostedService reference path is still valid:**
```powershell
Test-Path src\PenguinPlank.Api\Workers\ShopifyOrderSyncHostedService.cs
# Expected: True (from PR #73)
```

**No changes needed if:**
- UnifiedOrders.cs exists (from PR #73)
- OrdersPage.razor unified screen exists (from PR #73)
- Shopify worker exists as reference pattern (from PR #73)

### 6. Resume Workflow

**Via Kiro tool call:**
```json
{
  "tool": "update_workflow",
  "workflowId": "wf_8624136579aa2bfe",
  "action": "update_status",
  "status": "running"
}
```

**Expected:**
- Workflow resumes from paused state
- Code step begins implementation using rebased branch
- UnifiedOrders.cs available for Faire integration
- OrdersPage.razor unified screen available

### 7. Monitor Workflow Progress

**Workflow notifications will arrive via send_message:**
- Code step: Implementation progress
- Review step: Code review findings
- Merge step: Final integration

**Check workflow status:**
```json
{
  "tool": "inspect_workflow",
  "workflowId": "wf_8624136579aa2bfe"
}
```

## Manual Verification Checklist

After rebase and before resuming workflow:

- [ ] `git log` shows PR #73 commits in history
- [ ] `src/PenguinPlank.Web/Fulfillment/UnifiedOrders.cs` exists
- [ ] `src/PenguinPlank.Web/Pages/Costing/OrdersPage.razor` contains unified screen
- [ ] `deploy/Set-FaireApiKey.ps1` exists with secure stdin implementation
- [ ] No git conflicts remain (`git status` clean)
- [ ] Build succeeds: `dotnet build -warnaserror`
- [ ] Existing tests pass: `dotnet test --no-build`

## Rollback Plan (if rebase fails)

```powershell
# Abort rebase
git rebase --abort

# Reset to pre-rebase state
git reset --hard origin/feature/faire-connector

# Report issue and wait for manual resolution
```

## Post-Workflow Completion Actions

After workflow completes implementation:

1. **Execute Verification Cases:**
   - Case 1: Order deduplication and preservation
   - Case 2: Multi-page sync failure and recovery
   - Case 3: Concurrency control and planning updates
   - Case 4: Migration and CI validation

2. **Build and Test:**
   ```powershell
   dotnet build -c Debug -warnaserror
   dotnet format --verify-no-changes
   dotnet test --no-build
   ```

3. **Commit Verification Results:**
   ```powershell
   git add .agents/tasks/faire-connector/fixtures/
   git commit -m "Faire connector: verification fixtures and expected outcomes"
   ```

4. **Push and Open PR #74:**
   ```powershell
   git push origin feature/faire-connector
   # Open PR on GitHub: feature/faire-connector → main
   ```

5. **Link to PR #73:**
   - PR description: "Builds on #73 (unified Orders screen)"
   - Verification results attached
   - Migration reviewed but not applied

## Estimated Timeline

- **PR #73 merge detection:** Immediate (GitHub webhook or polling)
- **Fetch + rebase:** 1-2 minutes
- **Workflow resume:** Immediate
- **Implementation (code + review steps):** 2-4 hours (workflow automated)
- **Verification execution:** 1-2 hours (fixture-based, local)
- **PR #74 ready:** ~6 hours total after PR #73 merges

## Current Status

**Workflow:** wf_8624136579aa2bfe (paused)  
**Branch:** feature/faire-connector (based on origin/main 8672ef3)  
**Waiting for:** PR #73 merge  
**Next action:** Fetch, rebase, resume workflow
