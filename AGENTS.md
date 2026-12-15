# GAUNTLET: rules for every agent

Project overview, hard rules and layout: `CLAUDE.md` and `README.md`. Each scripts area has its own `AGENTS.md`.

## Git workflow

This is a solo project worked on by one person and their agents. History is kept on one branch, `main`, through small, well-described commits.

- Work and commit directly on `main`. Do not create feature, phase or "plan" branches, and do not open pull requests for your own work unless asked.
- Branch only when it is really needed, and keep the branch short-lived:
  - **Parallel agents.** Two agents must never edit the same checkout at once. Each parallel agent gets its own worktree, and so its own branch, off the latest `main`. It does one task and is merged back into `main` (fast-forward or rebase, so the history stays linear) and deleted as soon as the task is done, the same day.
  - **Risky experiments** (a netcode rewrite, a large refactor) may stay on a branch until they compile and pass the tests, then merge and delete it. CI runs on every push to `main`, and testers' builds come from it.
- Never leave a branch alive for days. `main` moves on, and an old branch goes stale and ends up duplicating work.
- Parallel agents work on different areas. Two branches that both change the same scene, prefab or other Unity YAML file make conflicts that are hard to resolve: run that work one after the other instead.
- A new worktree has its own `Library/` folder, so opening it in Unity means a full reimport the first time.
- Before committing, stage only the files your task changed. Another agent or the user may have uncommitted work in the same tree.
- Commit messages: a short imperative sentence with no prefix (e.g. "Add hitstun to Knockback mode (K2)").
