const test = require('node:test');
const assert = require('node:assert/strict');
const { CONTEXT } = require('../.claude/hooks/worktree-check.js');

test('a merge of a finished branch or plan unit into local wip needs no question', () => {
  assert.match(CONTEXT, /merg\w+ a finished branch or plan unit into local wip/);
  assert.match(CONTEXT, /without asking/);
  assert.doesNotMatch(CONTEXT, /when the user asks/);
});

test('the merge into wip stays the only write allowed in the main checkout', () => {
  assert.match(CONTEXT, /Leave the main checkout alone/);
  assert.match(CONTEXT, /the one write allowed in the main checkout/);
});
