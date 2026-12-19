const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { HOOKS, commandFor, installed, withHook, withoutHook, copyHooks } = require('./install-hooks.js');

const hooksDir = 'C:/Users/rsper/.claude/hooks';
const hook = HOOKS[0];
const command = commandFor(hooksDir, hook);
const other = { hooks: [{ type: 'command', command: 'node "C:/Users/rsper/.claude/hooks/plan-intercept.js"' }] };

test('the command points at the hook in the shared hooks folder', () => {
  assert.equal(command, `node "${hooksDir}/worktree-check.js"`);
});

test('install adds the hook to empty settings', () => {
  const next = withHook({}, command, hook);
  assert.equal(installed(next, hook), true);
  assert.equal(next.hooks.UserPromptSubmit[0].hooks[0].command, command);
});

test('install keeps other hooks and keys', () => {
  const next = withHook({ model: 'x', hooks: { UserPromptSubmit: [other] } }, command, hook);
  assert.equal(next.model, 'x');
  assert.equal(next.hooks.UserPromptSubmit.length, 2);
  assert.deepEqual(next.hooks.UserPromptSubmit[0], other);
});

test('install twice does not duplicate', () => {
  const once = withHook({}, command, hook);
  assert.deepEqual(withHook(once, command, hook), once);
});

test('an entry left by another clone is replaced, not duplicated', () => {
  const old = withHook({}, 'node "C:/old/clone/.claude/hooks/worktree-check.js"', hook);
  const next = withHook(old, command, hook);
  assert.equal(next.hooks.UserPromptSubmit.length, 1);
  assert.equal(next.hooks.UserPromptSubmit[0].hooks[0].command, command);
});

test('remove deletes only this hook and drops empty keys', () => {
  const before = { hooks: { UserPromptSubmit: [other] } };
  const removed = withoutHook(withHook(before, command, hook), hook);
  assert.deepEqual(removed, before);
  assert.equal(installed(removed, hook), false);
  assert.deepEqual(withoutHook(withHook({}, command, hook), hook), {});
});

test('copy writes the hook into the shared folder and reports what changed', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hooks-src-'));
  const target = fs.mkdtempSync(path.join(os.tmpdir(), 'hooks-dst-'));
  try {
    fs.writeFileSync(path.join(dir, 'worktree-check.js'), 'v1');
    assert.deepEqual(copyHooks([dir], target, ['worktree-check.js']), ['worktree-check.js']);
    assert.equal(fs.readFileSync(path.join(target, 'worktree-check.js'), 'utf8'), 'v1');
    assert.deepEqual(copyHooks([dir], target, ['worktree-check.js']), []);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
    fs.rmSync(target, { recursive: true, force: true });
  }
});

test('copy from the shared folder onto itself is a no-op', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hooks-self-'));
  try {
    fs.writeFileSync(path.join(dir, 'worktree-check.js'), 'v1');
    assert.deepEqual(copyHooks([dir], dir, ['worktree-check.js']), []);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});