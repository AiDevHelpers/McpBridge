// UserPromptSubmit hook (auto intercept). Adds context to the prompt, never blocks it:
// - a plan request: create the plan with the aidevtools plan tool;
// - a chat in a repo's main checkout: create its own worktree from wip first (worktree-check.js).
const VERB = '(?:make|write|create|draft|plan|outline|sketch|update|revise|break)';
const PLAN_REQUEST = new RegExp(`\\b${VERB}\\b[^.?!\\n]{0,40}\\bplan\\b`, 'i');
const PLAN_THIS = /\bplan (?:this|it|that)\b/i;
const PLANS_FOLDER = /docs\/plans/i;
const { isMainCheckout, CONTEXT: WORKTREE_CONTEXT } = require('./worktree-check.js');

const CONTEXT = 'Planning request. Call the mcp__AiDevHelpers__skill_get tool with name make-plan and follow that text: ask open questions first, then create the plan with the mcp__AiDevHelpers__plan ' +
  'tool (action create, name a lowercase slug such as 2026-12-15-topic, title, units as a JSON array of {title, body}) so it is ' +
  'saved to docs/plans. Do not write the plan file by hand, and do not use plan mode, unless the user asks for that.';

function matchesPlanRequest(prompt) {
  const text = String(prompt ?? '');
  return PLAN_REQUEST.test(text) || PLAN_THIS.test(text) || PLANS_FOLDER.test(text);
}

// The context lines for one prompt; empty when neither rule applies.
function contextsFor(prompt, cwd) {
  const out = [];
  if (matchesPlanRequest(prompt)) {
    out.push(CONTEXT);
  }
  if (cwd && isMainCheckout(cwd)) {
    out.push(WORKTREE_CONTEXT);
  }
  return out;
}

module.exports = { matchesPlanRequest, contextsFor };

if (require.main === module) {
  let input = '';
  process.stdin.on('data', (chunk) => { input += chunk; });
  process.stdin.on('end', () => {
    let data = {};
    try {
      data = JSON.parse(input);
    } catch {
      process.exit(0);
    }
    const contexts = contextsFor(data.prompt ?? '', data.cwd ?? '');
    if (contexts.length > 0) {
      process.stdout.write(JSON.stringify({ hookSpecificOutput: { hookEventName: 'UserPromptSubmit', additionalContext: contexts.join('\n\n') } }));
    }
    process.exit(0);
  });
}