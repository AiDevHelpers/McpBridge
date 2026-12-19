const test = require('node:test');
const assert = require('node:assert/strict');
const { HOOKS, commandFor, installed, withHook, withoutHook } = require('./install-hooks.js');

const root = 'F:/source/McpBridge';
const hook = HOOKS[0];
const other = { hooks: [{ type: 'command', command: 'node "C:/Users/rsper/.claude/hooks/plan-intercept.js"' }] };

test('install adds the hook to empty settings', () => {
  const next = withHook({}, root, hook);
  assert.equal(installed(next, hook), true);
  assert.equal(next.hooks.UserPromptSubmit[0].hooks[0].command, commandFor(root, hook.file));
});

test('install keeps other hooks and keys', () => {
  const before = { model: 'x', hooks: { UserPromptSubmit: [other] } };
  const next = withHook(before, root, hook);
  assert.equal(next.model, 'x');
  assert.equal(next.hooks.UserPromptSubmit.length, 2);
  assert.deepEqual(next.hooks.UserPromptSubmit[0], other);
});

test('install twice does not duplicate', () => {
  const once = withHook({}, root, hook);
  assert.deepEqual(withHook(once, root, hook), once);
});

test('a moved clone replaces its own entry', () => {
  const old = withHook({}, 'C:/old/clone', hook);
  const next = withHook(old, root, hook);
  assert.equal(next.hooks.UserPromptSubmit.length, 1);
  assert.equal(next.hooks.UserPromptSubmit[0].hooks[0].command, commandFor(root, hook.file));
});

test('remove deletes only this hook', () => {
  const before = { hooks: { UserPromptSubmit: [other] } };
  const removed = withoutHook(withHook(before, root, hook), hook);
  assert.deepEqual(removed, before);
  assert.equal(installed(removed, hook), false);
});

test('remove drops empty keys and is a no-op on empty settings', () => {
  assert.deepEqual(withoutHook({}, hook), {});
  assert.deepEqual(withoutHook(withHook({}, root, hook), hook), {});
});