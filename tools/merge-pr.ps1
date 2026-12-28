# Merges one open PR safely: rebase onto current origin/main, run the local CI, then push (with lease) and squash-merge.
#   powershell -File tools/merge-pr.ps1 416             the whole run
#   powershell -File tools/merge-pr.ps1 416 -DryRun     rebase and CI only; nothing is pushed or merged
# A session's green CI on an old base does not prove the merge (PR #415 broke main that way), so CI always runs here.
# On a rebase conflict it stops with the rebase in progress in the PR's worktree: resolve the files, `git rebase --continue`,
# then run this again: the branch then differs from origin both ways, which is accepted when origin still holds the commit this
# script saw when it stopped (recorded in the worktree's git dir), so nobody else's push is overwritten.
# Uses the branch's existing worktree, or makes one under .claude/worktrees/merge-<n>.
param(
    [Parameter(Position = 0, Mandatory)][int]$Pr,
    [switch]$DryRun
)

$ErrorActionPreference = 'Continue'
$repo = Split-Path $PSScriptRoot -Parent

function Fail([string]$message, [int]$code = 1) {
    Write-Host "MERGE STOPPED: $message"
    exit $code
}

$info = gh pr view $Pr --json state,headRefName,baseRefName,title | ConvertFrom-Json
if (-not $info) { Fail "PR $Pr not found" }
if ($info.state -ne 'OPEN') { Fail "PR $Pr is $($info.state), not open" }
if ($info.baseRefName -ne 'main') { Fail "PR $Pr targets $($info.baseRefName), not main" }
$branch = $info.headRefName
Write-Host "PR $Pr '$($info.title)' from $branch"

git -C $repo fetch -q origin
$worktree = $null
$lines = git -C $repo worktree list --porcelain
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -like 'worktree *') { $path = $lines[$i].Substring(9) }
    if ($lines[$i] -eq "branch refs/heads/$branch") { $worktree = $path }
}
if (-not $worktree) {
    $worktree = Join-Path $repo ".claude/worktrees/merge-$Pr"
    git -C $repo branch -f $branch "origin/$branch" 2>$null | Out-Null
    git -C $repo worktree add -q $worktree $branch
    if ($LASTEXITCODE) { Fail "could not make a worktree for $branch" }
}
Write-Host "worktree: $worktree"

if (Test-Path (Join-Path (git -C $worktree rev-parse --git-dir) 'rebase-merge')) { Fail "a rebase is in progress in $worktree; finish it first" }
if (git -C $worktree status --porcelain --untracked-files=no) { Fail "$worktree has uncommitted changes" }
$local = git -C $worktree rev-parse HEAD
$remote = git -C $worktree rev-parse "origin/$branch"
# Written when a rebase conflict stops the run: the origin commit the rebase replaces. A rerun after `git rebase --continue` finds
# the branch rebased (ahead and behind origin); that is expected as long as origin still holds this commit.
$marker = Join-Path (git -C $worktree rev-parse --git-dir) "merge-pr-$Pr.remote"
$resolved = (Test-Path $marker) -and ((Get-Content $marker -TotalCount 1).Trim() -eq $remote)
if ($local -ne $remote) {
    $ahead = git -C $worktree rev-list --count "origin/$branch..HEAD"
    $behind = git -C $worktree rev-list --count "HEAD..origin/$branch"
    if ([int]$behind -gt 0 -and [int]$ahead -eq 0) { git -C $worktree merge -q --ff-only "origin/$branch" }
    elseif ([int]$behind -gt 0 -and $resolved) { Write-Host "continuing after a resolved rebase (origin still at $($remote.Substring(0, 7)))" }
    elseif ([int]$behind -gt 0 -and (Test-Path $marker)) { Fail "origin/$branch moved since the rebase conflict ($ahead ahead, $behind behind); sort it out by hand" }
    elseif ([int]$behind -gt 0) { Fail "the local $branch and origin differ both ways ($ahead ahead, $behind behind); sort it out by hand" }
}

git -C $worktree rebase -q origin/main
if ($LASTEXITCODE) {
    $conflicts = git -C $worktree diff --name-only --diff-filter=U
    Set-Content -Encoding ascii $marker $remote
    Fail "rebase conflict in: $($conflicts -join ', '). Resolve in $worktree, git rebase --continue, run again." 2
}
Write-Host "rebased onto origin/main $(git -C $worktree rev-parse --short origin/main): $(git -C $worktree rev-list --count origin/main..HEAD) commit(s)"

$ci = Join-Path $worktree 'tools/ci.ps1'
$log = Join-Path $repo "artifacts/merge-$Pr-ci.log"
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
Write-Host "running CI (log: $log)"
powershell -NoProfile -File $ci *> $log
$ciExit = $LASTEXITCODE
$verdict = (Get-Content $log | Where-Object { $_ -match '^CI (PASS|FAIL)' } | Select-Object -Last 1)
if (-not $verdict) { $verdict = "CI exit $ciExit (no summary line; see the log)" }
Write-Host $verdict
if ($ciExit) { Fail "CI did not pass" }

if ($DryRun) { Write-Host "dry run: rebased and tested, nothing pushed or merged"; exit 0 }

# The lease names the origin commit seen at the start, so a push made by someone else meanwhile is refused, not overwritten.
git -C $worktree push -q "--force-with-lease=refs/heads/${branch}:$remote" origin "HEAD:$branch"
if ($LASTEXITCODE) { Fail "push of $branch was refused" }
Remove-Item -ErrorAction SilentlyContinue $marker
Start-Sleep 3
gh pr merge $Pr --squash
$state = gh pr view $Pr --json state -q .state
if ($state -ne 'MERGED') { Fail "gh did not merge PR $Pr (state $state)" }
Write-Host "MERGED PR $Pr ($verdict)"
