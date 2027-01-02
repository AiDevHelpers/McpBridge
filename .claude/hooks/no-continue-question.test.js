const assert = require('assert');
const { execFileSync } = require('child_process');
const fs = require('fs');
const path = require('path');
const { decide } = require('./no-continue-question');

const plan = '{"type":"assistant","message":{"content":[{"type":"tool_use","name":"mcp__AiDevHelpers__plan"}]}}';
const run = (text, extra = {}, transcript = plan) => decide({ last_assistant_message: text, ...extra }, transcript);

for (const q of [
  'Should I continue with the fixtures and the helper dispatch next?',
  "Should I run unit 2's review inline in this session, or would you approve the reviewer subagent?",
  'Should I start the red tests now, or wait?',
  'Do you want me to proceed with unit 3?',
  'Should I finish the open unit 1 items now?',
]) assert.strictEqual(run(q)?.decision, 'block', q);

for (const ok of [
  'Should I continue and push to main?',
  'Should I merge it into wip?',
  'Which cap should the dedup use?',
  'Unit 3 is done.',
]) assert.strictEqual(run(ok), null, ok);

assert.strictEqual(run('Should I continue?', { stop_hook_active: true }), null, 'blocks once only');
assert.strictEqual(run('Should I continue?', {}, ''), null, 'ignores sessions with no plan');

for (const left of [
  'Unit 2 is still in progress. Left in it: the VS Code helper and the lite gate. Nothing is committed yet.',
  'Unit 1 is not implemented.',
  'The routing tests are still open.',
]) assert.strictEqual(run(left)?.decision, 'block', left);
assert.strictEqual(run('All units are done and pushed.'), null);
assert.strictEqual(run('Unit 2 is still in progress.', { stop_hook_active: true }), null);

assert.strictEqual(run('The hook now blocks "still in progress" and `nothing is committed`.'), null, 'quoted phrases are not a report');

// End to end, reading the last message from the transcript.
const dir = fs.mkdtempSync(path.join(require('os').tmpdir(), 'stop-hook-'));
const file = path.join(dir, 'stop-hook-transcript.jsonl');
fs.writeFileSync(file, plan + '\n' + JSON.stringify({ type: 'assistant', message: { content: [{ type: 'text', text: 'Should I continue?' }] } }) + '\n');
const out = execFileSync('node', [path.join(__dirname, 'no-continue-question.js')], { input: JSON.stringify({ transcript_path: file }) }).toString();
assert.strictEqual(JSON.parse(out).decision, 'block');
fs.rmSync(dir, { recursive: true });
console.log('ok');
