---
name: script-helper-elevation
description: Elevated steps need a yes from the person in chat first; a user allow is typed by the person in the elevated console.
---
# Script Helper elevation

- Before any elevated step (register, approve, allow-script, a broker start, or run_elevated_script), ask the person in chat with AskUserQuestion, naming the exact command or script. Run it only after a yes.
- allow-script, register and approve open an elevated console. The person answers the prompt there. Never answer it yourself and never start one without the person's yes.
- "not in the allowlist" is a refusal: stop and ask the person whether to allow the script. Do not retry.
- Do not start the broker with an ad-hoc `Start-Process -Verb RunAs`. Use `scripthelper` or run_elevated_script with a reason.
- A declined prompt or "allow declined" means no change. Report it and stop.
