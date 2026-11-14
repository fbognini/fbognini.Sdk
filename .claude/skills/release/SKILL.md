---
name: release
description: Commit pending changes, bump the fbognini.Sdk version and publish both packages to nuget.org through the tag-triggered workflow
disable-model-invocation: true
user-invocable: true
argument-hint: "[version, e.g. 4.1.0 or 4.1.0-alpha.1]"
allowed-tools: Bash, Read, Edit, Grep, Glob
effort: high
---

# Release fbognini.Sdk

Commit what is pending, pick the next SemVer version, bump it and publish. Publishing is the `publish` workflow in `.github/workflows/publish.yml`: pushing a `v*` tag packs `fbognini.Sdk` and `fbognini.Sdk.AspNetCore` with the version taken from the tag and pushes both to nuget.org. The two packages always share one version.

Requested version: `$ARGUMENTS` (empty means: propose one from the changes).

## Current state

- Current branch: !`git branch --show-current`
- Sync with remote: !`git status -sb | head -1`
- Status: !`git status --short`
- Staged diff: !`git diff --cached --stat`
- Unstaged diff: !`git diff --stat`
- Untracked files: !`git ls-files --others --exclude-standard`
- Latest tag: !`git describe --tags --abbrev=0 2>/dev/null || echo "none"`
- VersionPrefix in Directory.Build.props: !`grep -o '<VersionPrefix>[^<]*' Directory.Build.props`
- Latest version on nuget.org: !`curl -s https://api.nuget.org/v3-flatcontainer/fbognini.sdk/index.json | grep -o '"[0-9][^"]*"' | tail -1`
- Recent commits (for style reference): !`git log --format='%h %s%n%b' -10`

## Instructions

0. **Check the starting point.** Releases are cut from `main`, and committing straight on `main` is the normal flow in this repo.
   - If the current branch is not `main`, stop and ask the user how to proceed.
   - Run `git fetch origin --tags`. If `main` is behind `origin/main`, stop and tell the user: pulling or rebasing is their call.
   - The baseline of the release is the latest tag. Versions up to 3.4.0 were published by hand and never tagged: when there is no tag, the baseline is the latest version on nuget.org, and the commits to judge are the ones since the bump to that version in the history.
   - If there are no pending changes and no commits since the baseline, say there is nothing to release and stop.

1. **Commit the pending changes**, if any.
   - Read the actual diffs and the untracked files to understand what each change does.
   - Group them logically: one commit per coherent unit of work (a feature, a fix, a refactoring, an infrastructure change). Tests go in the same commit as the code they cover. Do NOT over-split: if everything belongs to one task, make one commit.
   - Grouping is per change, not per file: an unrelated hunk often hides inside a file that otherwise belongs to one group. Stage only the hunks of the group: save `git diff -- <file>` to the scratchpad, delete the hunks that belong elsewhere, `git apply --cached <patch>`, then check the result with `git diff --cached`. This leaves the working tree untouched. Never use `git add -p`, it is interactive.
   - Stage files by name with `git add <specific files>`, deletions included.
   - Commit foundational changes first when one group depends on another.
   - Message style: an English summary line in the imperative mood ("Add", "Fix", "Stop", "Let", "Rename") that says WHAT changed. Add a body only when the WHY is not obvious, written as one prose paragraph. No Conventional Commits prefixes (`feat:`, `fix:`), no Co-Authored-By, no AI references.
   - Use a HEREDOC for the message:
     ```
     git commit -m "$(cat <<'EOF'
     Summary line here

     Optional body explaining why.
     EOF
     )"
     ```

2. **Pick the version.** Read the log and `git diff <baseline>..HEAD -- src` to judge the impact on consumers of both packages.
   - Major: a public type or member removed, renamed or with a changed signature, a default behavior consumers rely on changed (what `LoggingHandler` logs by default included), a target framework dropped. Example: dropping `net6.0` and `net7.0` produced 4.0.0.
   - Minor: a new public type, member or option.
   - Patch: fixes only, with no new public surface.
   - A prerelease (`4.1.0-alpha.1`) is allowed when the user asks for one.
   - If `$ARGUMENTS` carries a version, validate it against the rules above and say so if it looks wrong, but let the user decide.
   - The version must be greater than the baseline, and `v<version>` must not exist locally (`git tag -l`) or on the remote (`git ls-remote --tags origin`), nor on nuget.org for either package.
   - Present the version with a one-line reason per bump-driving change, and wait for the user to confirm it.

3. **Verify the build.** Run `dotnet build --configuration Release`, `dotnet test --configuration Release` and `dotnet pack --configuration Release --output <scratchpad>`, the same steps the workflow runs. Check that the pack produced both `fbognini.Sdk` and `fbognini.Sdk.AspNetCore`. On failure stop and report the decisive error: a red build here is a red publish later.

4. **Bump the version.** Edit `<VersionPrefix>` in `Directory.Build.props` to the version without its prerelease suffix, nothing else, and commit only that file as `Bump version to <version>`. Skip the commit when `VersionPrefix` already matches.

5. **Ask for the go-ahead before anything leaves the machine.** Show `git log --oneline origin/main..HEAD` and the version, and state plainly that pushing the tag publishes both packages to nuget.org. A version published on nuget.org cannot be deleted, only unlisted, and its number can never be reused. Wait for an explicit yes given in this run.

6. **Push `main` and wait for CI.**
   - `git push origin main`.
   - Find the `build` run for the pushed commit with `gh run list --workflow build --branch main --commit <sha> --json databaseId,status` (it may take a few seconds to appear), then `gh run watch <id> --exit-status` with a timeout of at least 10 minutes.
   - If the run fails, show `gh run view <id> --log-failed` trimmed to the decisive lines and stop: do not tag.

7. **Tag and publish.**
   - Create an annotated tag on the bump commit whose message is the bare version: `git tag -a v<version> -m <version>`.
   - Push that tag alone: `git push origin v<version>`.
   - Find the `publish` run for the tag. If it sits in `waiting`, the `nuget` environment needs an approval: tell the user to approve it on GitHub, then watch it with `gh run watch <id> --exit-status`.
   - If it fails, show the failing step and stop. Do not delete or move the tag without asking. After a partial failure the escape hatch is a manual dispatch of the same workflow: `gh workflow run publish -f version=<version>`, safe because each push uses `--skip-duplicate`.

8. **Report.** Show `git log --oneline -5`, the tag, the two run URLs and the two package pages, `https://www.nuget.org/packages/fbognini.Sdk/<version>` and `https://www.nuget.org/packages/fbognini.Sdk.AspNetCore/<version>` (indexing can take a few minutes). List the consumer-facing changes in two or three lines, including anything consumers must do to adopt them.

## Rules

- NEVER use `git add -A` or `git add .`: always add specific files.
- NEVER amend, rebase or force-push.
- NEVER push before the explicit go-ahead of step 5. An approval from an earlier run does not count.
- NEVER use `git push --tags`: push the one release tag by name.
- NEVER move, delete or reuse a version tag that already exists.
- NEVER release one package without the other.
- If unsure about grouping, prefer fewer commits over many tiny ones.
