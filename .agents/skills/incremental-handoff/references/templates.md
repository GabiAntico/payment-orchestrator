# Templates

## Plan issue

Only for plans with two or more PRs. Title: `Plan: <topic>`. Label: `plan`.

```markdown
## Request

<what the user asked, in one or two lines>

## Done when

- <acceptance criteria>

## Constraints and authorizations

- Authorized: <e.g. commit, push, draft PRs, issues>
- Not authorized: <e.g. merge, deploy>
- Constraints: <scope limits, things that must not change>

## PRs

- [x] 1. <purpose> — #12
- [ ] 2. <purpose> — #13 (draft, in progress)
- [ ] 3. <purpose>

## Next step

<exactly one concrete action; points to the handoff comment of the current PR>

## Follow-ups (out of scope)

- <found during the work, not done here>
```

## Handoff comment

Posted once on the draft PR and edited in place. The first line is the marker.

```markdown
<!-- handoff -->

**Handoff** · updated <YYYY-MM-DD HH:MM> by <owner> · status: <Active | Blocked | Ready for review>
Plan: #<issue> (or "single PR") · Base: <branch> · HEAD: <short sha>

### Increments

- **1. <name>** — Verified · <short sha> · `<check command>` → <result>
- **2. <name>** — In progress · <owner>, <date>
  - Done when: <verifiable condition>
  - Files in play: <paths>
  - Checks: not run yet
  - Notes, failed attempts and why: <…>
- **3. <name>** — Pending

### Next step

<exactly one concrete action>

### Resume notes

- <date, owner>: <what was found on resume and what was decided>
```

Keep it short: a verified increment is one line, and the details live in its commit.

### Finding and editing it with the GitHub CLI

```sh
# Open work
gh issue list --label plan --state open
gh pr list --state open --draft

# Current handoff comment of PR <n> (the newest one with the marker)
gh api "repos/{owner}/{repo}/issues/<n>/comments" --paginate \
  --jq '[.[] | select(.body | startswith("<!-- handoff -->"))] | last | {id, user: .user.login, body}'

# Create it, or update it in place (body written to a temporary file outside the repository)
gh pr comment <n> --body-file <file>
gh api -X PATCH "repos/{owner}/{repo}/issues/comments/<id>" -F body=@<file>
```

## Local fallback

Only when there is no remote, or pushing and opening PRs is not authorized. File: `.handoff/<topic>.md`, with `.handoff/` added to `.git/info/exclude`. Content: the plan issue sections followed by the handoff comment sections. Delete it once its work is merged.

## PR description

The final description, written when the PR is marked ready for review:

```markdown
## Summary

<what changes and why, in 1–3 sentences>

## Changes

- <grouped by area>

## How it was verified

- `<command>` → <result>
- <manual checks, screenshots>

## Out of scope / follow-ups

- <…>

Part <n> of <m> of #<plan issue>. <"Closes #<plan issue>" on the last PR>
```

Drop the last line for a single-PR change.

## Resume prompt

Give this to the user when stopping before the work is done:

> Resume the work in <PR link, or plan issue link>. Read the repository instructions, the plan issue and the PR's handoff comment, check the real state of the branch and the PR, report any differences from the handoff, and continue from "Next step" only if it is safe. Ask me about any unclear or conflicting change. Authorized in this session: <…>.

## Example: resuming after an unexpected interruption

The handoff comment as the previous agent left it:

```markdown
- **1. Projects data and repository** — Verified · a1b2c3d · `pnpm test` → 14 passed
- **2. `ProjectCard` component** — In progress · agent-A, 2026-12-06
  - Done when: the card renders title, summary and tags; `project-card.spec.ts` passes.
  - Files in play: `project-card.ts` (new), `projects-page.ts` (wired in increment 3)
  - Checks: not run yet
```

The resume note the next agent added, from another machine:

```markdown
- 2026-12-06, agent-B: the remote HEAD is a1b2c3d, as recorded; nothing of increment 2 was
  pushed, so it starts over from its done-condition. The PR's CI is green. Next step unchanged.
```

What made the resume safe: the last pushed commit was recorded with its evidence, the open increment had a verifiable done-condition, and the agent checked the remote instead of trusting the `In progress` status.
