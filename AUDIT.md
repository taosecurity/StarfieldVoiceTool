# StarfieldVoiceTool: audits

## Release review of 0.10.1 (2026-11-27)

Backfilled on 2026-12-04 from NOTES.md; the review itself ran on the date in the heading.

- Code review (`/code-review high`) of the release diff, v0.10.0 onward, in four rounds. Rounds 1 to 3 each found 2 blocking problems and each was fixed before the next round. Round 4 (at fed80b7) was clean (0 blocking, no code changed).
- The blocking fixes: the window's "index locked" message now names a second open window as well as a CLI run; the CLI's Rebuild now clears the cache before it empties the index, as the window does; the version in `Directory.Build.props` and AGENTS.md was moved to 0.10.1; and PRIVACY.md now says the tool creates `Plugins.txt` on Linux when there is none and gives the Linux temp folder.
- Security review (`/security-review`) of the range v0.10.0..fed80b7, round 1: clean (0 findings). It checked the move of the Linux temp folder under the user's own app data (the shared `/tmp` planting risk is gone), the temp cleanup (top-level files only), and that archive paths are dictionary keys only, never file paths.
- Findings that don't block (older races and nits) were kept as leftovers; they are listed in NOTES.md and in the tool reviews notes.
