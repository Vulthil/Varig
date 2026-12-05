# Creates the GitHub repository for Varig with the same settings as Vulthil.SharedKernel,
# and pushes the current branch. Run it once, from the repository root, after the first
# commit, with the GitHub CLI signed in (gh auth status).
#
# It sets what the GitHub API can set. The steps that need a secret value or another
# website are printed at the end.

param(
    [string]$Owner = 'Vulthil',
    [string]$Name = 'Varig',
    [ValidateSet('public', 'private')]
    [string]$Visibility = 'public'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repo = "$Owner/$Name"
$description = 'Durable execution for .NET: workflows as plain C# methods that survive crashes, with only a NuGet package and your EF Core database.'

if (-not (git rev-parse --verify --quiet HEAD)) {
    throw 'The repository has no commit yet. Commit first, then run this script again.'
}

gh repo create $repo "--$Visibility" --source . --remote origin --push --description $description

# Merge settings: squash only, with the PR title as the subject (Conventional Commits).
gh repo edit $repo `
    --homepage "https://$($Owner.ToLowerInvariant()).github.io/$Name/" `
    --enable-issues `
    --enable-projects `
    --enable-wiki=false `
    --enable-squash-merge `
    --enable-merge-commit=false `
    --enable-rebase-merge=false `
    --enable-auto-merge `
    --delete-branch-on-merge `
    --allow-update-branch `
    --add-topic 'durable-execution,workflows,dotnet,efcore,postgresql'
gh api --method PATCH "repos/$repo" `
    -f squash_merge_commit_title=COMMIT_OR_PR_TITLE `
    -f squash_merge_commit_message=COMMIT_MESSAGES | Out-Null

# The automation workflows approve pull requests as github-actions[bot].
gh api --method PUT "repos/$repo/actions/permissions/workflow" `
    -f default_workflow_permissions=write `
    -F can_approve_pull_request_reviews=true

# The "Require PR" ruleset: main and servicing branches take changes only through a pull
# request with one approval and a green `build` check. Repository admins can bypass it.
$ruleset = @{
    name          = 'Require PR'
    target        = 'branch'
    enforcement   = 'active'
    bypass_actors = @(@{ actor_id = 5; actor_type = 'RepositoryRole'; bypass_mode = 'always' })
    conditions    = @{ ref_name = @{ include = @('~DEFAULT_BRANCH', 'refs/heads/v[0-9]*.[0-9]*'); exclude = @() } }
    rules         = @(
        @{ type = 'deletion' },
        @{ type = 'non_fast_forward' },
        @{
            type       = 'pull_request'
            parameters = @{
                allowed_merge_methods                     = @('merge', 'squash', 'rebase')
                dismiss_stale_reviews_on_push             = $false
                require_code_owner_review                 = $false
                require_extra_approval_for_unattributed_changes = $true
                require_last_push_approval                = $false
                required_approving_review_count           = 1
                required_review_thread_resolution         = $false
            }
        },
        @{
            type       = 'required_status_checks'
            parameters = @{
                do_not_enforce_on_create             = $false
                required_status_checks               = @(@{ context = 'build' })
                strict_required_status_checks_policy = $true
            }
        }
    )
}
$ruleset | ConvertTo-Json -Depth 10 | gh api --method POST "repos/$repo/rulesets" --input - | Out-Null

# The release automation labels its pull requests "automated".
gh label create automated --repo $repo --color 'ededed' --description 'Opened by a workflow' --force

Write-Host ''
Write-Host "Created https://github.com/$repo. Do these steps by hand:"
Write-Host ''
Write-Host '1. Secrets (each command asks for the value):'
Write-Host "   gh secret set CLAUDE_CODE_OAUTH_TOKEN --repo $repo   # from: claude setup-token"
Write-Host "   gh secret set AUTOMATION_TOKEN --repo $repo          # a PAT with Contents + Pull requests write on $repo"
Write-Host "   gh secret set NUGET_USER --repo $repo                # your nuget.org account name"
Write-Host '2. Claude GitHub app: add the repository at https://github.com/apps/claude (Configure).'
Write-Host "3. nuget.org: add a trusted publishing policy for $repo, workflow file release.yml."
Write-Host '4. GitHub Pages, after the first Documentation workflow run has created the gh-pages branch:'
Write-Host "   gh api --method POST repos/$repo/pages -f 'source[branch]=gh-pages' -f 'source[path]=/'"
