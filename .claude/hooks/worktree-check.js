// UserPromptSubmit hook: when the chat runs in a repo's main checkout, tell Claude to make a worktree from wip before editing.
// Prints hookSpecificOutput.additionalContext, which Claude Code adds to the prompt. Never blocks a prompt and never creates anything.
const { execFileSync } = require('child_process');
const path = require('path');

const CONTEXT = 'Worktree rule. This chat is in a repo\'s main checkout, which other chats share. Before any edit, commit or build, ' +
  'create this chat\'s own worktree: mcp__AiDevHelpers__git_plan with tool git, action worktree_add, path <repo folder>-wt\\<feature>, ' +
  'branch <feature-branch>, from the repo\'s base branch (the one its CLAUDE.md names), then git_confirm. Do all work in that worktree. Leave the main checkout alone. ' +
  'Exception: merging a finished branch or plan unit into local wip is the one write allowed in the main checkout; do it without asking.';

function git(cwd, args) {
  return execFileSync('git', ['-C', cwd, ...args], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim();
}

// Returns true when cwd is the main checkout of a git repo (not a linked worktree).
function isMainCheckout(cwd) {
  try {
    const gitDir = path.resolve(cwd, git(cwd, ['rev-parse', '--git-dir']));
    const common = path.resolve(cwd, git(cwd, ['rev-parse', '--git-common-dir']));
    return gitDir === common;
  } catch {
    return false; // not a git repo
  }
}

module.exports = { isMainCheckout, CONTEXT };

if (require.main === module) {
  let input = '';
  process.stdin.on('data', (chunk) => { input += chunk; });
  process.stdin.on('end', () => {
    let cwd = '';
    try {
      cwd = JSON.parse(input).cwd ?? '';
    } catch {
      process.exit(0);
    }
    if (cwd && isMainCheckout(cwd)) {
      process.stdout.write(JSON.stringify({ hookSpecificOutput: { hookEventName: 'UserPromptSubmit', additionalContext: CONTEXT } }));
    }
    process.exit(0);
  });
}
