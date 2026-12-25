# StarfieldVoiceTool: audits

## Release review of 0.11.2 (2026-12-25)

- Code review (`/code-review high`) and security review (`/security-review`) of 73b18d7..36f6c66, six rounds. The last round was clean for blocking problems on the exact code that ships. Only documents changed after it.
- Round 1 (without older and minor findings) found nothing. Rounds 2 to 6 included them.
- Round 2 found 5. Two were fixed: English string files are read the same way as text in the plugin, and on Linux a plugin listed in other capital letters no longer stops every line from loading.
- Round 3 found 5. Two were fixed: loose string files no longer go unread because `Plugins.txt` uses other capital letters, and a changed loose string file refreshes the voice lines.
- Round 4 found 6, among them a mistake in the round 3 fix. The name matching was rewritten to follow the string files' own spelling. A loose translation of the game's own text shows 0 changed lines in 0.11.1 and 691 in 0.11.2.
- Round 5 found 7: one untrue sentence in the CHANGELOG and small corrections, all fixed but one. Round 6 found 6, none blocking.
- Security review: no findings in any round.
- Kept as leftovers: a damaged loose string file stops the voice lines from loading; on Linux, a plugin ending in `.ESM` in capitals does too; string files in other languages also refresh the cache; Windows folders set to be case-sensitive aren't handled; the game's own 11 voiced lines without text are logged as a warning.

## Release review of 0.11.1 (2026-12-17)

- Code review (`/code-review high`) and security review (`/security-review`) of v0.11.0..980e7d1, run as headless sessions, one round each. Both were clean for blocking problems; nothing was fixed.
- Code review: one important finding (the BnkExtractor commit must reach the fork before main and the v0.11.1 tag, which the release order already does) and one nit (the release job's checkout keeps credentials; hardening only, since no later step runs repo or artifact code).
- Security review: no findings. The BnkExtractor change (two `TargetFramework` lines, net6 to net10.0) was read by hand.
- Kept as a leftover: `persist-credentials: false` on the release job's checkout.

## Release review of 0.11.0 (2026-12-10)

- Code review (`/code-review high`) and security review (`/security-review`) of v0.10.1..498d4d0, run as headless sessions, four rounds.
- Round 1 found 6 nits and no blocking problem; the fixes were the window's startup log using the same three-part version, PRIVACY.md naming Steam library folders on Windows, and AUDIT.md no longer pointing at private notes.
- Rounds 2 to 4 found only nits and two older issues outside this change (a bad `--log` path ends in a .NET error, and an option value may start with a single dash); each round's docs-only fixes (the Xbox lookup in PRIVACY.md, the README exit-code wording, the log line wording) were reviewed by the next round. Round 4 was clean for blocking problems.
- Security review: no findings in any round.
- Kept as leftovers: the version line also shows on the console, `--help` and `--version` treat a bad option differently, and `--version` ignores the other options.

## Release review of 0.10.1 (2026-11-27)

Backfilled on 2026-12-04; the review itself ran on the date in the heading.

- Code review (`/code-review high`) of the release diff, v0.10.0 onward, in four rounds. Rounds 1 to 3 each found 2 blocking problems and each was fixed before the next round. Round 4 (at fed80b7) was clean (0 blocking, no code changed).
- The blocking fixes: the window's "index locked" message now names a second open window as well as a CLI run; the CLI's Rebuild now clears the cache before it empties the index, as the window does; the version in `Directory.Build.props` and AGENTS.md was moved to 0.10.1; and PRIVACY.md now says the tool creates `Plugins.txt` on Linux when there is none and gives the Linux temp folder.
- Security review (`/security-review`) of the range v0.10.0..fed80b7, round 1: clean (0 findings). It checked the move of the Linux temp folder under the user's own app data (the shared `/tmp` planting risk is gone), the temp cleanup (top-level files only), and that archive paths are dictionary keys only, never file paths.
- Findings that don't block (older races and nits) were kept as leftovers.
