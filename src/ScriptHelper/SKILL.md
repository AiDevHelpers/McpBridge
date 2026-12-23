---
name: script-helper-elevation
description: Elevated steps need a yes from the person in chat first; a user allow is typed by the person in the elevated console.
---
# Script Helper elevation

- Before any elevated step (register, approve, allow-script, a broker start, or run_elevated_script), ask the person in chat with AskUserQuestion, naming the exact command or script. Run it only after a yes.
- After the person's yes in chat, add `--approved-in-chat` to `register`, `approve`, `approve-all` and `tools`. It stands for that yes and skips the console question; without it the step is refused ("needs a yes in chat first"). Only a script listed in the repo's `.aidevhelpers/elevated.json` can be approved; to run a new script, add it to the manifest with a pin first.
- allow-script has no such flag: it opens an elevated console the person answers. Never answer it yourself. Prefer `approve ... --approved-in-chat` for manifest scripts.
- "not in the allowlist" is a refusal: stop and ask the person whether to allow the script. Do not retry.
- Do not start the broker with an ad-hoc `Start-Process -Verb RunAs`. Use `scripthelper` or run_elevated_script with a reason.
- A declined prompt or "allow declined" means no change. Report it and stop.
