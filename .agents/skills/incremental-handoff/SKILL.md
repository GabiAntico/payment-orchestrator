---
name: incremental-handoff
description: Deliver features, fixes and refactors as a sequence of small, verified, independently mergeable PRs, and keep a handoff on the remote (a plan issue plus a comment on the draft PR) so another agent, machine or person can resume after an interruption such as a token limit, a crash or a new session. Use when work spans more than one step or PR, when the user asks for small increments, small PRs or a handoff, or when resuming unfinished work. Skip for one-shot edits.
---

# Incremental delivery with handoff

Two goals:

1. **Quality.** Work lands as small PRs with one purpose each: easy to review, understand and revert.
2. **Continuity.** Whoever is working can be cut off at any moment, without warning and without a chance to write anything. Anyone else (another agent, another machine, a person) resumes from the pushed commits plus the handoff, never from memory or a previous conversation.

Keep the protocol light. The handoff records intent, status, decisions and evidence. Whatever git already shows (diffs, file contents, commit messages) is read from git, not copied into the handoff.

## Authority order

1. The user's current instructions and authorizations.
2. The repository instructions (`AGENTS.md`, `CLAUDE.md`, `CONTRIBUTING.md`, …): branch names, commands, commit and merge conventions. This skill never overrides them; it fills the gaps.
3. The real state of the repository and the remote: branches, commits, PRs, CI.
4. The handoff: a claim to verify, not proof.

## Units of work

| Unit          | What it is                                                           | Size                                                                     | Durable checkpoint                   |
| ------------- | -------------------------------------------------------------------- | ------------------------------------------------------------------------ | ------------------------------------ |
| **Plan**      | The whole request, split into PRs                                    | Any                                                                      | The plan issue (only if 2+ PRs)      |
| **PR**        | One purpose, independently mergeable, leaves the base branch working | Reviewable in ~15 minutes; aim for under ~400 hand-written changed lines | The draft PR and its handoff comment |
| **Increment** | One step inside a PR: one commit, pushed                             | Minutes to about an hour; the build stays green                          | The pushed commit                    |

### Slicing a plan into PRs

- **One purpose per PR**: a refactor, a feature slice or a fix. Never mix a refactor with a behavior change; land preparatory refactors first, in their own PR.
- **Vertical slices.** Prefer a slice that works end to end (data, logic, UI and tests for one capability) over horizontal layers that do nothing until the last PR.
- **The base branch stays releasable.** Every PR passes the checks and leaves nothing half-wired. Code that is not ready stays unreachable (not routed, behind a flag, unused) instead of breaking existing flows.
- **Tests, docs and decision records ship with the change** they describe, in the same PR.
- **Mechanical changes in their own PR**: renames, moves, formatting, dependency bumps, generated files.
- **Split when a PR outgrows its purpose or size.** Finish and open what is coherent; move the rest to a new PR in the plan.
- **Sequential over stacked.** Branch each PR from the updated base branch. Stack PRs only when waiting would block the work, and record the stack in the plan.

## Where the handoff lives

The handoff lives on the remote, next to the work, so any machine, agent or person can read it. Never as files committed to the repository.

- **Plan issue** (only when the plan has two or more PRs): an issue labelled `plan` with the request, acceptance criteria, constraints, the PR checklist and the next step. The last PR closes it (`Closes #<issue>`).
- **Handoff comment** on the current PR, which is a **draft** while work is in progress: one comment whose first line is `<!-- handoff -->`, edited in place on every update. It holds the increments, their evidence, notes and the next step. It is not part of the PR description, because many repositories use the description as the merge commit message.
- **Push after every verified increment.** Only pushed work survives a lost machine. Uncommitted changes are local by nature, which is why increments stay small.
- **Local fallback:** when there is no remote, or pushing and opening PRs is not authorized, use `.handoff/<topic>.md` at the repository root, excluded through `.git/info/exclude` (never `.gitignore`, never committed). Move it to the remote as soon as that is authorized.

Templates for all of them: [references/templates.md](references/templates.md). Commands below use the GitHub CLI; use the equivalent for other forges.

### Lifecycle: close, do not accumulate

- Remote handoffs close themselves: merging closes the PR, and the last PR closes the plan issue. They stay on the forge as history, out of the way.
- **Only open items are current.** To find work in progress, look at open `plan` issues and open draft PRs, never at closed ones (unless the user asks for history).
- If you cannot edit the existing handoff comment (it belongs to another account), post a new one with the same marker and a `Supersedes <link>` line. The newest comment with the marker is the current one.
- Delete a local fallback file once its work is merged. It has no history value and would mislead the next reader.
- Close a plan issue that is abandoned or superseded, with a one-line reason. Never leave stale plans open.

