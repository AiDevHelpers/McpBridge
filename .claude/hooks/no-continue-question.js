// Stop hook: while a plan is being worked, reject a turn that ends by asking whether to continue,
// or by listing the work still left.
const fs = require('fs');

const ASK = /\b(?:(?:should|shall) (?:i|we)|(?:do you )?want me to|would you like me to)\s+(?:now\s+)?(?:continue|start|proceed|move on|go ahead|keep going|carry on|resume|finish|run\b[^.?!]*\breview)\b[^?\n]*\?/i;
// Questions about outward-facing or destructive steps must still reach the user.
const EXEMPT = /\b(push|merge|delete|remove|drop|release|publish|deploy|force|overwrite|reset|production|send)\w*/i;
const LEFT = /\b(?:still (?:in progress|open|pending|left)|left in it|left to do|remaining work|nothing is committed|not yet (?:committed|started|implemented)|is not (?:implemented|started|done))\b/i;
const PLAN_USE = /"name":"mcp__AiDevHelpers__plan"|"skill":"implement-plan"/;

function lastText(transcript) {
  const lines = transcript.split('\n');
  for (let i = lines.length - 1; i >= 0; i--) {
    let entry;
    try { entry = JSON.parse(lines[i]); } catch { continue; }
    if (entry.type !== 'assistant' || entry.isSidechain) continue;
    const text = (entry.message?.content ?? []).filter(c => c.type === 'text').map(c => c.text).join('\n');
    if (text) return text;
  }
  return '';
}

function decide(input, transcript) {
  if (input.stop_hook_active || !PLAN_USE.test(transcript)) return null;
  // Quoted and code spans only name a phrase; they do not report it.
  const text = (input.last_assistant_message ?? lastText(transcript)).replace(/`[^`]*`|"[^"\n]*"|“[^”\n]*”/g, '');
  const ask = ASK.exec(text);
  const match = ask && !EXEMPT.test(ask[0]) ? ask : LEFT.exec(text);
  if (!match) return null;
  return {
    decision: 'block',
    reason: `Do not end the turn on "${match[0]}". The approved plan is the answer: do the work that is left now, with tool calls. ` +
      'Stop only for a decision the user alone can make, or a denied or failing call, and say which.',
  };
}

module.exports = { decide };

if (require.main === module) {
  try {
    const input = JSON.parse(fs.readFileSync(0, 'utf8'));
    const result = decide(input, fs.readFileSync(input.transcript_path, 'utf8'));
    if (result) process.stdout.write(JSON.stringify(result));
  } catch {
    // A hook fault must never trap the session.
  }
}
