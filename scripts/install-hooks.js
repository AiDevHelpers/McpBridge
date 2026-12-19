// Shows, installs or removes this repo's Claude Code hooks in a settings file (default: the user's ~/.claude/settings.json).
// Usage: node scripts/install-hooks.js <status|install|remove> [--settings <file>]
// Prints one JSON object: { settings, hooks: [{ name, event, installed }] }. Writes a .bak copy before it changes the file.
const fs = require('fs');
const os = require('os');
const path = require('path');

const repoRoot = path.resolve(__dirname, '..');

const HOOKS = [
  { name: 'worktree-check', event: 'UserPromptSubmit', file: '.claude/hooks/worktree-check.js' },
];

function commandFor(root, file) {
  return `node "${path.join(root, file).replace(/\\/g, '/')}"`;
}

// An entry belongs to a hook when its command points at the hook's repo-relative file, whatever the clone's absolute path.
function isOwned(command, file) {
  return typeof command === 'string' && command.replace(/\\/g, '/').includes(file);
}

function installed(settings, hook) {
  const groups = settings.hooks?.[hook.event] ?? [];
  return groups.some((group) => (group.hooks ?? []).some((h) => isOwned(h.command, hook.file)));
}

// Drops this hook's commands from the groups; a group left empty is dropped too, other groups stay as they are.
function removeOwned(groups, file) {
  const kept = [];
  for (const group of groups) {
    const hooks = group.hooks ?? [];
    const rest = hooks.filter((h) => !isOwned(h.command, file));
    if (rest.length === hooks.length) {
      kept.push(group);
    } else if (rest.length > 0) {
      kept.push({ ...group, hooks: rest });
    }
  }
  return kept;
}

// Pure: returns new settings with this clone's hook in place. Re-running is a no-op; a moved clone replaces its own entry.
function withHook(settings, root, hook) {
  const next = structuredClone(settings);
  next.hooks ??= {};
  const groups = removeOwned(next.hooks[hook.event] ?? [], hook.file);
  groups.push({ hooks: [{ type: 'command', command: commandFor(root, hook.file) }] });
  next.hooks[hook.event] = groups;
  return next;
}

// Pure: returns new settings without this hook; an event or hooks key left empty is removed.
function withoutHook(settings, hook) {
  const next = structuredClone(settings);
  if (!next.hooks) {
    return next;
  }
  const groups = removeOwned(next.hooks[hook.event] ?? [], hook.file);
  if (groups.length > 0) {
    next.hooks[hook.event] = groups;
  } else {
    delete next.hooks[hook.event];
  }
  if (Object.keys(next.hooks).length === 0) {
    delete next.hooks;
  }
  return next;
}

function readSettings(file) {
  if (!fs.existsSync(file)) {
    return {};
  }
  return JSON.parse(fs.readFileSync(file, 'utf8'));
}

function status(settings, file) {
  return { settings: file, hooks: HOOKS.map((hook) => ({ name: hook.name, event: hook.event, installed: installed(settings, hook) })) };
}

function main(argv) {
  const [action = 'status', ...rest] = argv;
  const flag = rest.indexOf('--settings');
  const file = flag >= 0 ? rest[flag + 1] : path.join(os.homedir(), '.claude', 'settings.json');
  const current = readSettings(file);
  if (action !== 'status' && action !== 'install' && action !== 'remove') {
    throw new Error(`unknown action: ${action}`);
  }
  if (action !== 'status') {
    const apply = action === 'install' ? (s, hook) => withHook(s, repoRoot, hook) : withoutHook;
    const next = HOOKS.reduce((s, hook) => apply(s, hook), current);
    if (JSON.stringify(next) !== JSON.stringify(current)) {
      if (fs.existsSync(file)) {
        fs.copyFileSync(file, `${file}.bak`);
      }
      fs.mkdirSync(path.dirname(file), { recursive: true });
      fs.writeFileSync(file, `${JSON.stringify(next, null, 2)}\n`);
    }
    return status(next, file);
  }
  return status(current, file);
}

module.exports = { HOOKS, commandFor, installed, withHook, withoutHook };

if (require.main === module) {
  try {
    process.stdout.write(`${JSON.stringify(main(process.argv.slice(2)))}\n`);
  } catch (error) {
    process.stdout.write(`${JSON.stringify({ error: error.message })}\n`);
    process.exitCode = 1;
  }
}