## Start

1. Read the repository instructions, then look for an open handoff for this work: `gh issue list --label plan --state open`, `gh pr list --state open --draft`. If one exists, follow [Resume](#resume-after-an-interruption) instead.
2. Get the authorizations the protocol needs (commit, push, open draft PRs and issues) plus anything else the work implies (merge, deploy, full test suite). They come from the user or the repository instructions. If unclear, ask once; record the answer in the handoff.
3. Plan the PRs. Confirm the plan with the user when it has two or more PRs or makes non-obvious trade-offs.
4. **Before editing code**, record the starting point: create the plan issue (two or more PRs), or for a single PR keep the first increment short so the draft PR opens quickly.
5. Create the branch from the updated base branch. After the first verified commit, push it, open a draft PR (linked to the plan issue) and post its handoff comment.

## Increment loop

1. **Pick** the next increment: one concrete goal and a verifiable done-condition.
2. **Claim** it: mark it `In progress` in the handoff comment (owner, date) before editing.
3. **Implement** only that. Anything else you notice goes to the follow-ups list, not into this increment.
4. **Verify**: focused tests for what changed, plus the fast checks the repository requires (format, lint, typecheck). Record the exact commands and their real results.
5. **Self-review** the diff as a strict reviewer would: remove debug and dead code and unrelated changes; check naming, edge cases, error handling, tests and docs.
6. **Commit and push**, following the repository's commit conventions. The pushed commit is the most durable checkpoint.
7. **Record**: update the handoff comment with status, commit, evidence, problems and the next step. Then pick the next increment.

Never keep two increments open. If one cannot be finished, mark it `Blocked`, or leave it isolated (not wired into existing flows) and documented.

## Closing a PR

1. All its increments are `Verified`, and the full checks the repository requires pass. If something was not run, record exactly what and why.
2. Self-review the whole diff against the base branch, not only the last commit.
3. Write the final PR description ([template](references/templates.md#pr-description)): what and why, how it was verified, what is out of scope, follow-ups and its place in the plan. Then mark the PR ready for review.
4. Answer every review comment, human or bot: fix it, or explain why the code stays as is. Never resolve a thread silently.
5. Merge only if authorized. Then tick the PR in the plan issue, update its next step, and start the next PR from the updated base branch.

## Context and budget

- Checkpoint at every natural boundary: after each pushed commit, before any long-running command, before any risky operation.
- When budget or context runs low, **stop implementing**. Bring the current increment to a safe state (finish and push it, or leave it isolated), update the handoff, and give the user the [resume prompt](references/templates.md#resume-prompt). A short, accurate handoff is worth more than one more half-finished edit.

## Resume after an interruption

1. Read the repository instructions, the open plan issue and the handoff comment of the open draft PR.
2. Collect the real state: branch and HEAD on the remote and locally, `git status` (including untracked files) if you are on the same machine, `git log <base>..HEAD`, and the PR's CI and review state.
3. Compare it with the handoff and list the differences: unrecorded commits, another HEAD, uncommitted changes, PRs or issues that changed state.
4. For each difference, decide whether it is safe to continue. Never assume an undocumented change can be discarded or overwritten. If its origin or intent is unclear, or someone else may be working on it, **stop and ask the user**.
5. Find the last **verifiable** point: the last pushed commit whose checks pass, or the last increment with recorded evidence. Treat an `In progress` increment as partial: inspect its diff and rerun its checks before building on it.
6. Do not repeat a possibly destructive or non-idempotent step (migration, rename, mass edit, reset, publish, merge) before confirming its current state.
7. Add a resume note to the handoff (what you found, what you decided) and continue from "Next step".

## Multiple agents and people

- Each increment records its owner (agent, session or person) and date.
- Do not edit files that an increment owned by someone else marks `In progress` without the user's confirmation.
- On overlap (the same files changed, an unexpected HEAD or commits), stop and report.
- One owner per branch at a time, unless the user says otherwise.

## Statuses

`Pending` · `In progress` · `Implemented, unverified` · `Verified` · `Verified with failures` · `Blocked` · `Done` (PR merged).

Written code is not done. Only `Verified` counts, and only for what the recorded checks actually cover.

## Safety

- No commit, push, PR, issue, merge, deploy or destructive operation without current authorization.
- Never delete or overwrite work you did not create in this session: uncommitted changes, untracked files, other branches or worktrees. No `reset --hard`, force push or `git clean` without explicit approval.
- No secrets, tokens, cookies or private data in handoffs, issues, commits or PR descriptions. On a public repository, everything in them is public.
- Never report checks as passing when they failed or did not run. Do not invent results, paths, commit hashes or statuses.
- Conflicts that need a decision go to the user. Never resolve them silently.
